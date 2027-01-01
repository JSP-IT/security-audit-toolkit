using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecurityAudit.Data;

namespace SecurityAudit.Auth;

/// <summary>The signed-in person of the request, read from the database on every request.</summary>
public sealed class CurrentUser
{
    public User? User { get; set; }
    public Session? Session { get; set; }
    public User Required => User ?? throw new AppException(401, "signed_out", "Sign in first.");
}

/// <summary>
/// Sessions live in the database and the cookie carries only a random token, so signing out, disabling an account or
/// changing a password ends them at once.
/// </summary>
public sealed class SessionHandler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder,
    AuditDb db, CurrentUser current, TimeProvider clock, AppSettings settings)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";
    private static readonly TimeSpan Idle = TimeSpan.FromHours(8);
    private static readonly TimeSpan Absolute = TimeSpan.FromDays(7);

    public static string CookieName(AppSettings settings) => settings.RequireHttps ? "__Host-sat_session" : "sat_session";

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Cookies.TryGetValue(CookieName(settings), out var token) || token.Length is 0 or > 100)
        {
            return AuthenticateResult.NoResult();
        }
        var now = clock.GetUtcNow().UtcDateTime;
        var hash = Secrets.Hash(token);
        var session = await db.Sessions.Include(s => s.User).SingleOrDefaultAsync(s => s.TokenHash == hash, Context.RequestAborted);
        if (session?.User is not { Disabled: false } user || session.ExpiresAt <= now || session.LastSeenAt + Idle <= now)
        {
            return AuthenticateResult.Fail("The session has ended.");
        }
        // A way of signing in that is no longer used does not keep its old sessions either.
        if (session.SsoSubject is null ? !settings.LocalLogin : settings.Sso is null)
        {
            return AuthenticateResult.Fail("This way of signing in is off.");
        }
        if (now - session.LastSeenAt > TimeSpan.FromMinutes(5) && Context.GetEndpoint()?.Metadata.GetMetadata<LeavesSessionIdle>() is null)
        {
            await db.Sessions.Where(s => s.Id == session.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastSeenAt, now), Context.RequestAborted);
        }
        current.User = user;
        current.Session = session;
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user.Id.ToString())], SchemeName);
        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties) =>
        throw new AppException(401, "signed_out", "Sign in first.");

    /// <summary>Adds the session to the context and the cookie to the response. The caller saves.</summary>
    /// <param name="sso">The person, the session and the encrypted ID token of the single sign-on provider, when the session comes from there.</param>
    public static void Start(HttpContext context, AuditDb db, User user, AppSettings settings, DateTime now, (string Subject, string? SessionId, string? IdToken)? sso = null)
    {
        var token = Secrets.Token();
        var agent = context.Request.Headers.UserAgent.ToString();
        db.Sessions.Add(new Session
        {
            UserId = user.Id,
            TokenHash = Secrets.Hash(token),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + Absolute,
            UserAgent = agent.Length > 200 ? agent[..200] : agent,
            SsoSubject = sso?.Subject,
            SsoSessionId = sso?.SessionId,
            IdToken = sso?.IdToken,
        });
        context.Response.Cookies.Append(CookieName(settings), token, Cookie(context, settings, Absolute));
    }

    public static void RemoveCookie(HttpContext context, AppSettings settings) =>
        context.Response.Cookies.Delete(CookieName(settings), Cookie(context, settings, null));

    private static CookieOptions Cookie(HttpContext context, AppSettings settings, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        // Strict also with single sign-on: the page that opens after the provider asks for the session itself, from this site.
        SameSite = SameSiteMode.Strict,
        Secure = settings.RequireHttps || context.Request.IsHttps,
        Path = "/",
        IsEssential = true,
        // A lifetime and not a date, so that a wrong clock in the visitor's computer does not matter.
        MaxAge = lifetime,
    };
}

/// <summary>On an endpoint that a page asks by itself: it does not count as a person using the application.</summary>
public sealed class LeavesSessionIdle;

/// <summary>What an endpoint of an organisation needs. Each endpoint names one, and a test checks that none is forgotten.</summary>
public enum Permission
{
    /// <summary>Every member: read.</summary>
    View,
    /// <summary>Contributor and up: answers, evidence, imports, risks and one's own actions.</summary>
    Contribute,
    /// <summary>Auditor and up: templates, assessments, decisions on risks, and reading the audit log.</summary>
    Audit,
    /// <summary>Organisation administrator: members, settings, tokens and the webhooks.</summary>
    Manage,
}

public static class Access
{
    public static Role LowestRole(Permission permission) => permission switch
    {
        Permission.View => Role.Viewer,
        Permission.Contribute => Role.Contributor,
        Permission.Audit => Role.Auditor,
        _ => Role.OrgAdmin,
    };

    public static TBuilder Needs<TBuilder>(this TBuilder builder, Permission permission)
        where TBuilder : IEndpointConventionBuilder =>
        builder.WithMetadata(permission);

    /// <summary>
    /// The gate of every /organizations/{org} endpoint: finds the person's membership, enters the organisation and checks the
    /// permission. An organisation without a membership gives the same answer as one that does not exist.
    /// </summary>
    public static async ValueTask<object?> OrganizationGate(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        var permission = http.GetEndpoint()?.Metadata.OfType<Permission>().Cast<Permission?>().LastOrDefault();
        if (permission is null)
        {
            throw new InvalidOperationException("The endpoint does not name its permission.");
        }
        var services = http.RequestServices;
        var user = services.GetRequiredService<CurrentUser>().Required;
        if (!Guid.TryParse(http.GetRouteValue("org") as string, out var organization))
        {
            throw AppException.NotFound();
        }
        var db = services.GetRequiredService<AuditDb>();
        var role = await db.Memberships.IgnoreQueryFilters().Where(m => m.OrganizationId == organization && m.UserId == user.Id)
            .Select(m => (Role?)m.Role).SingleOrDefaultAsync(http.RequestAborted) ?? throw AppException.NotFound();
        services.GetRequiredService<Tenant>().Enter(organization, role);
        if (role < LowestRole(permission.Value))
        {
            throw AppException.Forbidden();
        }
        return await next(invocation);
    }

    /// <summary>For endpoints about passwords. With AUTH_LOCAL_LOGIN=false they do not exist.</summary>
    public static TBuilder NeedsLocalLogin<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder =>
        builder.AddEndpointFilter(async (invocation, next) =>
            invocation.HttpContext.RequestServices.GetRequiredService<AppSettings>().LocalLogin ? await next(invocation) : throw AppException.NotFound());

    public static ValueTask<object?> PlatformGate(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        if (!invocation.HttpContext.RequestServices.GetRequiredService<CurrentUser>().Required.IsPlatformAdmin)
        {
            throw AppException.Forbidden();
        }
        return next(invocation);
    }
}
