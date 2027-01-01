using System.Globalization;
using Npgsql;

namespace SecurityAudit;

/// <summary>
/// The settings, from environment variables. Every secret can also come from a file (NAME_FILE), such as a Docker secret.
/// </summary>
public sealed class AppSettings
{
    public required string ConnectionString { get; init; }
    public required string DataPath { get; init; }
    public required string? SetupCode { get; init; }
    public required byte[]? FileKey { get; init; }
    public required string? DemoData { get; init; }
    public required bool RequireHttps { get; init; }
    public required string[] TrustedProxies { get; init; }
    public required int MaxUploadBytes { get; init; }
    public required int SignInsPerMinute { get; init; }
    /// <summary>Hosts that webhooks may reach at a private address and without https.</summary>
    public required string[] PrivateHosts { get; init; }
    /// <summary>The one other site whose page may read the summary with the person's session. Null: none.</summary>
    public required string? SummaryOrigin { get; init; }
    /// <summary>Where people open this application, for the links in files. Null when it is not set, or is not such an address.</summary>
    public required string? PublicUrl { get; init; }
    /// <summary>The single sign-on provider. Null when everybody signs in here.</summary>
    public required SsoSettings? Sso { get; init; }
    /// <summary>Whether people can have a password here. Always true without single sign-on.</summary>
    public required bool LocalLogin { get; init; }

    public static AppSettings Read(IConfiguration configuration)
    {
        string? Value(string name) => configuration[name] is { Length: > 0 } value ? value : null;
        string? Secret(string name) => Value(name + "_FILE") is { } file ? File.ReadAllText(file).Trim() : Value(name);
        int Number(string name, int fallback, int min, int max) => Value(name) is not { } text ? fallback
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number
            : throw new InvalidOperationException($"{name} must be a whole number from {min} to {max}.");
        bool Flag(string name, bool fallback = false) => Value(name)?.ToLowerInvariant() switch
        {
            null => fallback,
            "false" => false,
            "true" => true,
            _ => throw new InvalidOperationException($"{name} must be true or false."),
        };

        var connection = new NpgsqlConnectionStringBuilder
        {
            Host = Value("DB_HOST") ?? "localhost",
            Port = Number("DB_PORT", 5432, 1, 65535),
            Database = Value("DB_NAME") ?? "securityaudit",
            Username = Value("DB_USER") ?? "securityaudit",
            Password = Secret("DB_PASSWORD"),
            SslMode = Enum.TryParse<SslMode>(Value("DB_SSL_MODE") ?? "Prefer", ignoreCase: true, out var ssl) ? ssl
                : throw new InvalidOperationException("DB_SSL_MODE must be Disable, Prefer, Require, VerifyCA or VerifyFull."),
            RootCertificate = Value("DB_SSL_ROOT_CERT"),
            // The connection uses a password. Looking for Kerberos would only write an error of a missing library to the log.
            GssEncryptionMode = GssEncryptionMode.Disable,
            MaxPoolSize = Number("DB_POOL_SIZE", 30, 1, 500),
        };

        byte[]? key = null;
        if (Secret("FILE_ENCRYPTION_KEY") is { } encoded)
        {
            var buffer = new byte[encoded.Length];
            if (!Convert.TryFromBase64String(encoded, buffer, out var length) || length != 32)
            {
                throw new InvalidOperationException("FILE_ENCRYPTION_KEY must be 32 bytes in base64 (openssl rand -base64 32).");
            }
            key = buffer[..32];
        }
        var demo = Value("DEMO_DATA")?.ToLowerInvariant();
        if (demo is not (null or "false" or "en" or "fi"))
        {
            throw new InvalidOperationException("DEMO_DATA must be en, fi or false.");
        }

        var sso = ReadSso(Value, Secret, Flag("OIDC_ALLOW_HTTP"));
        var localLogin = Flag("AUTH_LOCAL_LOGIN", fallback: true);
        if (sso is null && !localLogin)
        {
            throw new InvalidOperationException("AUTH_LOCAL_LOGIN=false needs single sign-on: set OIDC_ISSUER too.");
        }

        return new AppSettings
        {
            ConnectionString = connection.ConnectionString,
            DataPath = Path.GetFullPath(Value("DATA_PATH") ?? "data"),
            SetupCode = Secret("SETUP_CODE"),
            FileKey = key,
            DemoData = demo == "false" ? null : demo,
            RequireHttps = Flag("REQUIRE_HTTPS"),
            TrustedProxies = (Value("TRUSTED_PROXIES") ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries),
            MaxUploadBytes = Number("MAX_UPLOAD_MB", 25, 1, 200) * 1024 * 1024,
            SignInsPerMinute = Number("SIGN_INS_PER_MINUTE", 10, 1, 100000),
            PrivateHosts = (Value("OUTBOUND_PRIVATE_HOSTS") ?? "").Split([',', ' '], StringSplitOptions.RemoveEmptyEntries),
            SummaryOrigin = Value("SUMMARY_ORIGIN") is not { } origin || IsOrigin(origin) ? Value("SUMMARY_ORIGIN")
                : throw new InvalidOperationException("SUMMARY_ORIGIN must be one origin as a browser sends it, such as https://workbench.example.com: in small letters, without a path and without a slash at the end."),
            PublicUrl = ReadPublicUrl(Value),
            Sso = sso,
            LocalLogin = localLogin,
        };
    }

    private static bool IsOrigin(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url.GetLeftPart(UriPartial.Authority) == text && url.UserInfo.Length == 0 && !text.Contains('*', StringComparison.Ordinal);

    private static string? ReadPublicUrl(Func<string, string?> value) =>
        Uri.TryCreate(value("PUBLIC_URL"), UriKind.Absolute, out var url) && url.Scheme is "https" or "http" && url.PathAndQuery == "/" && url.Fragment.Length == 0 && url.UserInfo.Length == 0
            ? url.GetLeftPart(UriPartial.Authority) : null;

    /// <summary>Half of the settings stops the start, so that nobody believes that single sign-on is on when it is not.</summary>
    private static SsoSettings? ReadSso(Func<string, string?> value, Func<string, string?> secret, bool allowHttp)
    {
        if (value("OIDC_ISSUER") is not { } issuer)
        {
            string[] others = ["OIDC_CLIENT_ID", "OIDC_CLIENT_SECRET", "OIDC_CLIENT_SECRET_FILE", "OIDC_ORGANIZATION"];
            return others.FirstOrDefault(name => value(name) is not null) is { } name
                ? throw new InvalidOperationException($"{name} is set without OIDC_ISSUER. Set the issuer too, or remove the setting.") : null;
        }
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var address) || address.Scheme is not ("https" or "http") || address.Query.Length > 0 || address.Fragment.Length > 0 || address.UserInfo.Length > 0)
        {
            throw new InvalidOperationException("OIDC_ISSUER must be the address of the provider, such as https://auth.example.com/realms/company.");
        }
        if (address.Scheme == "http" && !allowHttp && address.Host != "localhost" && !address.Host.EndsWith(".localhost", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("OIDC_ISSUER must use https. In a closed test network OIDC_ALLOW_HTTP=true allows http.");
        }
        return new SsoSettings
        {
            Issuer = issuer,
            ClientId = value("OIDC_CLIENT_ID") ?? "security-audit-toolkit",
            ClientSecret = secret("OIDC_CLIENT_SECRET") is { Length: > 0 } text ? text
                : throw new InvalidOperationException("Single sign-on needs OIDC_CLIENT_SECRET or OIDC_CLIENT_SECRET_FILE."),
            ProviderName = value("OIDC_PROVIDER_NAME")?.Trim(),
            PublicUrl = ReadPublicUrl(value)
                ?? throw new InvalidOperationException("Single sign-on needs PUBLIC_URL: the address where people open this application, such as https://audit.example.com, without a path."),
            Organization = value("OIDC_ORGANIZATION")?.Trim() is { Length: > 0 } organization
                ? organization.Length <= 160 ? organization : throw new InvalidOperationException("OIDC_ORGANIZATION can have at most 160 characters.") : null,
        };
    }
}

/// <summary>An OpenID Connect provider, such as Keycloak, where people sign in and get their roles.</summary>
public sealed class SsoSettings
{
    public required string Issuer { get; init; }
    public required string ClientId { get; init; }
    public required string ClientSecret { get; init; }
    /// <summary>The name on the button. Null: "single sign-on" in the person's language.</summary>
    public required string? ProviderName { get; init; }
    /// <summary>Where people open this application. The addresses given to the provider come from it, never from a request.</summary>
    public required string PublicUrl { get; init; }
    /// <summary>The organisation that the provider's roles are for. Null: the only one.</summary>
    public required string? Organization { get; init; }

    /// <summary>Whether this is the name of the organisation in the setting.</summary>
    public bool Names(string organization) => string.Equals(organization.Trim(), Organization, StringComparison.OrdinalIgnoreCase);
}
