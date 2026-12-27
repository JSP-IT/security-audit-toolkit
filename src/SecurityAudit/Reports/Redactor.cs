using System.Text.RegularExpressions;

namespace SecurityAudit.Reports;

/// <summary>
/// Replaces sensitive information in text. It finds known patterns, so it lowers the risk of a leak but does not prove
/// that a text has nothing sensitive in it. Every expression has a time limit and runs without backtracking.
/// </summary>
public static partial class Redactor
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly Dictionary<string, (string En, string Fi)> Marks = new()
    {
        ["value"] = ("[redacted]", "[peitetty]"),
        ["key"] = ("[redacted key]", "[peitetty avain]"),
        ["token"] = ("[redacted token]", "[peitetty tunniste]"),
        ["email"] = ("[redacted email]", "[peitetty sähköposti]"),
        ["account"] = ("[redacted account]", "[peitetty tilinumero]"),
        ["identity"] = ("[redacted identity code]", "[peitetty henkilötunnus]"),
        ["address"] = ("[redacted address]", "[peitetty osoite]"),
    };

    /// <summary>What replaces a piece of text. Without a language it is a name that the user interface translates.</summary>
    private static string Mark(string kind, string language) => language switch
    {
        "" => $"{{redacted.{kind}}}",
        "fi" => Marks[kind].Fi,
        _ => Marks[kind].En,
    };

    /// <summary>Removes only credentials: used for everything that is stored from imports and for the audit log.</summary>
    public static string Secrets(string text, string language)
    {
        if (string.IsNullOrEmpty(text))
        {
            return "";
        }
        text = PrivateKey().Replace(text, Mark("key", language));
        text = Authorization().Replace(text, m => IsCredential(m) ? $"{m.Groups[1].Value} {Mark("value", language)}" : m.Value);
        text = UrlPassword().Replace(text, $"$1{Mark("value", language)}@");
        text = Assignment().Replace(text, $"$1$2{Mark("value", language)}");
        return KnownToken().Replace(text, Mark("token", language));
    }

    /// <summary>Removes credentials, personal identifiers, network addresses and the organisation's own words.</summary>
    public static string All(string text, IEnumerable<string> terms, string language)
    {
        text = Secrets(text, language);
        text = Email().Replace(text, Mark("email", language));
        text = Iban().Replace(text, Mark("account", language));
        text = PersonalId().Replace(text, Mark("identity", language));
        text = Ipv4().Replace(text, Mark("address", language));
        text = Ipv6().Replace(text, Mark("address", language));
        text = Mac().Replace(text, Mark("address", language));
        foreach (var term in terms.Where(t => t.Length > 1).OrderByDescending(t => t.Length))
        {
            text = text.Replace(term, Mark("value", language), StringComparison.OrdinalIgnoreCase);
        }
        // A report that was imported in the other language has its marks already.
        foreach (var (en, fi) in Marks.Values)
        {
            text = language == "fi" ? text.Replace(en, fi, StringComparison.Ordinal) : text.Replace(fi, en, StringComparison.Ordinal);
        }
        return text;
    }

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[^-]*(-----END [A-Z ]*PRIVATE KEY-----)?", Options)]
    private static partial Regex PrivateKey();

    /// <summary>
    /// "Basic" and "bearer" are ordinary words too, as in "basic protection". Basic is followed by a name and a password in
    /// base64, and a token has numbers or is longer than words are.
    /// </summary>
    private static bool IsCredential(Match match)
    {
        var value = match.Groups[2].Value;
        if (!match.Groups[1].ValueSpan.Equals("basic", StringComparison.OrdinalIgnoreCase))
        {
            return value.Length >= 24 || value.Any(char.IsAsciiDigit);
        }
        var bytes = new byte[value.Length];
        return Convert.TryFromBase64String(value, bytes, out var length) && bytes.AsSpan(0, length).Contains((byte)':');
    }

    [GeneratedRegex(@"\b(bearer|basic)\s+([a-z0-9._~+/=-]{8,})", Options)]
    private static partial Regex Authorization();

    [GeneratedRegex(@"(\b[a-z][a-z0-9+.-]*://[^\s:/@]*:)[^\s@/]+@", Options)]
    private static partial Regex UrlPassword();

    [GeneratedRegex("""(\b[\w-]*(?:password|passwd|pwd|secret|api[_-]?key|access[_-]?key|token|salasana)["']?)(\s*[:=]\s*)(\[(?:redacted|peitetty)[^\]\r\n]*\]|\{redacted\.[a-z]+\}|"[^"\r\n]*"|'[^'\r\n]*'|[^\s,;}&]+)""", Options)]
    private static partial Regex Assignment();

    [GeneratedRegex(@"\b(?:AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{30,}|github_pat_[A-Za-z0-9_]{30,}|xox[abprs]-[A-Za-z0-9-]{10,}|eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex KnownToken();

    [GeneratedRegex(@"\b[a-z0-9._%+-]+@[a-z0-9-]+(?:\.[a-z0-9-]+)+", Options)]
    private static partial Regex Email();

    [GeneratedRegex(@"\b[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){3,7}(?: ?[A-Z0-9]{1,3})?\b", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex Iban();

    /// <summary>The Finnish personal identity code, with the separators in use since 2023.</summary>
    [GeneratedRegex(@"\b[0-3]\d[01]\d{3}[-+A-FU-Y]\d{3}[0-9A-Y]\b", Options)]
    private static partial Regex PersonalId();

    [GeneratedRegex(@"\b(?:(?:25[0-5]|2[0-4]\d|1?\d?\d)\.){3}(?:25[0-5]|2[0-4]\d|1?\d?\d)\b", Options)]
    private static partial Regex Ipv4();

    [GeneratedRegex(@"\b(?:[0-9a-f]{1,4}:){7}[0-9a-f]{1,4}\b|\b(?:[0-9a-f]{1,4}:){1,6}(?::[0-9a-f]{1,4}){1,6}\b|\b(?:[0-9a-f]{1,4}:){2,7}:", Options)]
    private static partial Regex Ipv6();

    [GeneratedRegex(@"\b(?:[0-9a-f]{2}[:-]){5}[0-9a-f]{2}\b", Options)]
    private static partial Regex Mac();
}
