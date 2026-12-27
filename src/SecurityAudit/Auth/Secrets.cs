using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using SecurityAudit.Data;

namespace SecurityAudit.Auth;

/// <summary>Passwords, random tokens and one-time codes.</summary>
public static class Secrets
{
    public const int MinPasswordLength = 12;
    private const string Base32 = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly User Nobody = new() { Email = "", Name = "" };
    private static readonly string NobodysHash = Hasher.HashPassword(Nobody, Token());

    public static string Token() => WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

    /// <summary>For random tokens, whose hash needs no salt and can be searched for.</summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool Same(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(a)), SHA256.HashData(Encoding.UTF8.GetBytes(b)));

    public static string HashPassword(User user, string? password)
    {
        if (password is null || password.Length < MinPasswordLength || password.Length > 200)
        {
            throw AppException.Invalid("password", $"The password needs at least {MinPasswordLength} characters.");
        }
        if (string.Equals(password, user.Email, StringComparison.OrdinalIgnoreCase) || password.Distinct().Count() < 5)
        {
            throw AppException.Invalid("password", "This password is too easy to guess.");
        }
        return Hasher.HashPassword(user, password);
    }

    /// <summary>Takes as long for an unknown person as for a known one.</summary>
    public static bool CheckPassword(User? user, string password)
    {
        var known = user?.PasswordHash;
        var result = Hasher.VerifyHashedPassword(user ?? Nobody, known ?? NobodysHash, password.Length > 200 ? password[..200] : password);
        return known is not null && result != PasswordVerificationResult.Failed;
    }

    public static string NewTotpSecret()
    {
        var bytes = RandomNumberGenerator.GetBytes(20);
        var text = new StringBuilder();
        for (var bit = 0; bit < 160; bit += 5)
        {
            var value = 0;
            for (var i = 0; i < 5; i++)
            {
                value = (value << 1) | ((bytes[(bit + i) / 8] >> (7 - ((bit + i) % 8))) & 1);
            }
            text.Append(Base32[value]);
        }
        return text.ToString();
    }

    /// <summary>The code of a time step: RFC 6238 with SHA-1, six digits and 30 seconds, as every authenticator app has it.</summary>
    public static string TotpCode(string secret, long step)
    {
        var key = new byte[secret.Length * 5 / 8];
        for (var i = 0; i < key.Length * 8; i++)
        {
            var bit = (Base32.IndexOf(secret[i / 5], StringComparison.Ordinal) >> (4 - (i % 5))) & 1;
            key[i / 8] |= (byte)(bit << (7 - (i % 8)));
        }
        Span<byte> counter = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
#pragma warning disable CA5350 // The TOTP standard and the authenticator apps use HMAC-SHA1, which is safe for this use.
        var hash = HMACSHA1.HashData(key, counter);
#pragma warning restore CA5350
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 15)) & int.MaxValue;
        return (value % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>The time step that the code belongs to, now or one step away, and later than the last one used. Otherwise null.</summary>
    public static long? FindTotpStep(string secret, string code, DateTimeOffset now, long lastStep)
    {
        var current = now.ToUnixTimeSeconds() / 30;
        for (var step = current - 1; step <= current + 1; step++)
        {
            if (step > lastStep && Same(TotpCode(secret, step), code))
            {
                return step;
            }
        }
        return null;
    }

    public static string RecoveryCode()
    {
        var text = RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 10);
        return $"{text[..5]}-{text[5..]}";
    }
}
