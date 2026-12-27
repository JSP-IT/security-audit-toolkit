using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Net.Http.Headers;
using SecurityAudit.Data;

namespace SecurityAudit.Auth;

/// <summary>
/// OpenID Connect Back-Channel Logout 1.0: the provider tells that a person has signed out, wherever that happened, and the
/// sessions here that came from there end at once. The signature of the token is the authorization: no cookie, and so nothing
/// that another site could misuse. The token is never logged.
/// </summary>
public static partial class BackchannelLogout
{
    public const string Path = "/auth/oidc/backchannel-logout";
    public const int MaxBodyBytes = 64 * 1024;
    private const string LogoutEvent = "http://schemas.openid.net/event/backchannel-logout";

    public static void Map(RouteGroupBuilder auth) => auth.MapPost("/oidc/backchannel-logout", async (HttpContext http, AppSettings settings, AuditDb db, ILoggerFactory loggers) =>
    {
        http.Response.Headers.CacheControl = "no-store";
        if (settings.Sso is null)
        {
            throw AppException.NotFound();
        }
        var log = loggers.CreateLogger(typeof(BackchannelLogout));
        (string? Session, string? Subject) ended;
        try
        {
            var token = await ReadAsync(http.Request, http.RequestAborted) ?? throw new SecurityTokenException("no token");
            ended = await CheckAsync(token, SingleSignOn.Options(http), http.RequestAborted);
        }
        catch (SecurityTokenException refused)
        {
            LogRefused(log, refused.GetType() == typeof(SecurityTokenException) ? refused.Message : refused.GetType().Name);
            return Results.Json(new { error = "invalid_request" }, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (Exception error) when (SingleSignOn.IsUnavailable(error))
        {
            LogUnavailable(log, error.GetType().Name);
            return Results.Json(new { error = "unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        // Finished also if the provider hangs up: it does not try again. With a session id the person's other browsers go on.
        await db.Sessions.Where(s => ended.Session != null ? s.SsoSessionId == ended.Session : s.SsoSubject == ended.Subject).ExecuteDeleteAsync(CancellationToken.None);
        return Results.Ok();
    });

    private static async Task<string?> ReadAsync(HttpRequest request, CancellationToken cancel)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var type) || !type.MediaType.Equals("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        var body = new byte[MaxBodyBytes + 1];
        var length = await request.Body.ReadAtLeastAsync(body, body.Length, throwOnEndOfStream: false, cancel);
        return length <= MaxBodyBytes && QueryHelpers.ParseQuery(Encoding.UTF8.GetString(body, 0, length)).TryGetValue("logout_token", out var values) && values.Count == 1 ? values[0] : null;
    }

    /// <summary>
    /// The framework checks the signature, issuer, audience and expiry as in an ID token and with the same keys, which it fetches
    /// again when the key is unknown. The rest is what makes the token a logout token.
    /// </summary>
    private static async Task<(string? Session, string? Subject)> CheckAsync(string token, OpenIdConnectOptions options, CancellationToken cancel)
    {
        // Throws when the provider has never answered. Without this the token would be called invalid.
        await options.ConfigurationManager!.GetConfigurationAsync(cancel);
        var parameters = options.TokenValidationParameters.Clone();
        parameters.ConfigurationManager = options.ConfigurationManager as BaseConfigurationManager;
        var result = await options.TokenHandler.ValidateTokenAsync(token, parameters);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken read)
        {
            throw result.Exception as SecurityTokenException ?? new SecurityTokenException("not readable");
        }
        using var payload = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(read.EncodedPayload));
        var claims = payload.RootElement;
        if (!claims.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Object || !events.TryGetProperty(LogoutEvent, out _))
        {
            throw new SecurityTokenException("not a logout token");
        }
        // An ID token has a nonce, so it is never taken for a logout token.
        if (claims.TryGetProperty("nonce", out _))
        {
            throw new SecurityTokenException("it has a nonce");
        }
        // The same clock as in the framework's own check of the expiry.
        if (!claims.TryGetProperty("iat", out var iat) || iat.ValueKind != JsonValueKind.Number || !iat.TryGetInt64(out var issued) || issued > DateTimeOffset.UtcNow.Add(parameters.ClockSkew).ToUnixTimeSeconds())
        {
            throw new SecurityTokenException("no valid time of issue");
        }
        // A session id that cannot be read must not end all the sessions of the person.
        return claims.TryGetProperty("sid", out _)
            ? (Id(claims, "sid") ?? throw new SecurityTokenException("no valid session id"), null)
            : (null, Id(claims, "sub") ?? throw new SecurityTokenException("no session id or subject"));
    }

    private static string? Id(JsonElement claims, string name) =>
        claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 and <= 255 } id ? id : null;

    [LoggerMessage(Level = LogLevel.Warning, Message = "A sign-out from the single sign-on provider was not checked, because its keys are not available: {Reason}")]
    private static partial void LogUnavailable(ILogger logger, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A sign-out from the single sign-on provider was refused: {Reason}")]
    private static partial void LogRefused(ILogger logger, string reason);
}
