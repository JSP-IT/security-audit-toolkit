using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Auth;

/// <summary>A person as the checked ID token of the provider describes them.</summary>
public sealed record SsoPerson(string Subject, string? SessionId, string Name, string Email, bool EmailVerified, Role? Role, bool PlatformAdmin)
{
    public const string PlatformAdminRole = "platform-admin";
    private static readonly Dictionary<string, Role> Roles = new(StringComparer.OrdinalIgnoreCase)
    {
        ["viewer"] = Data.Role.Viewer,
        ["contributor"] = Data.Role.Contributor,
        ["auditor"] = Data.Role.Auditor,
        ["admin"] = Data.Role.OrgAdmin,
    };

    /// <summary>Null when the token has no usable subject.</summary>
    public static SsoPerson? From(ClaimsPrincipal principal, string clientId)
    {
        string Value(string type) => principal.FindFirst(type)?.Value.Trim() ?? "";
        var subject = Value("sub");
        if (subject.Length is 0 or > 255)
        {
            return null;
        }
        var name = new[] { Value("name"), Value("preferred_username"), Value("email"), subject }.Select(n => new string([.. n.Where(c => !char.IsControl(c))])).FirstOrDefault(n => n.Length > 0) ?? "?";
        var names = ClientRoles(Value("resource_access"), clientId);
        // The strongest one that is known. The others belong to something else.
        var role = names.Select(n => Roles.TryGetValue(n, out var known) ? known : (Role?)null).Max();
        return new SsoPerson(subject, Value("sid") is { Length: > 0 and <= 255 } session ? session : null, name.Length > 120 ? name[..120] : name, Value("email"),
            // Some providers send it as text.
            bool.TryParse(Value("email_verified"), out var verified) && verified, role, names.Contains(PlatformAdminRole, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>resource_access.{client}.roles, as Keycloak has it. A claim of another shape gives no roles.</summary>
    private static List<string> ClientRoles(string claim, string clientId)
    {
        try
        {
            using var json = JsonDocument.Parse(claim.Length == 0 ? "{}" : claim);
            return json.RootElement is { ValueKind: JsonValueKind.Object } all && all.TryGetProperty(clientId, out var client)
                && client.ValueKind == JsonValueKind.Object && client.TryGetProperty("roles", out var roles) && roles.ValueKind == JsonValueKind.Array
                ? [.. roles.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!.Trim())] : [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}

/// <summary>Links the provider's people to accounts here, and gives them the rights that the provider tells, at every sign-in.</summary>
public sealed class SsoAccounts(AuditDb db, Tenant tenant, AuditLog audit, AppSettings settings, TimeProvider clock)
{
    private const string Provider = "{actor.sso}";

    /// <summary>The organisation that the provider's roles are for: the one in OIDC_ORGANIZATION or the only one. Null when there is none yet.</summary>
    public static async Task<Guid?> OrganizationAsync(AuditDb db, AppSettings settings, CancellationToken cancel)
    {
        if (settings.Sso is not { } sso)
        {
            return null;
        }
        var all = await db.Organizations.OrderBy(o => o.CreatedAt).ThenBy(o => o.Id).Select(o => new { o.Id, o.Name }).ToListAsync(cancel);
        return sso.Organization is null ? (all.Count == 1 ? all[0].Id : null) : all.FirstOrDefault(o => sso.Names(o.Name))?.Id;
    }

    /// <summary>At the start: without the setting nobody could tell which of several organisations the roles are for.</summary>
    public static async Task CheckAsync(AuditDb db, AppSettings settings, CancellationToken cancel)
    {
        if (settings.Sso is { Organization: null } && await db.Organizations.CountAsync(cancel) > 1)
        {
            throw new InvalidOperationException("There are several organisations. Set OIDC_ORGANIZATION to the name of the one that the roles of single sign-on are for.");
        }
    }

    /// <param name="chosen">The language that the person has chosen elsewhere, which is saved. Null keeps the present one.</param>
    /// <param name="language">The language of a new account when nothing is chosen.</param>
    public async Task SignInAsync(HttpContext http, SsoPerson person, string? idToken, string? chosen, string language, CancellationToken cancel)
    {
        if (person.Role is null && !person.PlatformAdmin)
        {
            throw new AppException(403, "sso_no_access", "You do not have access to this application. Ask your administrator.");
        }
        var email = EmailOf(person);
        var now = clock.UtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // One sign-in at a time, so that two at the same moment do not make the same account or organisation. It takes some milliseconds.
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(7236401)", cancel);

        var user = await db.Users.SingleOrDefaultAsync(u => u.OidcSubject == person.Subject, cancel);
        var known = user is not null;
        if (user is null)
        {
            user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, cancel);
            if (user is not null && !person.EmailVerified)
            {
                throw new AppException(403, "sso_email_conflict", "Another account here has your email address. Ask your administrator.");
            }
        }
        if (user is { Disabled: true })
        {
            throw new AppException(403, "sso_disabled", "Your account has been closed. Ask your administrator.");
        }

        if (user is null)
        {
            user = new User { Name = person.Name, Email = email, Language = chosen ?? language, OidcSubject = person.Subject, CreatedAt = now };
            db.Users.Add(user);
            audit.Add("platform.user_created", "user", user.Id, person.Name, user: user, actor: Provider);
        }
        else if (!known)
        {
            // Somebody else may have made this account, such as the administrator of another organisation, or had it before as another
            // person of the provider. Nothing that they know or have open may lead to it any more, whatever the role is now.
            (user.OidcSubject, user.PasswordHash, user.TotpEnabled, user.TotpSecret, user.RecoveryCodeHashes) = (person.Subject, null, false, null, []);
            await db.SetupLinks.Where(l => l.UserId == user.Id).ExecuteDeleteAsync(cancel);
            await db.Sessions.Where(s => s.UserId == user.Id).ExecuteDeleteAsync(cancel);
            audit.Add("account.sso_linked", user: user);
        }
        // Only a verified address is taken. Otherwise a person could take somebody else's, wait for that one to sign in for the first
        // time, and then open the same account with the old password.
        else if (person.EmailVerified && user.Email != email && !await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id, cancel))
        {
            user.Email = email;
        }
        if (user.IsPlatformAdmin != person.PlatformAdmin)
        {
            user.IsPlatformAdmin = person.PlatformAdmin;
            audit.Add("platform.user_changed", "user", user.Id, $"{person.Name}: {{user.active}}{(person.PlatformAdmin ? ", {user.platformAdmin}" : "")}", user: user, actor: Provider);
        }
        (user.Name, user.Language, user.LastSignInAt, user.FailedSignIns, user.LockedUntil) = (person.Name, chosen ?? user.Language, now, 0, null);
        // The provider's session is one browser, so its earlier session here is the one that this replaces.
        await db.Sessions.Where(s => s.UserId == user.Id && (s.ExpiresAt <= now || (s.SsoSessionId != null && s.SsoSessionId == person.SessionId))).ExecuteDeleteAsync(cancel);
        audit.Add("account.signed_in", user: user);
        await GiveRoleAsync(user, person.Role, now, cancel);
        SessionHandler.Start(http, db, user, settings, now, (person.Subject, person.SessionId, idToken));
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
    }

    private async Task GiveRoleAsync(User user, Role? role, DateTime now, CancellationToken cancel)
    {
        if (await OrganizationAsync(db, settings, cancel) is not { } organization)
        {
            if (settings.Sso!.Organization is { } name && role == Role.OrgAdmin)
            {
                var made = new Organization { Name = name, Language = user.Language, CreatedAt = now };
                PlatformEndpoints.AddOrganization(db, tenant, made, user);
                audit.Add("organization.created", "organization", made.Id, made.Name, user: user);
            }
            return;
        }
        tenant.Enter(organization, role ?? Role.Viewer);
        await db.LockOrganizationAsync(tenant, cancel);
        var member = await db.Memberships.SingleOrDefaultAsync(m => m.UserId == user.Id, cancel);
        if (role is not { } given)
        {
            if (member is not null)
            {
                db.Memberships.Remove(member);
                audit.Add("member.removed", "user", user.Id, user.Name, user: user, actor: Provider);
            }
        }
        else if (member is null)
        {
            db.Memberships.Add(new Membership { UserId = user.Id, Role = given, CreatedAt = now });
            audit.Add("member.added", "user", user.Id, $"{user.Name}: {AuditLog.Name(given)}", user: user, actor: Provider);
        }
        else if (member.Role != given)
        {
            member.Role = given;
            audit.Add("member.role_changed", "user", user.Id, $"{user.Name}: {AuditLog.Name(given)}", user: user, actor: Provider);
        }
    }

    private static string EmailOf(SsoPerson person)
    {
        try
        {
            return Check.Email(person.Email);
        }
        catch (AppException)
        {
            throw new AppException(403, "sso_no_email", "The sign-in service did not give your email address. Ask your administrator.");
        }
    }
}
