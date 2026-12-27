using System.Globalization;
using System.Text;
using SecurityAudit.Data;

namespace SecurityAudit.Imports;

/// <summary>
/// A CSV inventory of devices and systems. The analysis only compares the supplied values with the day of the import:
/// it contacts nothing. The first column header names the format: asset_v1.
/// </summary>
public sealed class AssetInventoryAdapter : IImportAdapter
{
    private const int StaleUpdateDays = 60;
    private static readonly string[] Known = ["asset_v1", "type", "owner", "system", "supported_until", "last_updated", "encrypted", "backup", "mfa", "admin_users"];

    public string Key => "asset-inventory-csv";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "endpoint-security";

    public bool Recognises(SuppliedData data) => data.Json is null && data.Text.StartsWith("asset_v", StringComparison.Ordinal);

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var rows = Csv.Read(data.Text);
        var header = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToList();
        if (header[0] != "asset_v1")
        {
            throw SuppliedData.Version(this, header[0]["asset_v".Length..]);
        }
        if (header.Except(Known).FirstOrDefault() is { } unknown)
        {
            throw AppException.File("import_column_unknown", $"Unknown column: {SuppliedData.Short(unknown)}. Known: {string.Join(", ", Known)}.", ("column", SuppliedData.Short(unknown)), ("known", string.Join(", ", Known)));
        }
        if (header.GroupBy(h => h).FirstOrDefault(g => g.Count() > 1) is { Key: var twice })
        {
            throw AppException.File("import_column_twice", $"The column {twice} is there twice.", ("column", twice));
        }
        var findings = new List<ParsedFinding>();
        var assets = 0;
        for (var line = 1; line < rows.Count; line++)
        {
            var row = rows[line];
            if (row is [var only] && only.Length == 0)
            {
                continue;
            }
            if (row.Count != header.Count)
            {
                throw AppException.File("import_row_fields", $"Row {line + 1} has {row.Count} fields, and the header has {header.Count}.", ("row", $"{line + 1}"), ("fields", $"{row.Count}"), ("header", $"{header.Count}"));
            }
            string Field(string name) => header.IndexOf(name) is >= 0 and var i ? row[i].Trim() : "";
            DateOnly? Date(string name) => Field(name) is not { Length: > 0 } text ? null
                : DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date
                : throw AppException.File("import_row_date", $"Row {line + 1}: {name} must be a date such as 2026-12-31.", ("row", $"{line + 1}"), ("column", name));
            bool? Flag(string name) => Field(name).ToLowerInvariant() switch
            {
                "" => null,
                "yes" or "true" or "kyllä" => true,
                "no" or "false" or "ei" => false,
                _ => throw AppException.File("import_row_flag", $"Row {line + 1}: {name} must be yes or no.", ("row", $"{line + 1}"), ("column", name)),
            };
            var asset = Field("asset_v1") is { Length: > 0 } name ? name : throw AppException.File("import_row_name", $"Row {line + 1} has no asset name.", ("row", $"{line + 1}"));
            var about = string.Join(", ", new[] { Field("type"), Field("system"), Field("owner") }.Where(t => t.Length > 0));
            void Add(Severity severity, string code, string title, string category) => findings.Add(new ParsedFinding(severity, code, $"{title}: {asset}", about, category));

            assets++;
            if (Date("supported_until") is { } supported)
            {
                if (supported < today)
                {
                    Add(Severity.High, "SUPPORT_ENDED", data.In($"Support ended on {supported:yyyy-MM-dd}", $"Tuki päättyi {supported:d.M.yyyy}"), "update-management");
                }
                else if (supported < today.AddDays(180))
                {
                    Add(Severity.Medium, "SUPPORT_ENDING", data.In($"Support ends on {supported:yyyy-MM-dd}", $"Tuki päättyy {supported:d.M.yyyy}"), "update-management");
                }
            }
            if (Date("last_updated") is { } updated && updated < today.AddDays(-StaleUpdateDays))
            {
                Add(Severity.Medium, "UPDATES_STALE", data.In($"Last updated on {updated:yyyy-MM-dd}", $"Viimeisin päivitys {updated:d.M.yyyy}"), "update-management");
            }
            if (Flag("encrypted") == false)
            {
                Add(Severity.High, "NOT_ENCRYPTED", data.In("Storage is not encrypted", "Tallennustilaa ei ole salattu"), "encryption");
            }
            if (Flag("backup") == false)
            {
                Add(Severity.High, "NO_BACKUP", data.In("No backup", "Ei varmuuskopiota"), "backup-recovery");
            }
            if (Flag("mfa") == false)
            {
                Add(Severity.High, "NO_MFA", data.In("Sign-in without multi-factor authentication", "Kirjautuminen ilman monivaiheista tunnistautumista"), "mfa");
            }
            if (Field("admin_users") is { Length: > 0 } admins)
            {
                if (!int.TryParse(admins, NumberStyles.None, CultureInfo.InvariantCulture, out var count))
                {
                    throw AppException.File("import_row_number", $"Row {line + 1}: admin_users must be a number.", ("row", $"{line + 1}"), ("column", "admin_users"));
                }
                if (count > 3)
                {
                    Add(Severity.Medium, "MANY_ADMINS", data.In($"{count} people have administrator rights", $"{count} henkilöllä on ylläpito-oikeudet"), "admin-privileges");
                }
            }
        }
        if (assets == 0)
        {
            throw AppException.File("import_no_assets", "The inventory has no assets.");
        }
        return new ParsedReport(Key, "1", null, data.In("Asset inventory", "Laiteluettelo"), findings.Any(f => f.Severity >= Severity.High) ? "fail" : findings.Count > 0 ? "attention" : "pass",
            new Dictionary<string, string> { ["assets"] = JsonReading.Number(assets), ["findings"] = JsonReading.Number(findings.Count) }, findings)
        { DataFrom = today };
    }
}

/// <summary>CSV by RFC 4180. The separator is the first comma or semicolon of the header, as Finnish spreadsheets write semicolons.</summary>
public static class Csv
{
    public static List<List<string>> Read(string text)
    {
        var headerEnd = text.IndexOfAny(['\r', '\n']) is >= 0 and var end ? end : text.Length;
        var separator = text.AsSpan(0, headerEnd).IndexOfAny(',', ';') is >= 0 and var at ? text[at] : ',';
        var rows = new List<List<string>>();
        var row = new List<string>();
        var field = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c != '"')
                {
                    field.Append(c);
                }
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else
                {
                    quoted = false;
                }
            }
            else if (c == '"' && field.Length == 0)
            {
                quoted = true;
            }
            else if (c == separator)
            {
                row.Add(field.ToString());
                field.Clear();
            }
            else if (c is '\n' or '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                {
                    i++;
                }
                EndRow();
            }
            else
            {
                field.Append(c);
            }
        }
        if (quoted)
        {
            throw AppException.File("import_quote", "A quoted field does not end.");
        }
        if (field.Length > 0 || row.Count > 0)
        {
            EndRow();
        }
        return rows.Count > 0 ? rows : throw AppException.File("import_empty", "The file is empty.");

        void EndRow()
        {
            row.Add(field.ToString());
            field.Clear();
            rows.Add(row);
            row = [];
        }
    }

    /// <summary>One field for writing. Text that a spreadsheet would run as a formula gets a leading apostrophe.</summary>
    public static string Field(string? value, char separator)
    {
        var text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            text = "'" + text;
        }
        return text.IndexOfAny([separator, '"', '\n', '\r']) >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }
}
