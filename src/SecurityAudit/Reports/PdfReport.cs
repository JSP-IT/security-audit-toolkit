using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using SecurityAudit.Data;

namespace SecurityAudit.Reports;

/// <summary>The report as a PDF for people, A4.</summary>
public sealed class PdfReport
{
    private const double Width = 174;
    private const int BarSteps = 20;
    private static readonly Color Ink = new(0x19, 0x19, 0x19);
    private static readonly Color Muted = new(0x55, 0x5b, 0x66);
    private static readonly Color Rule = new(0xd5, 0xd9, 0xe0);
    private static readonly Color Stripe = new(0xf1, 0xf4, 0xf8);
    private static readonly Color Accent = new(0x1b, 0x4f, 0x9c);
    private static readonly Color Bar = new(0x25, 0x7d, 0xe0);
    private static readonly Color Track = new(0xdc, 0xe8, 0xf8);
    private readonly ReportData report;
    private readonly ReportTexts t;
    private readonly Document document = new();
    private readonly Section section;

    private PdfReport(ReportData report)
    {
        this.report = report;
        t = new ReportTexts(report.Language);
        document.Info.Title = $"{t[report.Kind]} – {report.Organization}";
        document.Info.Author = report.Organization;
        var normal = document.Styles[StyleNames.Normal]!;
        normal.Font.Name = LatoFontResolver.FamilyName;
        normal.Font.Size = 9.5;
        normal.Font.Color = Ink;
        normal.ParagraphFormat.LineSpacingRule = LineSpacingRule.Multiple;
        normal.ParagraphFormat.LineSpacing = 1.15;
        foreach (var (name, size, before) in new[] { (StyleNames.Heading1, 20.0, 0.0), (StyleNames.Heading2, 13.0, 7.0), (StyleNames.Heading3, 10.5, 4.0) })
        {
            var style = document.Styles[name]!;
            (style.Font.Size, style.Font.Bold, style.Font.Color) = (size, true, name == StyleNames.Heading3 ? Ink : Accent);
            (style.ParagraphFormat.SpaceBefore, style.ParagraphFormat.SpaceAfter, style.ParagraphFormat.KeepWithNext) = (Unit.FromMillimeter(before), Unit.FromMillimeter(2), true);
        }
        section = document.AddSection();
        section.PageSetup = document.DefaultPageSetup.Clone();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromMillimeter(18);
        section.PageSetup.TopMargin = Unit.FromMillimeter(18);
        section.PageSetup.BottomMargin = Unit.FromMillimeter(20);
    }

    public static byte[] Render(ReportData report)
    {
        LatoFontResolver.EnsureRegistered();
        var pdf = new PdfReport(report);
        pdf.Compose();
        var renderer = new PdfDocumentRenderer { Document = pdf.document };
        renderer.RenderDocument();
        using var stream = new MemoryStream();
        renderer.PdfDocument.Save(stream, false);
        return stream.ToArray();
    }

    private void Compose()
    {
        Head();
        switch (report.Kind)
        {
            case "executive":
                Score();
                Conclusions();
                Figures();
                Categories();
                TopRisks();
                OpenActions();
                Gaps();
                AcceptedRisks();
                break;
            case "technical":
                Score();
                Conclusions();
                Categories();
                Controls();
                RiskList(ReportBuilder.IsOpen, "open_risks");
                AcceptedRisks();
                break;
            case "remediation":
                Figures();
                Plan();
                AcceptedRisks();
                break;
            default:
                Comparison();
                break;
        }
    }

    private void Head()
    {
        var footer = section.Footers.Primary.AddParagraph();
        (footer.Format.Font.Size, footer.Format.Font.Color) = (8, Muted);
        footer.AddText($"{report.Organization}  ·  {t[report.Kind]}  ·  {t["page"]} ");
        footer.AddPageField();
        footer.AddText(" / ");
        footer.AddNumPagesField();

        Small(report.Organization);
        section.AddParagraph(t[report.Kind], StyleNames.Heading1);
        if (report.Assessment is { } a)
        {
            section.AddParagraph(a.Title).Format.Font.Bold = true;
            Small(string.Join("  ·  ", new[]
            {
                $"{t["template"]}: {a.Template} (v{a.TemplateVersion})",
                $"{t["status"]}: {t.Of(a.Status)}",
                a.CompletedAt is { } at ? $"{t["completed"]}: {t.Date(DateOnly.FromDateTime(at))}" : null,
                a.Lead is { } lead ? $"{t["lead"]}: {lead}" : null,
            }.OfType<string>()));
            if (a.Scope.Length > 0)
            {
                Small($"{t["scope"]}: {a.Scope}");
            }
            if (a.Status != AssessmentStatus.Completed)
            {
                section.AddParagraph(t["not_completed"]).Format.Font.Bold = true;
            }
        }
        Small($"{t["generated"]} {report.GeneratedAt:yyyy-MM-dd HH:mm} UTC, {t["by"]} {report.GeneratedBy}");
        // The notice is at the beginning, where nobody misses it.
        var notice = section.AddParagraph(report.Notice + (report.Redacted ? " " + t["redacted"] : ""));
        notice.Format.Shading.Color = Stripe;
        notice.Format.Borders.Left = new Border { Width = 2, Color = Accent };
        notice.Format.Borders.Distance = Unit.FromMillimeter(2);
        notice.Format.LeftIndent = Unit.FromMillimeter(3);
        notice.Format.RightIndent = Unit.FromMillimeter(3);
        (notice.Format.SpaceBefore, notice.Format.SpaceAfter) = (Unit.FromMillimeter(5), Unit.FromMillimeter(4));
        notice.Format.Font.Size = 8.5;
    }

    private void Score()
    {
        Heading(t["score"]);
        var score = section.AddParagraph(t.Percent(report.Assessment!.Score));
        (score.Format.Font.Size, score.Format.Font.Bold) = (26, true);
        if (report.Comparison is { EarlierScore: { } earlier, LaterScore: { } later } comparison)
        {
            section.AddParagraph($"{t["change"]} ({comparison.EarlierTitle}): {(later - earlier).ToString("+0.#;−0.#;0", t.Culture)} {t["points"]}");
        }
        Small(t["score_note"]);
    }

    private void Conclusions()
    {
        if (report.Assessment!.Summary.Length > 0)
        {
            Heading(t["conclusions"]);
            Text(report.Assessment.Summary);
        }
    }

    private void Figures()
    {
        Heading(t["key_figures"]);
        var f = report.Figures;
        var table = NewTable((60, t["measure"]), (30, t["value"]));
        Row(table, t["open_risks"], Number(f.OpenRisks));
        Row(table, "– " + t["Severity.Critical"], Number(f.CriticalRisks));
        Row(table, "– " + t["Severity.High"], Number(f.HighRisks));
        Row(table, "– " + t["Severity.Medium"], Number(f.MediumRisks));
        Row(table, "– " + t["Severity.Low"], Number(f.LowRisks));
        Row(table, t["accepted_risks"], Number(f.AcceptedRisks));
        Row(table, t["closed_risks"], Number(f.ClosedRisks));
        Row(table, t["open_actions"], Number(f.OpenActions));
        Row(table, t["overdue_actions"], Number(f.OverdueActions));
        if (report.Assessment is not null)
        {
            Row(table, t["evidence_coverage"], $"{f.EvidenceCovered} / {f.EvidenceRequired}");
        }
    }

    /// <summary>A bar for each category, drawn from table cells, with its number beside it.</summary>
    private void Categories()
    {
        Heading(t["categories"]);
        var table = section.AddTable();
        table.TopPadding = table.BottomPadding = Unit.FromMillimeter(0.8);
        table.AddColumn(Unit.FromMillimeter(62));
        for (var i = 0; i < BarSteps; i++)
        {
            table.AddColumn(Unit.FromMillimeter(4.4));
        }
        table.AddColumn(Unit.FromMillimeter(24)).Format.Alignment = ParagraphAlignment.Right;
        foreach (var category in report.Categories)
        {
            var row = table.AddRow();
            row.Borders.Bottom = new Border { Width = 3, Color = Colors.White };
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Cells[0].AddParagraph(category.Name);
            var filled = category.Score is { } score ? (int)Math.Round(score * BarSteps / 100, MidpointRounding.AwayFromZero) : 0;
            for (var i = 0; i < BarSteps; i++)
            {
                row.Cells[i + 1].Shading.Color = category.Score is null ? Stripe : i < filled ? Bar : Track;
            }
            row.Cells[BarSteps + 1].AddParagraph(t.Percent(category.Score));
        }
    }

    private void TopRisks()
    {
        Heading(t["top_risks"]);
        var risks = report.Risks.Where(ReportBuilder.IsOpen).Take(10).ToList();
        if (risks.Count == 0)
        {
            section.AddParagraph(t["none"]);
            return;
        }
        var table = NewTable((14, ""), (76, t["risk"]), (24, t["severity"]), (32, t["owner"]), (28, t["due"]));
        foreach (var r in risks)
        {
            Row(table, $"R-{r.Number}", r.Title, t.Of(r.Severity), r.Owner ?? "–", t.Date(r.DueOn));
        }
    }

    private void OpenActions()
    {
        Heading(t["open_actions"]);
        var actions = report.Risks.Where(ReportBuilder.IsOpen).SelectMany(r => r.Actions.Select(a => (Risk: r, Action: a))).Where(x => x.Action.Status is ActionStatus.Open or ActionStatus.InProgress)
            .OrderBy(x => x.Action.DueOn ?? DateOnly.MaxValue).Take(15).ToList();
        if (actions.Count == 0)
        {
            section.AddParagraph(t["none"]);
            return;
        }
        var table = NewTable((14, ""), (76, t["action"]), (32, t["assignee"]), (28, t["due"]), (24, t["status"]));
        foreach (var (risk, action) in actions)
        {
            Row(table, $"R-{risk.Number}", action.Title, action.Assignee ?? "–", t.Date(action.DueOn) + (action.Overdue ? $" ({t["overdue"]})" : ""), t.Of(action.Status));
        }
    }

    private void Gaps()
    {
        Heading(t["gaps"]);
        var gaps = report.Assessment!.Controls.Where(c => c.Result is ControlResult.NotMet or ControlResult.Partial).OrderByDescending(c => c.Weight * (c.Result == ControlResult.NotMet ? 2 : 1)).Take(10).ToList();
        if (gaps.Count == 0)
        {
            section.AddParagraph(t["none"]);
            return;
        }
        var table = NewTable((18, ""), (78, t["control"]), (46, t["category"]), (32, t["result"]));
        foreach (var c in gaps)
        {
            Row(table, c.Code, c.Title, c.Category, t.Of(c.Result));
        }
    }

    private void AcceptedRisks()
    {
        var accepted = report.Risks.Where(r => r.Status == RiskStatus.Accepted).ToList();
        if (accepted.Count == 0)
        {
            return;
        }
        Heading(t["accepted_risks"]);
        var table = NewTable((14, ""), (54, t["risk"]), (24, t["severity"]), (54, t["reason"]), (28, t["until"]));
        foreach (var r in accepted)
        {
            Row(table, $"R-{r.Number}", r.Title, t.Of(r.Severity), r.AcceptanceReason ?? "", t.Date(r.AcceptedUntil));
        }
    }

    private void Controls()
    {
        Heading(t["controls"]);
        foreach (var category in report.Assessment!.Controls.GroupBy(c => c.Category))
        {
            section.AddParagraph(category.Key, StyleNames.Heading3);
            var table = NewTable((18, ""), (62, t["control"]), (28, t["result"]), (66, t["notes"]));
            foreach (var c in category)
            {
                var row = Row(table, c.Code, c.Title, t.Of(c.Result), c.Notes.Length > 0 ? c.Notes : "–");
                void Extra(string label, IEnumerable<string> values)
                {
                    if (string.Join("; ", values) is { Length: > 0 } text)
                    {
                        var paragraph = row.Cells[3].AddParagraph(Break($"{label}: {text}"));
                        (paragraph.Format.Font.Size, paragraph.Format.Font.Color) = (8, Muted);
                    }
                }
                Extra(t["evidence"], c.Evidence);
                Extra(t["frameworks"], (c.Frameworks ?? []).Select(f => $"{f.Framework} {f.Reference}"));
            }
        }
    }

    private void RiskList(Func<ReportRisk, bool> which, string title)
    {
        Heading(t[title]);
        var risks = report.Risks.Where(which).ToList();
        if (risks.Count == 0)
        {
            section.AddParagraph(t["none"]);
        }
        foreach (var r in risks)
        {
            section.AddParagraph($"R-{r.Number}  {r.Title}", StyleNames.Heading3);
            Small($"{t["severity"]}: {t.Of(r.Severity)} ({t["likelihood"]} {r.Likelihood} × {t["impact"]} {r.Impact} = {r.Score})  ·  {t["status"]}: {t.Of(r.Status)}  ·  {t["owner"]}: {r.Owner ?? "–"}  ·  {t["due"]}: {t.Date(r.DueOn)}");
            if (r.Description.Length > 0)
            {
                Text(r.Description);
            }
        }
    }

    private void Plan()
    {
        Heading(t["remediation"]);
        var risks = report.Risks.Where(ReportBuilder.IsOpen).ToList();
        if (risks.Count == 0)
        {
            section.AddParagraph(t["none"]);
        }
        foreach (var r in risks)
        {
            section.AddParagraph($"R-{r.Number}  {r.Title}", StyleNames.Heading3);
            Small($"{t["severity"]}: {t.Of(r.Severity)}  ·  {t["status"]}: {t.Of(r.Status)}  ·  {t["owner"]}: {r.Owner ?? "–"}  ·  {t["due"]}: {t.Date(r.DueOn)}");
            if (r.Remediation.Length > 0)
            {
                Text($"{t["remediation_text"]}: {r.Remediation}");
            }
            if (r.Actions.Count > 0)
            {
                var table = NewTable((78, t["action"]), (36, t["assignee"]), (32, t["due"]), (28, t["status"]));
                foreach (var a in r.Actions)
                {
                    var row = Row(table, a.Title, a.Assignee ?? "–", t.Date(a.DueOn) + (a.Overdue ? $" ({t["overdue"]})" : ""), t.Of(a.Status));
                    if (a.Instructions.Length > 0)
                    {
                        var paragraph = row.Cells[0].AddParagraph(Break(a.Instructions));
                        (paragraph.Format.Font.Size, paragraph.Format.Font.Color) = (8, Muted);
                    }
                }
            }
        }
    }

    private void Comparison()
    {
        var c = report.Comparison!;
        Heading(t["score"]);
        var table = NewTable((80, t["assessment"]), (46, t["completed"]), (48, t["score"]));
        Row(table, c.EarlierTitle, t.Date(c.EarlierCompletedAt is { } e ? DateOnly.FromDateTime(e) : null), t.Percent(c.EarlierScore));
        Row(table, report.Assessment!.Title, t.Date(report.Assessment.CompletedAt is { } l ? DateOnly.FromDateTime(l) : null), t.Percent(c.LaterScore));
        section.AddParagraph($"{t["improved"]}: {c.Improved}  ·  {t["worsened"]}: {c.Worsened}  ·  {t["unchanged"]}: {c.Unchanged}").Format.SpaceBefore = Unit.FromMillimeter(3);
        foreach (var change in new[] { "worsened", "improved", "new_control", "removed_control", "unchanged" })
        {
            var controls = c.Controls.Where(x => x.Change == change).ToList();
            if (controls.Count == 0)
            {
                continue;
            }
            Heading(t[change]);
            var list = NewTable((18, ""), (88, t["control"]), (34, t["earlier"]), (34, t["later"]));
            foreach (var x in controls)
            {
                Row(list, x.Code, x.Title, x.Earlier is { } earlier ? t.Of(earlier) : "–", x.Later is { } later ? t.Of(later) : "–");
            }
        }
    }

    private void Heading(string text) => section.AddParagraph(text, StyleNames.Heading2);

    private void Small(string text)
    {
        var paragraph = section.AddParagraph(Break(text));
        (paragraph.Format.Font.Size, paragraph.Format.Font.Color) = (8.5, Muted);
    }

    private void Text(string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            section.AddParagraph(Break(line)).Format.SpaceAfter = Unit.FromMillimeter(1);
        }
    }

    private string Number(int value) => value.ToString(t.Culture);

    private Table NewTable(params (double Millimeters, string Title)[] columns)
    {
        System.Diagnostics.Debug.Assert(columns.Sum(c => c.Millimeters) <= Width, "The table is wider than the page.");
        var table = section.AddTable();
        (table.Borders.Bottom.Color, table.Borders.Bottom.Width) = (Rule, 0.5);
        table.TopPadding = table.BottomPadding = Unit.FromMillimeter(1);
        foreach (var (width, _) in columns)
        {
            table.AddColumn(Unit.FromMillimeter(width));
        }
        var header = table.AddRow();
        (header.HeadingFormat, header.Shading.Color, header.Format.Font.Bold) = (true, Stripe, true);
        for (var i = 0; i < columns.Length; i++)
        {
            header.Cells[i].AddParagraph(columns[i].Title);
        }
        return table;
    }

    private static Row Row(Table table, params string[] cells)
    {
        var row = table.AddRow();
        for (var i = 0; i < cells.Length; i++)
        {
            row.Cells[i].AddParagraph(Break(cells[i]));
        }
        return row;
    }

    /// <summary>Lets long words without spaces, such as paths and hashes, wrap inside a cell.</summary>
    private static string Break(string text)
    {
        var result = new System.Text.StringBuilder(text.Length + 8);
        var run = 0;
        foreach (var c in text)
        {
            result.Append(c);
            run = char.IsWhiteSpace(c) ? 0 : run + 1;
            if (run >= 24)
            {
                // A soft hyphen: MigraDoc breaks the word there and shows nothing otherwise.
                result.Append('\u00AD');
                run = 0;
            }
        }
        return result.ToString();
    }
}
