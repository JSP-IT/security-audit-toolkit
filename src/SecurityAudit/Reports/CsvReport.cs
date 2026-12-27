using System.Globalization;
using System.Text;
using SecurityAudit.Imports;

namespace SecurityAudit.Reports;

/// <summary>One table for a spreadsheet: UTF-8 with a byte order mark, semicolons and decimal commas in Finnish, commas and points in English.</summary>
public static class CsvReport
{
    public static byte[] Render(ReportData report)
    {
        var t = new ReportTexts(report.Language);
        var separator = report.Language == "fi" ? ';' : ',';
        var text = new StringBuilder();
        void Line(params string?[] fields) => text.Append(string.Join(separator, fields.Select(f => Csv.Field(f, separator)))).Append("\r\n");
        string Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        string Number(decimal? value) => value?.ToString("0.0", t.Culture) ?? "";

        switch (report.Kind)
        {
            case "technical":
                Line(t["category"], t["control"], "", t["weight"], t["result"], t["notes"], t["evidence"], t["frameworks"]);
                foreach (var c in report.Assessment!.Controls)
                {
                    Line(c.Category, c.Code, c.Title, Text(c.Weight), t.Of(c.Result), c.Notes, string.Join(" | ", c.Evidence), string.Join(" | ", (c.Frameworks ?? []).Select(f => $"{f.Framework} {f.Reference}")));
                }
                break;
            case "remediation":
                Line(t["risk"], "", t["category"], t["severity"], t["risk_score"], t["status"], t["owner"], t["due"], t["action"], t["assignee"], t["due"], t["status"]);
                foreach (var r in report.Risks.Where(ReportBuilder.IsOpen))
                {
                    foreach (var a in r.Actions.DefaultIfEmpty())
                    {
                        Line($"R-{r.Number}", r.Title, r.Category, t.Of(r.Severity), Text(r.Score), t.Of(r.Status), r.Owner, Date(r.DueOn), a?.Title, a?.Assignee, Date(a?.DueOn), a is null ? "" : t.Of(a.Status));
                    }
                }
                break;
            case "comparison":
                Line(t["category"], t["control"], "", t["earlier"], t["later"], t["difference"]);
                foreach (var c in report.Comparison!.Controls)
                {
                    Line(c.Category, c.Code, c.Title, c.Earlier is { } earlier ? t.Of(earlier) : "", c.Later is { } later ? t.Of(later) : "", t[c.Change]);
                }
                break;
            default:
                var f = report.Figures;
                Line("", t["measure"], t["value"]);
                Line(t["assessment"], report.Assessment!.Title, "");
                Line(t["score"], "%", Number(report.Assessment.Score));
                foreach (var c in report.Categories)
                {
                    Line(t["category"], c.Name, Number(c.Score));
                }
                foreach (var (name, value) in new[] { ("Severity.Critical", f.CriticalRisks), ("Severity.High", f.HighRisks), ("Severity.Medium", f.MediumRisks), ("Severity.Low", f.LowRisks) })
                {
                    Line(t["open_risks"], t[name], Text(value));
                }
                Line(t["risks"], t["accepted_risks"], Text(f.AcceptedRisks));
                Line(t["risks"], t["closed_risks"], Text(f.ClosedRisks));
                Line(t["actions"], t["open_actions"], Text(f.OpenActions));
                Line(t["actions"], t["overdue_actions"], Text(f.OverdueActions));
                break;
        }
        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
