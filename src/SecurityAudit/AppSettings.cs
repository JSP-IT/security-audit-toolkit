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

    public static AppSettings Read(IConfiguration configuration)
    {
        string? Value(string name) => configuration[name] is { Length: > 0 } value ? value : null;
        string? Secret(string name) => Value(name + "_FILE") is { } file ? File.ReadAllText(file).Trim() : Value(name);
        int Number(string name, int fallback, int min, int max) => Value(name) is not { } text ? fallback
            : int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number >= min && number <= max ? number
            : throw new InvalidOperationException($"{name} must be a whole number from {min} to {max}.");
        bool Flag(string name) => Value(name)?.ToLowerInvariant() switch
        {
            null or "false" => false,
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
        };
    }
}
