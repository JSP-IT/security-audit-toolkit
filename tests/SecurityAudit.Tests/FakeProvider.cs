using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace SecurityAudit.Tests;

/// <summary>
/// A small OpenID Connect provider in the style of Keycloak: its addresses, a key made for the test, a token endpoint that checks
/// the code, the secret and PKCE, and signed tokens. The application reaches it without a network.
/// </summary>
public sealed class FakeProvider : HttpMessageHandler
{
    public const string Issuer = "https://auth.example.test/realms/company";
    public const string ClientId = "security-audit-toolkit";
    public const string PublicUrl = "https://audit.example.test";
    public const string LogoutEvent = "http://schemas.openid.net/event/backchannel-logout";
    private const string Endpoints = Issuer + "/protocol/openid-connect";
    private readonly RSA key = RSA.Create(2048);
    private readonly RSA otherKey = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, (string IdToken, string Challenge)> codes = new();

    /// <summary>Made for the test, so that no secret is in the code.</summary>
    public string ClientSecret { get; } = Guid.NewGuid().ToString("N");
    public bool Down { get; set; }

    public static Dictionary<string, object?> Person(string subject, string? email, params string[] roles) => new()
    {
        ["sub"] = subject,
        ["email"] = email,
        ["email_verified"] = true,
        ["name"] = "Test " + subject,
        ["sid"] = "session-of-" + subject,
        ["resource_access"] = new Dictionary<string, object> { [ClientId] = new { roles }, ["another-application"] = new { roles = new[] { "admin", "platform-admin" } } },
    };

    /// <summary>What Keycloak sends when a session ends there.</summary>
    public static Dictionary<string, object?> Logout(string? session, string? subject)
    {
        var claims = new Dictionary<string, object?> { ["jti"] = Guid.NewGuid().ToString(), ["events"] = new Dictionary<string, object> { [LogoutEvent] = new { } } };
        if (session is not null)
        {
            claims["sid"] = session;
        }
        if (subject is not null)
        {
            claims["sub"] = subject;
        }
        return claims;
    }

    public string Sign(Dictionary<string, object?> claims) => Sign(claims, key, "test-key");
    public string SignWithUnknownKey(Dictionary<string, object?> claims) => Sign(claims, otherKey, "unknown-key");
    public string SignWithBadSignature(Dictionary<string, object?> claims) => Sign(claims, otherKey, "test-key");

    /// <summary>A code that gives the token once, to the one who knows the verifier of the challenge.</summary>
    public string Code(string idToken, string challenge)
    {
        var code = Guid.NewGuid().ToString("N");
        codes[code] = (idToken, challenge);
        return code;
    }

    private static string Sign(Dictionary<string, object?> claims, RSA rsa, string keyId)
    {
        var now = DateTimeOffset.UtcNow;
        var all = new Dictionary<string, object?> { ["iss"] = Issuer, ["aud"] = ClientId, ["iat"] = now.ToUnixTimeSeconds(), ["exp"] = now.AddMinutes(5).ToUnixTimeSeconds() };
        foreach (var (name, value) in claims)
        {
            all[name] = value;
        }
        return new JsonWebTokenHandler().CreateToken(JsonSerializer.Serialize(all.Where(c => c.Value is not null).ToDictionary()), new SigningCredentials(new RsaSecurityKey(rsa) { KeyId = keyId }, SecurityAlgorithms.RsaSha256));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Down)
        {
            throw new HttpRequestException("The provider does not answer.");
        }
        switch (request.RequestUri!.GetLeftPart(UriPartial.Path))
        {
            case Issuer + "/.well-known/openid-configuration":
                return Json(new
                {
                    issuer = Issuer,
                    authorization_endpoint = Endpoints + "/auth",
                    token_endpoint = Endpoints + "/token",
                    jwks_uri = Endpoints + "/certs",
                    end_session_endpoint = Endpoints + "/logout",
                });
            case Endpoints + "/certs":
                var parameters = key.ExportParameters(false);
                return Json(new { keys = new[] { new { kty = "RSA", use = "sig", alg = "RS256", kid = "test-key", n = Base64UrlEncoder.Encode(parameters.Modulus), e = Base64UrlEncoder.Encode(parameters.Exponent) } } });
            case Endpoints + "/token":
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                return codes.TryRemove(form["code"].ToString(), out var issued) && form["grant_type"] == "authorization_code" && form["client_id"] == ClientId && form["client_secret"] == ClientSecret
                    && form["redirect_uri"] == PublicUrl + "/auth/oidc/callback" && Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString()))) == issued.Challenge
                    ? Json(new { access_token = "opaque", token_type = "Bearer", expires_in = 300, id_token = issued.IdToken })
                    : Json(new { error = "invalid_grant" }, HttpStatusCode.BadRequest);
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            key.Dispose();
            otherKey.Dispose();
        }
        base.Dispose(disposing);
    }

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) => new(status) { Content = JsonContent.Create(body) };
}
