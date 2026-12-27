using System.Text;
using System.Text.Json;
using PdfSharp.Pdf.IO;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Reports;

namespace SecurityAudit.Tests;

public sealed class ReportTests
{
    private static async Task<(TestApp App, Team Team, Guid Earlier, Guid Later)> PreparedAsync()
    {
        var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var earlier = await team.Auditor.AssessmentAsync(result: ControlResult.NotMet);
        await team.Auditor.PostAsync($"~/assessments/{earlier.Id}/status", new { status = "completed" });
        var later = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        await team.Auditor.PutAsync($"~/assessments/{later.Id}/items/{later.Items[0].Id}", new { result = "notMet", notes = "Ask aino@example.com, server 10.1.2.3, password=hunter22", rowVersion = later.Items[0].RowVersion });
        await team.Auditor.PostAsync($"~/assessments/{later.Id}/status", new { status = "completed" });
        var risk = await team.Auditor.RiskAsync("=HYPERLINK(\"http://evil\") at 10.1.2.3", 4, 5, team.People[Role.Auditor].Id);
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/actions", new { title = "Fix it", assigneeId = team.People[Role.Contributor].Id, dueOn = "2026-11-15", rowVersion = 0 });
        var accepted = await team.Auditor.RiskAsync("Accepted one", 1, 2);
        await team.Auditor.PostAsync($"~/risks/{accepted.Id}/decision", new { decision = "accept", note = "Small enough", rowVersion = accepted.RowVersion });
        return (app, team, earlier.Id, later.Id);
    }

    [Fact]
    public async Task Every_report_comes_in_every_format_and_language()
    {
        var (app, team, earlier, later) = await PreparedAsync();
        await using var _ = app;
        foreach (var kind in ReportBuilder.Kinds)
        {
            foreach (var language in new[] { "en", "fi" })
            {
                foreach (var format in new[] { "pdf", "csv", "json" })
                {
                    var response = await team.Viewer.SendAsync(HttpMethod.Get, $"~/reports/{kind}?format={format}&language={language}&assessmentId={later}&compareToId={earlier}");
                    var content = await response.Content.ReadAsByteArrayAsync();
                    Assert.True(response.IsSuccessStatusCode, Encoding.UTF8.GetString(content));
                    Assert.Equal($"{new ReportTexts(language).FileName(kind)}-2026-12-01.{format}", response.Content.Headers.ContentDisposition!.FileName);
                    if (format == "pdf")
                    {
                        using var pdf = PdfReader.Open(new MemoryStream(content), PdfDocumentOpenMode.Import);
                        Assert.True(pdf.PageCount >= 1);
                        Assert.StartsWith(new ReportTexts(language)[kind], pdf.Info.Title, StringComparison.Ordinal);
                    }
                }
            }
        }
        await team.Viewer.FailsAsync(404, "not_found", HttpMethod.Get, "~/reports/secret");
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, $"~/reports/executive?format=xml&assessmentId={later}");
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, "~/reports/executive");
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, $"~/reports/comparison?assessmentId={later}");
    }

    [Fact]
    public async Task The_json_report_has_the_figures_and_says_what_it_is_not()
    {
        var (app, team, earlier, later) = await PreparedAsync();
        await using var _ = app;
        var report = await team.Viewer.GetAsync<ReportData>($"~/reports/executive?format=json&language=en&assessmentId={later}&compareToId={earlier}");
        Assert.Equal(("security-audit-report", 1, "Company"), (report.Format, report.Version, report.Organization));
        Assert.Contains("not a certification", report.Notice, StringComparison.Ordinal);
        Assert.Equal((1, 1, 1, 1, 1), (report.Figures.OpenRisks, report.Figures.CriticalRisks, report.Figures.AcceptedRisks, report.Figures.OpenActions, report.Figures.OverdueActions));
        Assert.Equal((12, 0, 1), (report.Comparison!.Improved, report.Comparison.Worsened, report.Comparison.Unchanged));
        Assert.Equal(13, report.Categories.Count);
        Assert.Contains(report.Assessment!.Controls, c => c.Frameworks!.Any(f => f.Framework == "NIST CSF 2.0"));

        var part = await team.Viewer.GetAsync<ReportData>($"~/reports/technical?format=json&assessmentId={later}&categories=mfa,encryption&frameworks=false");
        Assert.Equal(["mfa", "encryption"], part.Assessment!.Controls.Select(c => c.CategoryKey));
        Assert.All(part.Assessment.Controls, c => Assert.Null(c.Frameworks));
        Assert.Contains("ei ole sertifiointi", (await team.Viewer.GetAsync<ReportData>("~/reports/remediation?format=json&language=fi")).Notice, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reports_are_redacted_unless_asked_otherwise()
    {
        var (app, team, _, later) = await PreparedAsync();
        await using var __ = app;
        var path = $"~/reports/technical?format=json&assessmentId={later}";
        var redacted = (await team.Viewer.GetAsync<JsonElement>(path)).GetRawText();
        foreach (var secret in new[] { "aino@example.com", "10.1.2.3", "hunter22" })
        {
            Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
            Assert.Contains(secret, (await team.Viewer.GetAsync<JsonElement>(path + "&redact=false")).GetRawText(), StringComparison.Ordinal);
        }
        var log = (await team.Admin.GetAsync<Paged<OrgEndpoints.AuditRow>>("~/audit?search=report.exported")).Items;
        Assert.Contains(log, l => l.Detail == "{reportKind.technical}, JSON");
        Assert.Contains(log, l => l.Detail == "{reportKind.technical}, JSON ({report.notRedacted})");
        var finnish = await team.Viewer.SendAsync(HttpMethod.Get, path.Replace("json", "csv", StringComparison.Ordinal) + "&language=fi");
        Assert.StartsWith("tekninen-katselmusraportti-", finnish.Content.Headers.ContentDisposition!.FileName!.Trim('"'), StringComparison.Ordinal);
        var text = await finnish.Content.ReadAsStringAsync();
        Assert.Contains("[peitetty", text, StringComparison.Ordinal);
        Assert.DoesNotContain("[redacted", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_csv_opens_safely_in_both_kinds_of_spreadsheets()
    {
        var (app, team, _, later) = await PreparedAsync();
        await using var __ = app;
        async Task<string[]> LinesAsync(string query)
        {
            var bytes = await (await team.Viewer.SendAsync(HttpMethod.Get, $"~/reports/{query}")).Content.ReadAsByteArrayAsync();
            Assert.Equal(Encoding.UTF8.GetPreamble(), bytes[..3]);
            return Encoding.UTF8.GetString(bytes[3..]).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        }
        var plan = await LinesAsync("remediation?format=csv&language=en");
        Assert.Equal(2, plan.Length);
        Assert.StartsWith("R-1,\"'=HYPERLINK(", plan[1], StringComparison.Ordinal);
        Assert.Contains(",2026-11-15,Open", plan[1], StringComparison.Ordinal);
        Assert.Contains(await LinesAsync($"executive?format=csv&language=fi&assessmentId={later}"), l => l.StartsWith("Kokonaistulos;%;9", StringComparison.Ordinal) && l.Contains(',', StringComparison.Ordinal));
        Assert.Equal(14, (await LinesAsync($"technical?format=csv&assessmentId={later}")).Length);
    }

    [Fact]
    public void Long_words_and_long_reports_fit_the_pdf()
    {
        var word = new string('x', 500);
        var controls = Enumerable.Range(0, 300).Select(i => new ReportControl("k", $"Category {i / 30}", $"C-{i}", word, 1, ControlResult.NotMet, word, true, [word], [new FrameworkRef { Framework = "F", Reference = "1" }])).ToList();
        var report = new ReportData(ReportData.FormatName, 1, "technical", "fi", "Yritys Åäö €", DateTime.UtcNow, "Aino", true, "Notice", new ReportAssessment(Guid.NewGuid(), "T", word, "One\nTwo", "T", 1, AssessmentStatus.InReview, null, null, 0, controls),
            new ReportFigures(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0), [new ReportCategory("k", "K", null, 0, 0, 0, 0, 0)], [], null);
        using var pdf = PdfReader.Open(new MemoryStream(PdfReport.Render(report)), PdfDocumentOpenMode.Import);
        Assert.True(pdf.PageCount > 10);
    }
}
