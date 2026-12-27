using System.Security.Cryptography;
using System.Text;

namespace SecurityAudit.Files;

public sealed record StoredFile(string FileName, string ContentType, long Size, string Sha256, bool Encrypted);

/// <summary>
/// Evidence files on disk, one per version, under names that the application makes. With FILE_ENCRYPTION_KEY they are
/// encrypted (AES-256-GCM) and bound to their organisation and version.
/// </summary>
public sealed class FileStore(AppSettings settings, ILogger<FileStore> log)
{
    private const int NonceSize = 12;
    private const int TagSize = 16;

    /// <summary>What may be uploaded. Files are only ever sent back as downloads, never shown in the page.</summary>
    private static readonly Dictionary<string, (string Type, byte[]? Start)> Kinds = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = ("application/pdf", "%PDF-"u8.ToArray()),
        [".png"] = ("image/png", [0x89, 0x50, 0x4E, 0x47]),
        [".jpg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".jpeg"] = ("image/jpeg", [0xFF, 0xD8, 0xFF]),
        [".docx"] = ("application/vnd.openxmlformats-officedocument.wordprocessingml.document", "PK"u8.ToArray()),
        [".xlsx"] = ("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "PK"u8.ToArray()),
        [".pptx"] = ("application/vnd.openxmlformats-officedocument.presentationml.presentation", "PK"u8.ToArray()),
        [".odt"] = ("application/vnd.oasis.opendocument.text", "PK"u8.ToArray()),
        [".ods"] = ("application/vnd.oasis.opendocument.spreadsheet", "PK"u8.ToArray()),
        [".zip"] = ("application/zip", "PK"u8.ToArray()),
        [".txt"] = ("text/plain", null),
        [".log"] = ("text/plain", null),
        [".md"] = ("text/markdown", null),
        [".csv"] = ("text/csv", null),
        [".json"] = ("application/json", null),
        [".xml"] = ("application/xml", null),
        [".yaml"] = ("application/yaml", null),
        [".yml"] = ("application/yaml", null),
        [".html"] = ("text/html", null),
        [".eml"] = ("message/rfc822", null),
    };

    public static bool IsText(string fileName) => Kinds.TryGetValue(Path.GetExtension(fileName), out var kind) && kind.Start is null;

    /// <summary>The name without folders and characters that no file system or header needs.</summary>
    public static string CleanName(string name)
    {
        var last = name.Split('/', '\\')[^1];
        var clean = new string([.. last.Where(c => !char.IsControl(c) && !"<>:\"|?*\u202e\u202d\u2066\u2067\u2068\u2069".Contains(c, StringComparison.Ordinal))]).Trim(' ', '.');
        if (clean.Length > 150)
        {
            var extension = Path.GetExtension(clean);
            clean = clean[..(150 - extension.Length)] + extension;
        }
        return clean.Length > 0 ? clean : "file";
    }

    public async Task<byte[]> ReadUploadAsync(IFormFile? file, CancellationToken cancel)
    {
        if (file is null || file.Length == 0)
        {
            throw AppException.Invalid("file", "Choose a file that is not empty.");
        }
        if (file.Length > settings.MaxUploadBytes)
        {
            throw new AppException(413, "too_large", "The file is too large.");
        }
        using var memory = new MemoryStream((int)file.Length);
        await file.CopyToAsync(memory, cancel);
        return memory.ToArray();
    }

    public async Task<StoredFile> SaveAsync(Guid organization, Guid version, string fileName, byte[] content, CancellationToken cancel)
    {
        var name = CleanName(fileName);
        if (!Kinds.TryGetValue(Path.GetExtension(name), out var kind))
        {
            throw new AppException(415, "file_type", "This type of file is not accepted.");
        }
        if (kind.Start is { } start ? !content.AsSpan().StartsWith(start) : content.Contains((byte)0))
        {
            throw new AppException(415, "file_content", "The content of the file does not match its name.");
        }
        var data = settings.FileKey is { } key ? Encrypt(key, content, organization, version) : content;
        var path = PathOf(organization, version);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // Written under a temporary name first, so a full disk never leaves half a file in its place.
        await File.WriteAllBytesAsync(path + ".tmp", data, cancel);
        File.Move(path + ".tmp", path);
        return new StoredFile(name, kind.Type, content.Length, Convert.ToHexStringLower(SHA256.HashData(content)), settings.FileKey is not null);
    }

    public async Task<byte[]> ReadAsync(Guid organization, Guid version, string sha256, bool encrypted, CancellationToken cancel)
    {
        var path = PathOf(organization, version);
        if (!File.Exists(path))
        {
            throw new AppException(410, "file_missing", "The file is not in the storage.");
        }
        var content = await File.ReadAllBytesAsync(path, cancel);
        if (encrypted)
        {
            var key = settings.FileKey ?? throw new AppException(503, "file_key", "The file is encrypted, and the server has no key for it.");
            content = Decrypt(key, content, organization, version);
        }
        return Convert.ToHexStringLower(SHA256.HashData(content)) == sha256 ? content
            : throw new AppException(409, "file_changed", "The file has changed in the storage since it was uploaded.");
    }

    public void Delete(Guid organization, IEnumerable<Guid> versions)
    {
        foreach (var version in versions)
        {
            try
            {
                File.Delete(PathOf(organization, version));
            }
            catch (IOException error)
            {
                log.LogWarning("The file of version {Version} was not deleted: {Reason}", version, error.GetType().Name);
            }
        }
    }

    public void DeleteOrganization(Guid organization)
    {
        var folder = Path.Combine(settings.DataPath, "files", organization.ToString("N"));
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private string PathOf(Guid organization, Guid version) =>
        Path.Combine(settings.DataPath, "files", organization.ToString("N"), version.ToString("N"));

    private static byte[] Encrypt(byte[] key, byte[] content, Guid organization, Guid version)
    {
        var data = new byte[NonceSize + TagSize + content.Length];
        RandomNumberGenerator.Fill(data.AsSpan(0, NonceSize));
        using var aes = new AesGcm(key, TagSize);
        aes.Encrypt(data.AsSpan(0, NonceSize), content, data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), Bound(organization, version));
        return data;
    }

    private static byte[] Decrypt(byte[] key, byte[] data, Guid organization, Guid version)
    {
        try
        {
            var content = new byte[data.Length - NonceSize - TagSize];
            using var aes = new AesGcm(key, TagSize);
            aes.Decrypt(data.AsSpan(0, NonceSize), data.AsSpan(NonceSize + TagSize), data.AsSpan(NonceSize, TagSize), content, Bound(organization, version));
            return content;
        }
        catch (Exception error) when (error is CryptographicException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new AppException(409, "file_changed", "The file has changed in the storage, or the key is another one.");
        }
    }

    private static byte[] Bound(Guid organization, Guid version) => Encoding.ASCII.GetBytes($"{organization:N}/{version:N}");
}
