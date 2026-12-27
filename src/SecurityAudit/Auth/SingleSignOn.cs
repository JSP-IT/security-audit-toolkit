using System.Net;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using SecurityAudit.Data;

namespace SecurityAudit.Auth;

/// <summary>
/// Sign-in through an OpenID Connect provider such as Keycloak: authorization code flow with PKCE, state and nonce, all of it by
/// the framework's own handler. The provider's person is linked to an account here (<see cref="SsoAccounts"/>) and gets the
/// same session as after a password.
/// </summary>
public static partial class SingleSignOn
{
    public const string SchemeName = "oidc";
    public const string LoginPath = "/auth/oidc/login";
    public const string CallbackPath = "/auth/oidc/callback";

    /// <summary>Set for a minute when the sign-in page has sent the browser to the provider by itself.</summary>
    private const string AutomaticCookie = "sat_sso_auto";
    /// <summary>Set by signing out, for the notice on the next sign-in page.</summary>
    private const string SignedOutCookie = "sat_signed_out";
    private const string LanguageItem = "lang";
    private const string PageLanguageItem = "ui";
    private static readonly object IdTokenItem = new();

    public static AuthenticationBuilder AddSingleSignOn(this AuthenticationBuilder builder, SsoSettings sso, bool requireHttps) => builder.AddOpenIdConnect(SchemeName, oidc =>
    {
        oidc.Authority = sso.Issuer;
        oidc.RequireHttpsMetadata = sso.Issuer.StartsWith("https:", StringComparison.OrdinalIgnoreCase);
        oidc.ClientId = sso.ClientId;
        oidc.ClientSecret = sso.ClientSecret;
        oidc.ResponseType = OpenIdConnectResponseType.Code;
        // The answer comes back in the address. A form that another site posts would not bring the SameSite=Lax cookies.
        oidc.ResponseMode = OpenIdConnectResponseMode.Query;
        oidc.UsePkce = true;
        oidc.PushedAuthorizationBehavior = PushedAuthorizationBehavior.Disable;
        oidc.Scope.Clear();
        oidc.Scope.Add("openid");
        oidc.Scope.Add("profile");
        oidc.Scope.Add("email");
        oidc.CallbackPath = CallbackPath;
        // This application ends its sessions in its own way: see SignOutAddressAsync and BackchannelLogout.
        oidc.RemoteSignOutPath = default;
        oidc.SignedOutCallbackPath = default;
        // Never used to sign in: TicketReceivedAsync starts the session and finishes the response.
        oidc.SignInScheme = SessionHandler.SchemeName;
        oidc.SaveTokens = false;
        oidc.GetClaimsFromUserInfoEndpoint = false;
        oidc.MapInboundClaims = false;
        oidc.DisableTelemetry = true;
        oidc.RemoteAuthenticationTimeout = TimeSpan.FromMinutes(10);
        oidc.ProtocolValidator.NonceLifetime = TimeSpan.FromMinutes(10);
        var secure = requireHttps || sso.PublicUrl.StartsWith("https:", StringComparison.Ordinal) ? CookieSecurePolicy.Always : CookieSecurePolicy.SameAsRequest;
        foreach (var (cookie, name) in new[] { (oidc.CorrelationCookie, "sat_oidc_state."), (oidc.NonceCookie, "sat_oidc_nonce.") })
        {
            // Lax, because the browser comes back from another site.
            (cookie.Name, cookie.SameSite, cookie.SecurePolicy) = (name, SameSiteMode.Lax, secure);
        }
        oidc.Events = new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = context =>
            {
                // From the setting, never from the headers of the request.
                context.ProtocolMessage.RedirectUri = sso.PublicUrl + CallbackPath;
                context.ProtocolMessage.UiLocales = context.Properties.Items.TryGetValue(LanguageItem, out var language) || context.Properties.Items.TryGetValue(PageLanguageItem, out language) ? language : null;
                return Task.CompletedTask;
            },
            OnTokenValidated = context =>
            {
                context.HttpContext.Items[IdTokenItem] = context.TokenEndpointResponse?.IdToken;
                return Task.CompletedTask;
            },
            OnTicketReceived = TicketReceivedAsync,
            OnRemoteFailure = async context =>
            {
                var unavailable = context.Failure is { } failure && IsUnavailable(failure);
                LogFailed(Logger(context.HttpContext), context.Failure?.GetType().Name ?? "unknown");
                await WriteNoticeAsync(context.HttpContext, unavailable ? Unavailable() : Failed());
                context.HandleResponse();
            },
        };
    });

    public static void Map(IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/auth").AllowAnonymous().ExcludeFromDescription();
        // lang is a choice that the person has made elsewhere: it is saved. ui is only the language of the page that the link was on.
        auth.MapGet("/oidc/login", async (string? next, string? lang, string? ui, HttpContext http, AppSettings settings) =>
        {
            if (settings.Sso is null)
            {
                throw AppException.NotFound();
            }
            var properties = new AuthenticationProperties { RedirectUri = LocalPath(next) };
            if (Known(lang) is { } language)
            {
                properties.Items[LanguageItem] = language;
            }
            if (Known(ui) is { } page || (page = SharedLanguage(http)) is not null)
            {
                properties.Items[PageLanguageItem] = page;
            }
            http.Response.Headers.CacheControl = "no-store";
            try
            {
                await http.ChallengeAsync(SchemeName, properties);
            }
            catch (Exception error) when (IsUnavailable(error))
            {
                LogUnavailable(Logger(http), error.GetType().Name);
                await WriteNoticeAsync(http, Unavailable());
            }
        });
        BackchannelLogout.Map(auth);
        auth.MapFallback("{*path}", () => { throw AppException.NotFound(); });
    }

    /// <summary>
    /// For the sign-in page. With single sign-on only it has nothing to ask, so it goes to the provider by itself, but not right
    /// after signing out, and at most once a minute, so that a browser that does not keep the session does not go round and round.
    /// </summary>
    public static (bool Redirect, bool SignedOut) Automatic(HttpContext http, AppSettings settings)
    {
        if (http.Request.Cookies.ContainsKey(SignedOutCookie))
        {
            http.Response.Cookies.Delete(SignedOutCookie, NoteCookie(http, settings, null));
            return (false, true);
        }
        if (settings.Sso is null || settings.LocalLogin || http.Request.Cookies.ContainsKey(AutomaticCookie))
        {
            return (false, false);
        }
        http.Response.Cookies.Append(AutomaticCookie, "1", NoteCookie(http, settings, TimeSpan.FromSeconds(60)));
        return (true, false);
    }

    /// <summary>Where the browser goes to sign out at the provider too. Null for a session that did not come from there, and when the provider does not answer.</summary>
    public static async Task<string?> SignOutAddressAsync(HttpContext http, AppSettings settings, Session session, CancellationToken cancel)
    {
        if (settings.Sso is not { } sso || session.SsoSubject is null)
        {
            return null;
        }
        http.Response.Cookies.Append(SignedOutCookie, "1", NoteCookie(http, settings, TimeSpan.FromMinutes(5)));
        try
        {
            var configuration = await Options(http).ConfigurationManager!.GetConfigurationAsync(cancel);
            if (string.IsNullOrEmpty(configuration.EndSessionEndpoint))
            {
                return null;
            }
            var query = new Dictionary<string, string?> { ["client_id"] = sso.ClientId, ["post_logout_redirect_uri"] = sso.PublicUrl + "/" };
            if (session.IdToken is { } token)
            {
                query["id_token_hint"] = Protector(http).Unprotect(token);
            }
            return QueryHelpers.AddQueryString(configuration.EndSessionEndpoint, query);
        }
        catch (Exception error) when (IsUnavailable(error) || error is CryptographicException)
        {
            // The session here ends in any case.
            LogUnavailable(Logger(http), error.GetType().Name);
            return null;
        }
    }

    public static OpenIdConnectOptions Options(HttpContext http) => http.RequestServices.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>().Get(SchemeName);

    /// <summary>The provider's addresses, keys or tokens could not be fetched.</summary>
    public static bool IsUnavailable(Exception error)
    {
        for (var e = error; e is not null; e = e.InnerException)
        {
            // IDX20803: the configuration was not received, which hides the reason in some cases.
            if (e is HttpRequestException or TaskCanceledException || (e is InvalidOperationException && e.Message.Contains("IDX20803", StringComparison.Ordinal)))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// After every check of the answer, the nonce included. Links the person, starts the session of this application and
    /// finishes the response, so the provider's claims never become a session of their own.
    /// </summary>
    private static async Task TicketReceivedAsync(TicketReceivedContext context)
    {
        var http = context.HttpContext;
        var services = http.RequestServices;
        string? Item(string name) => context.Properties?.Items.TryGetValue(name, out var value) is true ? value : null;
        try
        {
            var settings = services.GetRequiredService<AppSettings>();
            var person = SsoPerson.From(context.Principal!, settings.Sso!.ClientId) ?? throw Failed();
            var token = http.Items[IdTokenItem] as string;
            var chosen = Item(LanguageItem);
            await services.GetRequiredService<SsoAccounts>().SignInAsync(http, person, token is null ? null : Protector(http).Protect(token),
                chosen, Item(PageLanguageItem) ?? BrowserLanguage(http), http.RequestAborted);
            http.Response.Headers.CacheControl = "no-store";
            http.Response.Redirect(LocalPath(context.ReturnUri));
        }
        catch (AppException refused)
        {
            LogRefused(Logger(http), refused.Code);
            await WriteNoticeAsync(http, refused);
        }
        catch (DbUpdateException error)
        {
            // Someone made the same account or organisation at the same moment. Another attempt finds it.
            LogFailed(Logger(http), error.GetType().Name);
            await WriteNoticeAsync(http, Failed());
        }
        context.HandleResponse();
    }

    /// <summary>The application's own page with the code of a message, which it shows in the person's language.</summary>
    private static async Task WriteNoticeAsync(HttpContext http, AppException error)
    {
        http.Response.StatusCode = error.Status;
        http.Response.ContentType = "text/html; charset=utf-8";
        http.Response.Headers.CacheControl = "no-store";
        var file = http.RequestServices.GetRequiredService<IWebHostEnvironment>().WebRootFileProvider.GetFileInfo("index.html");
        var html = $"<!doctype html><html lang=\"en\"><title>Security Audit Toolkit</title><div id=\"root\"><p>{WebUtility.HtmlEncode(error.Message)}</p><p><a href=\"/\">Security Audit Toolkit</a></p></div></html>";
        if (file.Exists)
        {
            using var reader = new StreamReader(file.CreateReadStream());
            html = await reader.ReadToEndAsync(http.RequestAborted);
        }
        await http.Response.WriteAsync(html.Replace("<div id=\"root\"", $"<div id=\"root\" data-notice=\"{error.Code}\"", StringComparison.Ordinal), http.RequestAborted);
    }

    private static AppException Failed() => new(400, "sso_failed", "Signing in did not succeed. Try again.");
    private static AppException Unavailable() => new(503, "sso_unavailable", "The sign-in service does not answer. Try again in a moment.");

    /// <summary>A path inside this application, with its query and fragment. Anything else, such as //example.com, is the front page.</summary>
    private static string LocalPath(string? path)
    {
        static bool IsLocal(string? p) => p is ['/', ..] && p is not ['/', '/' or '\\', ..] && !p.Any(char.IsControl) && !p.StartsWith("/auth/", StringComparison.OrdinalIgnoreCase);
        // The host is only for reading the path, whose letters outside ASCII cannot be in a header as they are.
        if (!IsLocal(path) || !Uri.TryCreate("http://localhost" + path, UriKind.Absolute, out var address))
        {
            return "/";
        }
        var written = address.PathAndQuery + address.Fragment;
        return IsLocal(written) ? written : "/";
    }

    private static string? Known(string? language) => language is "en" or "fi" ? language : null;

    /// <summary>The language in the cookie of the start page, which docs/administration.md describes.</summary>
    private static string? SharedLanguage(HttpContext http) =>
        http.Request.Cookies.TryGetValue("workbench_preferences", out var cookie) && SharedLanguagePart().Match(cookie) is { Success: true } match ? match.Groups[1].Value : null;

    [GeneratedRegex("(?:^|&)language=(en|fi)(?:&|$)")]
    private static partial Regex SharedLanguagePart();

    private static string BrowserLanguage(HttpContext http) => http.Request.GetTypedHeaders().AcceptLanguage.OrderByDescending(l => l.Quality ?? 1)
        .Select(l => Known(l.Value.ToString().Split('-')[0].ToLowerInvariant())).FirstOrDefault(l => l is not null) ?? "en";

    private static IDataProtector Protector(HttpContext http) => http.RequestServices.GetRequiredService<IDataProtectionProvider>().CreateProtector("id-token");

    private static CookieOptions NoteCookie(HttpContext http, AppSettings settings, TimeSpan? lifetime) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        Secure = settings.RequireHttps || http.Request.IsHttps,
        Path = "/",
        IsEssential = true,
        MaxAge = lifetime,
    };

    private static ILogger Logger(HttpContext http) => http.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(SingleSignOn));

    // Only kinds of errors: a message of the handler can carry parts of the provider's answer.
    [LoggerMessage(Level = LogLevel.Warning, Message = "The single sign-on provider does not answer: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Single sign-on failed: {Reason}")]
    private static partial void LogFailed(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Information, Message = "Single sign-on was refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string reason);
}
