using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;

namespace SecurityAudit.Features;

/// <summary>Holds the code that the first administrator needs. It comes from SETUP_CODE or is written to the log at the start.</summary>
public sealed class SetupGate(AppSettings settings)
{
    public string Code { get; } = settings.SetupCode ?? Secrets.RecoveryCode();
    public SemaphoreSlim Lock { get; } = new(1, 1);
}

public static class AuthEndpoints
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);

    /// <param name="LocalLogin">Whether people sign in with a password. False only with single sign-on.</param>
    /// <param name="SingleSignOn">Null when it is off.</param>
    public sealed record Info(string Version, bool NeedsSetup, bool Demo, int MaxUploadBytes, bool LocalLogin, SingleSignOnInfo? SingleSignOn);
    /// <param name="Name">The name of the provider for the button. Null: say "single sign-on".</param>
    public sealed record SingleSignOnInfo(string? Name);
    /// <param name="Redirect">Go to the provider without asking.</param>
    /// <param name="SignedOut">The person has just signed out: say so.</param>
    public sealed record AutomaticSignIn(bool Redirect, bool SignedOut);
    /// <param name="Redirect">Where to go to sign out at the single sign-on provider too. Null: stay here.</param>
    public sealed record SignOutAnswer(string? Redirect);
    public sealed record SetupRequest(string Code, string Name, string Email, string Password, string Language);
    public sealed record SignInRequest(string Email, string Password, string? Code);
    public sealed record SignInAnswer(bool NeedsCode);
    public sealed record OrgRole(Guid Id, string Name, Role Role);
    public sealed record Me(Guid Id, string Name, string Email, string Language, bool IsPlatformAdmin, bool TotpEnabled, bool HasPassword, bool SingleSignOn, IReadOnlyList<OrgRole> Organizations);
    /// <param name="Name">Null keeps the present name.</param>
    public sealed record ProfileRequest(string? Name, string Language);
    public sealed record PasswordRequest(string Current, string Password);
    public sealed record LinkInfo(string Name, string Email);
    public sealed record LinkRequest(string Token);
    public sealed record LinkPasswordRequest(string Token, string Password);
    public sealed record SessionInfo(Guid Id, DateTime CreatedAt, DateTime LastSeenAt, string? UserAgent, bool Current);
    public sealed record TotpStart(string Secret, string Uri);
    public sealed record TotpRequest(string Password, string Code);
    public sealed record RecoveryCodes(IReadOnlyList<string> Codes);

    public static void Map(RouteGroupBuilder api)
    {
        var open = api.MapGroup("").WithTags("Sign-in").AllowAnonymous();
        open.MapGet("/info", async (AuditDb db, AppSettings settings, CancellationToken cancel) =>
            new Info(AppVersion.Value, settings.LocalLogin && await NeedsSetupAsync(db, cancel), settings.DemoData is not null, settings.MaxUploadBytes, settings.LocalLogin,
                settings.Sso is { } sso ? new SingleSignOnInfo(sso.ProviderName) : null));
        open.MapPost("/setup", SetupAsync).NeedsLocalLogin().RequireRateLimiting("sign-in");
        open.MapPost("/sign-in", SignInAsync).NeedsLocalLogin().RequireRateLimiting("sign-in");
        // A change, because the answer is given once: it takes away or leaves a short-lived cookie.
        open.MapPost("/sign-in/automatic", (HttpContext http, AppSettings settings) =>
        {
            var (redirect, signedOut) = SingleSignOn.Automatic(http, settings);
            return new AutomaticSignIn(redirect, signedOut);
        });
        open.MapPost("/setup-links/check", async (LinkRequest request, AuditDb db, TimeProvider clock, CancellationToken cancel) =>
            await FindLinkAsync(db, request.Token, clock, cancel) is { User: { } user } ? new LinkInfo(user.Name, user.Email) : throw LinkGone()).NeedsLocalLogin().RequireRateLimiting("sign-in");
        open.MapPost("/setup-links/use", UseLinkAsync).NeedsLocalLogin().RequireRateLimiting("sign-in");

        var me = api.MapGroup("/me").WithTags("Own account");
        me.MapGet("", MeAsync);
        me.MapPut("", async (ProfileRequest request, CurrentUser current, AuditDb db, CancellationToken cancel) =>
        {
            var user = current.Required;
            if (request.Name is not null)
            {
                user.Name = Check.Required(request.Name, "name", 120);
            }
            user.Language = Check.Language(request.Language);
            await db.SaveChangesAsync(cancel);
        });
        me.MapPost("/sign-out", async (HttpContext http, CurrentUser current, AuditDb db, AppSettings settings, CancellationToken cancel) =>
        {
            var session = current.Session!;
            await db.Sessions.Where(s => s.Id == session.Id).ExecuteDeleteAsync(cancel);
            SessionHandler.RemoveCookie(http, settings);
            return new SignOutAnswer(await SingleSignOn.SignOutAddressAsync(http, settings, session, cancel));
        });
        me.MapPut("/password", ChangePasswordAsync).NeedsLocalLogin().RequireRateLimiting("sign-in");
        me.MapGet("/sessions", async (CurrentUser current, AuditDb db, TimeProvider clock, CancellationToken cancel) =>
        {
            var (user, session, now) = (current.Required.Id, current.Session!.Id, clock.UtcNow());
            return await db.Sessions.Where(s => s.UserId == user && s.ExpiresAt > now).OrderByDescending(s => s.LastSeenAt)
                .Select(s => new SessionInfo(s.Id, s.CreatedAt, s.LastSeenAt, s.UserAgent, s.Id == session)).ToListAsync(cancel);
        });
        me.MapDelete("/sessions", async (CurrentUser current, AuditDb db, CancellationToken cancel) =>
        {
            var (user, session) = (current.Required.Id, current.Session!.Id);
            await db.Sessions.Where(s => s.UserId == user && s.Id != session).ExecuteDeleteAsync(cancel);
        });
        me.MapPost("/totp", async (CurrentUser current, AuditDb db, IDataProtectionProvider protection, CancellationToken cancel) =>
        {
            var user = current.Required;
            if (user.TotpEnabled)
            {
                throw AppException.Conflict("totp_on", "Two-step sign-in is already on.");
            }
            var secret = Secrets.NewTotpSecret();
            user.TotpSecret = Protector(protection).Protect(secret);
            await db.SaveChangesAsync(cancel);
            return new TotpStart(secret, $"otpauth://totp/Security%20Audit%20Toolkit:{Uri.EscapeDataString(user.Email)}?secret={secret}&issuer=Security%20Audit%20Toolkit");
        }).NeedsLocalLogin();
        me.MapPost("/totp/enable", EnableTotpAsync).NeedsLocalLogin().RequireRateLimiting("sign-in");
        me.MapPost("/totp/disable", async (TotpRequest request, CurrentUser current, AuditDb db, AuditLog audit, IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancel) =>
        {
            var user = current.Required;
            if (!Secrets.CheckPassword(user, request.Password) || !CheckSecondStep(user, request.Code, protection, clock))
            {
                throw AppException.Invalid("code", "The password or the code is wrong.");
            }
            (user.TotpEnabled, user.TotpSecret, user.RecoveryCodeHashes) = (false, null, []);
            audit.Add("account.totp_disabled");
            await db.SaveChangesAsync(cancel);
        }).NeedsLocalLogin().RequireRateLimiting("sign-in");
    }

    private static IDataProtector Protector(IDataProtectionProvider protection) => protection.CreateProtector("totp");

    /// <summary>Until there is a platform administrator. People from single sign-on may be here already, without that right.</summary>
    public static async Task<bool> NeedsSetupAsync(AuditDb db, CancellationToken cancel) => !await db.Users.AnyAsync(u => u.IsPlatformAdmin, cancel);

    private static async Task SetupAsync(SetupRequest request, HttpContext http, SetupGate gate, AuditDb db, AuditLog audit, AppSettings settings, TimeProvider clock, CancellationToken cancel)
    {
        await gate.Lock.WaitAsync(cancel);
        try
        {
            if (!await NeedsSetupAsync(db, cancel))
            {
                throw AppException.Conflict("setup_done", "The first administrator already exists.");
            }
            if (!Secrets.Same((request.Code ?? "").Trim(), gate.Code))
            {
                throw AppException.Invalid("code", "The setup code is wrong.");
            }
            var now = clock.UtcNow();
            var user = new User
            {
                Name = Check.Required(request.Name, "name", 120),
                Email = Check.Email(request.Email),
                Language = Check.Language(request.Language),
                IsPlatformAdmin = true,
                CreatedAt = now,
                LastSignInAt = now,
            };
            user.PasswordHash = Secrets.HashPassword(user, request.Password);
            db.Users.Add(user);
            audit.Add("platform.setup", user: user);
            SessionHandler.Start(http, db, user, settings, now);
            await db.SaveChangesAsync(cancel);
        }
        finally
        {
            gate.Lock.Release();
        }
    }

    private static async Task<SignInAnswer> SignInAsync(SignInRequest request, HttpContext http, AuditDb db, AuditLog audit, AppSettings settings,
        IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancel)
    {
        var email = (request.Email ?? "").Trim().ToLowerInvariant();
        var now = clock.UtcNow();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, cancel);
        // Always the same work and the same answer, so that nobody learns which addresses have an account.
        var passwordOk = Secrets.CheckPassword(user, request.Password ?? "");
        var wrong = new AppException(400, "sign_in", "The email address, password or code is wrong, or the account is locked for a while.");
        if (user is null || user.Disabled || user.LockedUntil > now)
        {
            throw wrong;
        }
        var codeOk = !user.TotpEnabled || (passwordOk && request.Code is { Length: > 0 } code && CheckSecondStep(user, code, protection, clock));
        if (passwordOk && !codeOk && string.IsNullOrEmpty(request.Code))
        {
            return new SignInAnswer(NeedsCode: true);
        }
        if (!passwordOk || !codeOk)
        {
            // Counted in the database in one statement, so that attempts at the same moment all count.
            var until = now + LockTime;
            await db.Users.Where(u => u.Id == user.Id).ExecuteUpdateAsync(u => u
                .SetProperty(x => x.LockedUntil, x => x.FailedSignIns + 1 >= MaxFailures ? until : x.LockedUntil)
                .SetProperty(x => x.FailedSignIns, x => x.FailedSignIns + 1 >= MaxFailures ? 0 : x.FailedSignIns + 1), cancel);
            db.Entry(user).State = EntityState.Detached;
            audit.Add("account.sign_in_failed", user: user);
            await db.SaveChangesAsync(cancel);
            throw wrong;
        }
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        user.LastSignInAt = now;
        await db.Sessions.Where(s => s.UserId == user.Id && s.ExpiresAt <= now).ExecuteDeleteAsync(cancel);
        SessionHandler.Start(http, db, user, settings, now);
        audit.Add("account.signed_in", user: user);
        await db.SaveChangesAsync(cancel);
        return new SignInAnswer(NeedsCode: false);
    }

    /// <summary>A code from the authenticator app, or a recovery code, each of which works once.</summary>
    private static bool CheckSecondStep(User user, string code, IDataProtectionProvider protection, TimeProvider clock)
    {
        code = (code ?? "").Trim().Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
        if (user.TotpSecret is null || code.Length is < 6 or > 20)
        {
            return false;
        }
        if (Secrets.FindTotpStep(Protector(protection).Unprotect(user.TotpSecret), code, clock.GetUtcNow(), user.TotpLastStep) is { } step)
        {
            user.TotpLastStep = step;
            return true;
        }
        var hash = Secrets.Hash(code);
        if (!user.RecoveryCodeHashes.Contains(hash))
        {
            return false;
        }
        user.RecoveryCodeHashes = [.. user.RecoveryCodeHashes.Where(h => h != hash)];
        return true;
    }

    private static async Task<RecoveryCodes> EnableTotpAsync(TotpRequest request, CurrentUser current, AuditDb db, AuditLog audit,
        IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancel)
    {
        var user = current.Required;
        if (user.TotpEnabled || !Secrets.CheckPassword(user, request.Password ?? "") || !CheckSecondStep(user, request.Code, protection, clock))
        {
            throw AppException.Invalid("code", "The password or the code is wrong.");
        }
        var codes = Enumerable.Range(0, 8).Select(_ => Secrets.RecoveryCode()).ToList();
        user.TotpEnabled = true;
        user.RecoveryCodeHashes = [.. codes.Select(Secrets.Hash)];
        audit.Add("account.totp_enabled");
        await db.SaveChangesAsync(cancel);
        return new RecoveryCodes(codes);
    }

    private static async Task<Me> MeAsync(CurrentUser current, AuditDb db, CancellationToken cancel)
    {
        var user = current.Required;
        // The person's own memberships in every organisation: the only place besides the platform pages that looks across them.
        var organizations = await db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == user.Id).OrderBy(m => m.Organization!.Name)
            .Select(m => new OrgRole(m.OrganizationId, m.Organization!.Name, m.Role)).ToListAsync(cancel);
        return new Me(user.Id, user.Name, user.Email, user.Language, user.IsPlatformAdmin, user.TotpEnabled, user.PasswordHash is not null, user.OidcSubject is not null, organizations);
    }

    private static async Task ChangePasswordAsync(PasswordRequest request, CurrentUser current, AuditDb db, AuditLog audit, CancellationToken cancel)
    {
        var user = current.Required;
        if (!Secrets.CheckPassword(user, request.Current ?? ""))
        {
            throw AppException.Invalid("current", "The current password is wrong.");
        }
        user.PasswordHash = Secrets.HashPassword(user, request.Password);
        audit.Add("account.password_changed");
        var session = current.Session!.Id;
        await db.SaveChangesAsync(cancel);
        await db.Sessions.Where(s => s.UserId == user.Id && s.Id != session).ExecuteDeleteAsync(cancel);
    }

    private static async Task<SetupLink?> FindLinkAsync(AuditDb db, string? token, TimeProvider clock, CancellationToken cancel)
    {
        var hash = Secrets.Hash(token ?? "");
        var now = clock.UtcNow();
        return await db.SetupLinks.Include(l => l.User).SingleOrDefaultAsync(l => l.TokenHash == hash && l.ExpiresAt > now && !l.User!.Disabled, cancel);
    }

    private static AppException LinkGone() => new(410, "link_gone", "The link has been used or is too old. Ask for a new one.");

    private static async Task UseLinkAsync(LinkPasswordRequest request, HttpContext http, AuditDb db, AuditLog audit, AppSettings settings, TimeProvider clock, CancellationToken cancel)
    {
        var user = (await FindLinkAsync(db, request.Token, clock, cancel) ?? throw LinkGone()).User!;
        var hash = Secrets.HashPassword(user, request.Password);
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // Deleting tells who came first when the link is used twice at the same moment.
        if (await db.SetupLinks.Where(l => l.UserId == user.Id && l.TokenHash == Secrets.Hash(request.Token)).ExecuteDeleteAsync(cancel) == 0)
        {
            throw LinkGone();
        }
        db.ChangeTracker.Entries<SetupLink>().ToList().ForEach(e => e.State = EntityState.Detached);
        await db.SetupLinks.Where(l => l.UserId == user.Id).ExecuteDeleteAsync(cancel);
        await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(cancel);
        user.PasswordHash = hash;
        user.FailedSignIns = 0;
        user.LockedUntil = null;
        audit.Add("account.password_set", user: user);
        // With two-step sign-in on, the link alone must not sign in.
        if (!user.TotpEnabled)
        {
            user.LastSignInAt = clock.UtcNow();
            SessionHandler.Start(http, db, user, settings, clock.UtcNow());
        }
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    /// <summary>Makes a new link for a person and returns its token, which is shown once.</summary>
    public static async Task<string> NewLinkAsync(AuditDb db, Guid user, DateTime now, CancellationToken cancel)
    {
        await db.SetupLinks.Where(l => l.UserId == user).ExecuteDeleteAsync(cancel);
        var token = Secrets.Token();
        db.SetupLinks.Add(new SetupLink { UserId = user, TokenHash = Secrets.Hash(token), ExpiresAt = now.AddDays(7) });
        return token;
    }
}
