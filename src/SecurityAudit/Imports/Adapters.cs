using System.Globalization;
using System.Text;
using System.Text.Json;
using SecurityAudit.Data;
using SecurityAudit.Reports;

namespace SecurityAudit.Imports;

public sealed record ParsedFinding(Severity Severity, string Code, string Title, string Detail, string CategoryKey);

/// <param name="Outcome">pass, attention or fail: what the report itself says, or what its findings mean.</param>
public sealed record ParsedReport(string Adapter, string FormatVersion, string? ToolVersion, string Title, string Outcome,
    IReadOnlyDictionary<string, string> Facts, IReadOnlyList<ParsedFinding> Findings)
{
    /// <summary>The day the data describes, when the report has it.</summary>
    public DateOnly? DataFrom { get; init; }
}

/// <summary>
/// Reads one documented report format. An adapter only reads the supplied bytes: it opens no files, starts no tools and
/// makes no connections.
/// </summary>
public interface IImportAdapter
{
    string Key { get; }
    /// <summary>The versions of the format that this adapter reads.</summary>
    IReadOnlyList<string> Versions { get; }
    /// <summary>The control category that the findings belong to.</summary>
    string CategoryKey { get; }
    /// <summary>Whether the content is this format in any version, so that an unknown version gives a clear answer.</summary>
    bool Recognises(SuppliedData data);
    ParsedReport Parse(SuppliedData data, DateOnly today);
}

/// <summary>The supplied bytes as strict UTF-8 text, and as JSON when they are JSON.</summary>
public sealed class SuppliedData
{
    public const int MaxBytes = 10 * 1024 * 1024;

    private SuppliedData(string text, JsonElement? json, string language)
    {
        Text = text;
        Json = json;
        Finnish = language == "fi";
    }

    private bool Finnish { get; }

    /// <summary>The findings are written in the language of the organisation.</summary>
    public string In(string english, string finnish) => Finnish ? finnish : english;

    public string Text { get; }
    public JsonElement? Json { get; }

    public static SuppliedData Read(byte[] content, string language)
    {
        if (content.Length > MaxBytes)
        {
            throw new AppException(413, "too_large", "A report may have at most 10 MB.");
        }
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(content.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? content.AsSpan(3) : content);
        }
        catch (DecoderFallbackException)
        {
            throw Bad("The file is not UTF-8 text.");
        }
        if (text.TrimStart() is not ['{' or '[', ..])
        {
            return new SuppliedData(text, null, language);
        }
        try
        {
            using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 64, AllowDuplicateProperties = false });
            return new SuppliedData(text, document.RootElement.Clone(), language);
        }
        catch (JsonException)
        {
            throw Bad("The file is not valid JSON.");
        }
    }

    public static AppException Bad(string message) => new(422, "import_invalid", message);

    public static AppException Version(IImportAdapter adapter, string found) => new(422, "import_version",
        $"This is a {adapter.Key} report of version {Short(found)}. Supported: {string.Join(", ", adapter.Versions)}.");

    public static string Short(string text, int max = 60) => text.Length > max ? text[..max] + "…" : text;
}

/// <summary>Chooses the adapter for a file, and applies the common limits.</summary>
public sealed class ImportReader(IEnumerable<IImportAdapter> adapters)
{
    public const int MaxFindings = 5000;

    public IReadOnlyList<IImportAdapter> Adapters { get; } = [.. adapters];

    /// <param name="adapter">The key of the adapter that the person chose, or null to recognise the format.</param>
    public ParsedReport Read(byte[] content, string? adapter, DateOnly today, string language)
    {
        var data = SuppliedData.Read(content, language);
        var chosen = string.IsNullOrEmpty(adapter)
            ? Adapters.FirstOrDefault(a => a.Recognises(data)) ?? throw new AppException(422, "import_unknown", "The format of the file was not recognised.")
            : Adapters.FirstOrDefault(a => a.Key == adapter) ?? throw AppException.Invalid("adapter", "Unknown format.");
        if (!chosen.Recognises(data))
        {
            throw new AppException(422, "import_mismatch", $"The file is not a {chosen.Key} report.");
        }
        ParsedReport report;
        try
        {
            report = chosen.Parse(data, today);
        }
        // The readers below throw these when a field is missing or has another type.
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw SuppliedData.Bad($"The {chosen.Key} report is missing a required field or has a value of the wrong type.");
        }
        if (report.Findings.Count > MaxFindings)
        {
            throw SuppliedData.Bad($"The report has more than {MaxFindings} findings. Split or filter it first.");
        }
        return report with
        {
            Title = Clean(report.Title, 200),
            ToolVersion = report.ToolVersion is null ? null : Clean(report.ToolVersion, 60),
            Facts = report.Facts.Take(40).ToDictionary(f => Clean(f.Key, 60), f => Clean(f.Value, 300)),
            Findings = [.. report.Findings.Select(f => f with { Code = Clean(f.Code, 80), Title = Clean(f.Title, 300), Detail = Clean(f.Detail, 2000) })],
        };
    }

    /// <summary>Text of a report is untrusted: no control characters, a limited length, and no credentials.</summary>
    private static string Clean(string text, int max)
    {
        var clean = Redactor.Secrets(new string([.. text.Select(c => char.IsControl(c) && c != '\n' ? ' ' : c)]).Trim());
        return clean.Length > max ? clean[..(max - 1)] + "…" : clean;
    }
}

internal static class JsonReading
{
    public static bool Has(this JsonElement? json, string name, out JsonElement value)
    {
        value = default;
        return json is { ValueKind: JsonValueKind.Object } element && element.TryGetProperty(name, out value);
    }

    public static string Text(this JsonElement json, string name) =>
        json.GetProperty(name).GetString() ?? throw new FormatException(name);

    public static string? TextOrNull(this JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static int Count(this JsonElement json, string name) =>
        json.GetProperty(name).GetInt32() is >= 0 and var count ? count : throw new FormatException(name);

    public static JsonElement.ArrayEnumerator List(this JsonElement json, string name) => json.GetProperty(name).EnumerateArray();

    /// <summary>A number or a text as text, for showing the version of an unknown format.</summary>
    public static string Raw(this JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();

    public static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// JSON of <c>config-baseline -format json</c>. That format carries neither a version nor the name of the tool, so it is
/// recognised by its exact shape, and its version is called "unversioned".
/// </summary>
public sealed class ConfigurationBaselineAdapter : IImportAdapter
{
    private static readonly string[] Counts = ["missing", "unexpected", "modified", "total"];

    public string Key => "configuration-baseline";
    public IReadOnlyList<string> Versions => ["unversioned"];
    public string CategoryKey => "endpoint-security";

    public bool Recognises(SuppliedData data) =>
        data.Json.Has("findings", out _) && data.Json.Has("summary", out var summary)
        && summary.ValueKind == JsonValueKind.Object && Counts.All(c => summary.TryGetProperty(c, out _));

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var summary = root.GetProperty("summary");
        var findings = root.List("findings").Select(f =>
        {
            var path = f.Text("path") is { Length: > 0 } p ? p : "(root)";
            return f.Text("status") switch
            {
                "MISSING" => new ParsedFinding(Severity.High, "MISSING", data.In($"Required setting is missing: {path}", $"Vaadittu asetus puuttuu: {path}"), data.In("The approved baseline requires this setting, and the configuration does not have it.", "Hyväksytty perustaso vaatii tämän asetuksen, mutta sitä ei ole määritelty."), CategoryKey),
                "MODIFIED" => new ParsedFinding(Severity.High, "MODIFIED", data.In($"Setting differs from the baseline: {path}", $"Asetus poikkeaa perustasosta: {path}"), data.In("The value is not the approved one. The report does not show values.", "Arvo ei ole hyväksytty. Raportti ei näytä arvoja."), CategoryKey),
                "UNEXPECTED" => new ParsedFinding(Severity.Medium, "UNEXPECTED", data.In($"Setting is not in the baseline: {path}", $"Asetusta ei ole perustasossa: {path}"), data.In("The approved baseline does not allow this setting.", "Hyväksytty perustaso ei salli tätä asetusta."), CategoryKey),
                _ => throw new FormatException("status"),
            };
        }).ToList();
        if (summary.Count("total") != findings.Count)
        {
            throw SuppliedData.Bad("The summary of the report does not match its findings: the file may be incomplete.");
        }
        return new ParsedReport(Key, "unversioned", null, data.In("Configuration compared with its baseline", "Asetusten vertailu perustasoon"), findings.Count == 0 ? "pass" : "fail",
            Counts.ToDictionary(c => c, c => JsonReading.Number(summary.Count(c))), findings);
    }
}

/// <summary>JSON report of <c>restore-evidence verify -json</c>, report_schema_version 1.</summary>
public sealed class RestoreEvidenceAdapter : IImportAdapter
{
    public string Key => "restore-evidence";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "backup-recovery";

    public bool Recognises(SuppliedData data) =>
        data.Json.Has("report_schema_version", out _) && data.Json.Has("tool", out var tool)
        && tool.ValueKind == JsonValueKind.Object && tool.TextOrNull("name") == "restore-evidence";

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var version = root.GetProperty("report_schema_version");
        if (version.Raw() != "1")
        {
            throw SuppliedData.Version(this, version.Raw());
        }
        var test = root.GetProperty("test");
        var summary = root.GetProperty("summary");
        var findings = new List<ParsedFinding>();
        foreach (var check in root.List("checks"))
        {
            // The format may add kinds within version 1, so an unknown kind is handled by its status alone.
            var what = $"{check.Text("kind")}{(check.TextOrNull("subject") is { } subject ? $": {subject}" : "")}";
            var detail = string.Join(" ", new[]
            {
                check.TextOrNull("expected") is { } expected ? data.In($"Expected {expected}.", $"Odotettu: {expected}.") : null,
                check.TextOrNull("observed") is { } observed ? data.In($"Observed {observed}.", $"Havaittu: {observed}.") : null,
                check.TextOrNull("reason"),
            }.Where(t => t is not null));
            switch (check.Text("status"))
            {
                case "verified":
                    break;
                case "failed":
                    findings.Add(new ParsedFinding(Severity.High, "CHECK_FAILED", data.In($"Restore check failed – {what}", $"Palautustarkistus epäonnistui – {what}"), detail, CategoryKey));
                    break;
                case "not_performed":
                    findings.Add(new ParsedFinding(Severity.Low, "CHECK_NOT_PERFORMED", data.In($"Restore check not performed – {what}", $"Palautustarkistus tekemättä – {what}"), detail, CategoryKey));
                    break;
                default:
                    throw new FormatException("status");
            }
        }
        foreach (var result in root.List("supplied_results"))
        {
            var outcome = result.Text("reported_outcome");
            if (outcome is "fail" or "not_performed")
            {
                findings.Add(new ParsedFinding(outcome == "fail" ? Severity.High : Severity.Low, outcome == "fail" ? "REPORTED_FAIL" : "REPORTED_NOT_PERFORMED",
                    $"{(outcome == "fail" ? data.In("Reported as failed", "Ilmoitettu epäonnistuneeksi") : data.In("Reported as not performed", "Ilmoitettu tekemättömäksi"))} – {result.TextOrNull("description") ?? result.Text("id")}",
                    result.TextOrNull("notes") ?? "", CategoryKey));
            }
        }
        var tool = root.GetProperty("tool");
        return new ParsedReport(Key, "1", tool.TextOrNull("version"), $"{data.In("Restore test", "Palautustesti")} {test.TextOrNull("id")}: {test.TextOrNull("title")}".Trim(' ', ':'),
            root.Text("outcome") switch { "pass" => "pass", "fail" => "fail", "incomplete" => "attention", _ => throw new FormatException("outcome") },
            new Dictionary<string, string>
            {
                ["system"] = test.TextOrNull("system") ?? "",
                ["verified"] = JsonReading.Number(summary.Count("verified")),
                ["failed"] = JsonReading.Number(summary.Count("failed")),
                ["notPerformed"] = JsonReading.Number(summary.Count("not_performed")),
                ["manifestSha256"] = root.GetProperty("manifest").Text("sha256"),
            }, findings)
        {
            DataFrom = test.TextOrNull("restore_completed_at") is { } at && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, out var done)
                ? DateOnly.FromDateTime(done.UtcDateTime) : null,
        };
    }
}

/// <summary>JSON report of <c>retention-auditor --format json</c>, reportVersion 1.x.</summary>
public sealed class DataRetentionAdapter : IImportAdapter
{
    public string Key => "data-retention-auditor";
    public IReadOnlyList<string> Versions => ["1.0"];
    public string CategoryKey => "data-retention";

    public bool Recognises(SuppliedData data) =>
        data.Json.Has("reportVersion", out _) && data.Json.Has("tool", out var tool)
        && tool.ValueKind == JsonValueKind.Object && tool.TextOrNull("name") == "data-retention-auditor";

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var version = root.GetProperty("reportVersion").Raw();
        if (version != "1.0")
        {
            throw SuppliedData.Version(this, version);
        }
        var evaluation = root.GetProperty("evaluation");
        var summary = root.GetProperty("summary");
        var findings = new List<ParsedFinding>();
        foreach (var record in root.List("records"))
        {
            var name = record.TextOrNull("id") is { Length: > 0 } id ? id : record.TextOrNull("path") ?? "?";
            var reason = record.TextOrNull("reason") ?? "";
            switch (record.Text("status"))
            {
                case "overdue":
                    var days = record.TryGetProperty("daysOverdue", out var overdue) && overdue.ValueKind == JsonValueKind.Number ? overdue.GetInt32() : 0;
                    findings.Add(new ParsedFinding(days > 365 ? Severity.High : Severity.Medium, "RETENTION_OVERDUE",
                        data.In($"Kept {days} days over the retention period: {name}", $"Säilytetty {days} päivää yli säilytysajan: {name}"), Sentence(reason), CategoryKey));
                    break;
                case "unknown":
                    findings.Add(new ParsedFinding(Severity.Low, (record.TextOrNull("reasonCode") ?? "unknown").ToUpperInvariant().Replace('-', '_'),
                        data.In($"Retention could not be decided: {name}", $"Säilytysaikaa ei voitu päätellä: {name}"), Sentence(reason), CategoryKey));
                    break;
                case "compliant" or "exempt":
                    break;
                default:
                    throw new FormatException("status");
            }
        }
        return new ParsedReport(Key, version, root.GetProperty("tool").TextOrNull("version"),
            $"{data.In("Retention audit", "Säilytysaikojen tarkastus")}: {evaluation.GetProperty("policy").TextOrNull("name")}",
            summary.Count("overdue") > 0 ? "fail" : summary.Count("unknown") > 0 ? "attention" : "pass",
            new Dictionary<string, string>
            {
                ["records"] = JsonReading.Number(evaluation.GetProperty("inventory").Count("records")),
                ["overdue"] = JsonReading.Number(summary.Count("overdue")),
                ["compliant"] = JsonReading.Number(summary.Count("compliant")),
                ["exempt"] = JsonReading.Number(summary.Count("exempt")),
                ["unknown"] = JsonReading.Number(summary.Count("unknown")),
            }, findings)
        {
            DataFrom = DateTimeOffset.TryParse(evaluation.TextOrNull("asOf"), CultureInfo.InvariantCulture, out var asOf) ? DateOnly.FromDateTime(asOf.DateTime) : null,
        };
    }

    private static string Sentence(string text) => text.Length == 0 ? "" : char.ToUpperInvariant(text[0]) + text[1..] + (text.EndsWith('.') ? "" : ".");
}

/// <summary>JSON report of <c>sbom-release-diff --format json</c>, report_version 1.</summary>
public sealed class SbomReleaseDiffAdapter : IImportAdapter
{
    private static readonly string[] Counts = ["added", "removed", "version_changed", "license_changed", "ambiguous", "unchanged", "warnings"];

    public string Key => "sbom-release-diff";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "supply-chain";

    public bool Recognises(SuppliedData data) =>
        data.Json.Has("report_format", out var format) && format.ValueKind == JsonValueKind.String && format.GetString() == "sbom-release-diff-report";

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var version = root.GetProperty("report_version");
        if (version.Raw() != "1")
        {
            throw SuppliedData.Version(this, version.Raw());
        }
        var summary = root.GetProperty("summary");
        var policy = root.GetProperty("policy");
        var findings = new List<ParsedFinding>();
        foreach (var violated in policy.List("violated"))
        {
            findings.Add(new ParsedFinding(Severity.High, "POLICY_VIOLATED", data.In($"The release breaks the policy \"{violated.GetString()}\"", $"Julkaisu rikkoo sääntöä \"{violated.GetString()}\""), data.In("The release gate of the report was set to fail on this change.", "Raportin julkaisuportti oli asetettu hylkäämään tämä muutos."), CategoryKey));
        }
        foreach (var c in root.List("ambiguous"))
        {
            findings.Add(new ParsedFinding(Severity.Medium, "AMBIGUOUS", data.In($"Component could not be matched: {c.Text("identity")}", $"Komponentille ei löytynyt varmaa vastinetta: {c.Text("identity")}"), data.In($"Reason: {c.Text("reason")}. Check by hand what changed.", $"Syy: {c.Text("reason")}. Tarkista käsin, mikä muuttui."), CategoryKey));
        }
        foreach (var c in root.List("license_changed"))
        {
            findings.Add(new ParsedFinding(Severity.Medium, "LICENSE_CHANGED", data.In($"Licence changed: {Name(c)}", $"Lisenssi muuttui: {Name(c)}"), $"{Licences(c, "old_licenses")} → {Licences(c, "new_licenses")}", CategoryKey));
        }
        foreach (var c in root.List("added"))
        {
            findings.Add(new ParsedFinding(Severity.Low, "COMPONENT_ADDED", $"{data.In("New component", "Uusi komponentti")}: {Name(c)} {c.TextOrNull("version")}".TrimEnd(), $"{data.In("Licence", "Lisenssi")}: {Licences(c, "licenses")}", CategoryKey));
        }
        foreach (var c in root.List("version_changed"))
        {
            findings.Add(new ParsedFinding(Severity.Low, "VERSION_CHANGED", data.In($"Version changed: {Name(c)}", $"Versio muuttui: {Name(c)}"), $"{c.TextOrNull("old_version") ?? "?"} → {c.TextOrNull("new_version") ?? "?"}", CategoryKey));
        }
        foreach (var c in root.List("removed"))
        {
            findings.Add(new ParsedFinding(Severity.Low, "COMPONENT_REMOVED", $"{data.In("Component removed", "Komponentti poistettu")}: {Name(c)} {c.TextOrNull("version")}".TrimEnd(), "", CategoryKey));
        }
        var passed = policy.GetProperty("passed").GetBoolean();
        string Document(string side) => root.GetProperty(side) is var d && d.TryGetProperty("subject", out var s) && s.ValueKind == JsonValueKind.Object
            ? $"{s.Text("name")} {s.TextOrNull("version")}".Trim() : d.Text("file");
        return new ParsedReport(Key, "1", root.GetProperty("tool").TextOrNull("version"), $"{data.In("SBOM comparison", "SBOM-vertailu")}: {Document("old")} → {Document("new")}",
            !passed ? "fail" : findings.Any(f => f.Severity >= Severity.Medium) ? "attention" : "pass",
            Counts.ToDictionary(c => c, c => JsonReading.Number(summary.Count(c))), findings);
    }

    private static string Name(JsonElement c) => c.TextOrNull("group") is { Length: > 0 } group ? $"{group}/{c.Text("name")}" : c.Text("name");

    private static string Licences(JsonElement c, string field) => string.Join(", ", c.List(field).Select(l => l.GetString())) is { Length: > 0 } list ? list : "–";
}

/// <summary>The application's own small format, for any other tool or script. See docs/import-formats.md.</summary>
public sealed class FindingsAdapter : IImportAdapter
{
    public string Key => "findings-json";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "endpoint-security";

    public bool Recognises(SuppliedData data) =>
        data.Json.Has("format", out var format) && format.ValueKind == JsonValueKind.String && format.GetString() == "security-audit-findings";

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var version = root.GetProperty("version").Raw();
        if (version != "1")
        {
            throw SuppliedData.Version(this, version);
        }
        var findings = root.List("findings").Select(f => new ParsedFinding(
            f.Text("severity") switch
            {
                "low" => Severity.Low,
                "medium" => Severity.Medium,
                "high" => Severity.High,
                "critical" => Severity.Critical,
                _ => throw new FormatException("severity"),
            },
            f.TextOrNull("code") ?? "FINDING", f.Text("title"), f.TextOrNull("detail") ?? "", f.TextOrNull("category") ?? CategoryKey)).ToList();
        return new ParsedReport(Key, "1", root.TextOrNull("toolVersion"), root.Text("title"),
            findings.Any(f => f.Severity >= Severity.High) ? "fail" : findings.Count > 0 ? "attention" : "pass",
            new Dictionary<string, string> { ["source"] = root.TextOrNull("source") ?? "", ["findings"] = JsonReading.Number(findings.Count) }, findings)
        {
            DataFrom = DateOnly.TryParseExact(root.TextOrNull("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
        };
    }
}
