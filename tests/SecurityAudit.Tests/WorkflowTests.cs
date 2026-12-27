using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

public sealed class WorkflowTests
{
    [Fact]
    public async Task An_assessment_goes_from_template_to_completion_and_keeps_its_history()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var a = await team.Auditor.AssessmentAsync();
        Assert.Equal((13, AssessmentStatus.InProgress), (a.Items.Count, a.Status));
        await team.Auditor.FailsAsync(409, "not_assessed", HttpMethod.Post, $"~/assessments/{a.Id}/status", new { status = "completed" });

        foreach (var (item, i) in a.Items.Select((x, i) => (x, i)))
        {
            await team.Contributor.PutAsync($"~/assessments/{a.Id}/items/{item.Id}", new { result = i == 0 ? "notMet" : "met", notes = "", rowVersion = item.RowVersion });
        }
        var first = a.Items[0];
        // The page was loaded before the change above, so this answer would overwrite it.
        await team.Auditor.FailsAsync(409, "changed", HttpMethod.Put, $"~/assessments/{a.Id}/items/{first.Id}", new { result = "met", notes = "", rowVersion = first.RowVersion });
        first = (await team.Auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{a.Id}")).Items[0];
        await team.Auditor.PutAsync($"~/assessments/{a.Id}/items/{first.Id}", new { result = "partial", notes = "Better now", rowVersion = first.RowVersion });
        var history = await team.Viewer.GetAsync<List<AssessmentEndpoints.ItemChangeView>>($"~/assessments/{a.Id}/items/{first.Id}/history");
        Assert.Equal([(ControlResult.NotMet, ControlResult.Partial), (ControlResult.NotAssessed, ControlResult.NotMet)], history.Select(h => (h.From, h.To)));

        await team.Contributor.PostAsync($"~/assessments/{a.Id}/status", new { status = "inReview" });
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/assessments/{a.Id}/status", new { status = "completed" });
        await team.Auditor.PostAsync($"~/assessments/{a.Id}/status", new { status = "completed" });
        var done = await team.Viewer.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{a.Id}");
        // 13 controls, 36 points in all; the first of them has the weight 3 and is met by half.
        var weight = a.Items.Sum(i => i.Weight);
        Assert.Equal(Math.Round((weight - 1.5m) * 100 / weight, 1), done.Score);

        await team.Auditor.FailsAsync(409, "completed", HttpMethod.Put, $"~/assessments/{a.Id}/items/{first.Id}", new { result = "met", notes = "", rowVersion = 0 });
        await team.Auditor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/assessments/{a.Id}/status", new { status = "inProgress" });
        await team.Admin.PostAsync($"~/assessments/{a.Id}/status", new { status = "inProgress" });
    }

    [Fact]
    public async Task Lists_are_filtered_with_the_names_that_the_data_has()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var assessment = await team.Auditor.AssessmentAsync();
        Assert.Equal(assessment.Id, Assert.Single((await team.Viewer.GetAsync<Paged<AssessmentEndpoints.AssessmentRow>>("~/assessments?status=inProgress")).Items).Id);
        Assert.Empty((await team.Viewer.GetAsync<Paged<AssessmentEndpoints.AssessmentRow>>("~/assessments?status=completed")).Items);
        var risk = await team.Auditor.RiskAsync();
        var name = JsonNamingPolicy.CamelCase.ConvertName(risk.Severity.ToString());
        Assert.Single((await team.Viewer.GetAsync<Paged<RiskEndpoints.RiskRow>>($"~/risks?severity={name}&status=open")).Items);
        Assert.Empty((await team.Viewer.GetAsync<Paged<RiskEndpoints.RiskRow>>("~/risks?status=inTreatment")).Items);
        Assert.Empty((await team.Viewer.GetAsync<Paged<RiskEndpoints.ActionView>>("~/actions?status=inProgress")).Items);
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, "~/assessments?status=nothing");
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, "~/risks?page=one");
    }

    [Fact]
    public async Task Changing_a_template_does_not_change_assessments_made_from_it()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var a = await team.Auditor.AssessmentAsync();
        var row = (await team.Auditor.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates")).Single(t => t.Name == "Quick check");
        var template = await team.Auditor.GetAsync<TemplateEndpoints.TemplateView>($"~/templates/{row.Id}");
        object Body(IEnumerable<object> controls, uint version) => new { name = "Quick check 2", description = "", archived = false, rowVersion = version, controls };
        var controls = template.Controls.Take(2).Select(c => (object)new { c.CategoryId, c.Code, title = "New title", c.Weight, c.EvidenceRequired });
        await team.Auditor.PutAsync($"~/templates/{row.Id}", Body(controls, template.RowVersion));
        await team.Auditor.FailsAsync(409, "changed", HttpMethod.Put, $"~/templates/{row.Id}", Body(controls, template.RowVersion));
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, "~/templates", Body([controls.First(), controls.First()], 0));

        var changed = await team.Auditor.GetAsync<TemplateEndpoints.TemplateView>($"~/templates/{row.Id}");
        Assert.Equal((2, 2, "New title"), (changed.Version, changed.Controls.Count, changed.Controls[0].Title));
        var same = await team.Auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{a.Id}");
        Assert.Equal((13, 1, "Quick check"), (same.Items.Count, same.TemplateVersion, same.TemplateName));
        await team.Auditor.DeleteAsync($"~/templates/{row.Id}");
        Assert.Equal(13, (await team.Auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{a.Id}")).Items.Count);
    }

    [Fact]
    public async Task A_template_file_moves_to_another_organisation_with_its_own_categories()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        var category = (await ours.Auditor.PostAsync<Created>("~/categories", new { name = "Physical security" })).Id;
        var id = (await ours.Auditor.PostAsync<Created>("~/templates", new { name = "Premises", archived = false, rowVersion = 0, controls = new[] { new { categoryId = category, code = "P-1", title = "Doors are locked", weight = 2, evidenceRequired = false } } })).Id;
        await ours.Auditor.FailsAsync(409, "in_use", HttpMethod.Delete, $"~/categories/{category}");
        var file = await ours.Viewer.GetAsync<JsonElement>($"~/templates/{id}/file");
        var copy = (await theirs.Auditor.PostAsync<Created>("~/templates/file", file)).Id;
        Assert.Equal("Doors are locked", Assert.Single((await theirs.Auditor.GetAsync<TemplateEndpoints.TemplateView>($"~/templates/{copy}")).Controls).Title);
        Assert.Contains(await theirs.Auditor.GetAsync<List<OrgEndpoints.CategoryView>>("~/categories"), c => c.Name == "Physical security");
        await theirs.Auditor.FailsAsync(422, "template_version", HttpMethod.Post, "~/templates/file", new { format = "security-audit-template", version = 2, name = "x", controls = Array.Empty<object>() });
    }

    [Fact]
    public async Task Every_example_template_can_be_imported()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var files = Directory.GetFiles(Path.Combine(Samples.Folder, "templates"), "*.json");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            await team.Auditor.PostAsync<Created>("~/templates/file", new StringContent(await File.ReadAllTextAsync(file), Encoding.UTF8, "application/json"));
        }
    }

    [Fact]
    public async Task Evidence_has_versions_an_owner_dates_and_a_redacted_copy()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~", new { name = "Company", settings = new OrgSettings { RedactionTerms = ["Kettu"] } });
        var id = await team.Contributor.EvidenceAsync("password=hunter22 Kettu aino@example.com", "log.txt", ("title", "Log"), ("collectedOn", "2026-11-01"), ("expiresOn", "2026-12-15"));
        await team.Contributor.FailsAsync(400, "invalid", HttpMethod.Post, "~/evidence", Browser.File("a.txt", "x", ("collectedOn", "2026-11-01"), ("expiresOn", "2026-10-01")));
        await team.Contributor.PostAsync($"~/evidence/{id}/versions", Browser.File("log2.txt", "second", ("note", "Newer"), ("expiresOn", "2027-12-01")));
        var view = await team.Viewer.GetAsync<EvidenceEndpoints.EvidenceView>($"~/evidence/{id}");
        Assert.Equal((2, "valid", team.People[Role.Contributor].Id), (view.Versions.Count, view.State, view.Owner!.Id));
        Assert.Equal([2, 1], view.Versions.Select(v => v.Number));

        async Task<HttpResponseMessage> DownloadAsync(string query) => await team.Viewer.SendAsync(HttpMethod.Get, $"~/evidence/{id}/versions/{view.Versions[1].Id}/file{query}");
        Assert.Equal("password=hunter22 Kettu aino@example.com", await (await DownloadAsync("")).Content.ReadAsStringAsync());
        var redacted = await DownloadAsync("?redacted=true");
        Assert.Equal("password=[redacted] [redacted] [redacted email]", await redacted.Content.ReadAsStringAsync());
        Assert.Equal(("attachment", "application/octet-stream"), (redacted.Content.Headers.ContentDisposition!.DispositionType, redacted.Content.Headers.ContentType!.MediaType));
        Assert.Contains("sandbox", redacted.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Delete, $"~/evidence/{id}");
        await team.Auditor.DeleteAsync($"~/evidence/{id}");
        Assert.Empty(Directory.GetFiles(Path.Combine(app.DataPath, "files"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Uploads_have_a_size_limit()
    {
        await using var app = await TestApp.StartAsync(("MAX_UPLOAD_MB", "1"));
        var team = await app.TeamAsync();
        await team.Contributor.FailsAsync(413, "too_large", HttpMethod.Post, "~/evidence", Browser.File("a.txt", new byte[(1024 * 1024) + 1]));
        await team.Contributor.FailsAsync(400, "invalid", HttpMethod.Post, "~/evidence", Browser.File("a.txt", ""));
    }

    [Fact]
    public async Task Evidence_can_be_searched_filtered_and_sorted()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await team.Contributor.EvidenceAsync("x", "a.txt", ("title", "100% sure"), ("expiresOn", "2027-12-01"));
        await team.Contributor.EvidenceAsync("x", "b.txt", ("title", "Alpha"), ("collectedOn", "2026-01-01"), ("expiresOn", "2026-11-30"));
        await team.Contributor.EvidenceAsync("x", "c.txt", ("title", "Beta"), ("expiresOn", "2026-12-31"));
        async Task<string> TitlesAsync(string query) => string.Join(",", (await team.Viewer.GetAsync<Paged<EvidenceEndpoints.EvidenceRow>>($"~/evidence?{query}")).Items.Select(e => e.Title));
        Assert.Equal("100% sure", await TitlesAsync("search=%25"));
        Assert.Equal("Alpha", await TitlesAsync("search=B.TXT"));
        Assert.Equal("Alpha", await TitlesAsync("state=expired"));
        Assert.Equal("Beta", await TitlesAsync("state=expiring"));
        Assert.Equal("Beta,Alpha,100% sure", await TitlesAsync("sort=title&descending=true"));
        Assert.Equal("Alpha", await TitlesAsync("sort=title&page=2&pageSize=1"));
        await team.Viewer.FailsAsync(400, "invalid", HttpMethod.Get, "~/evidence?sort=password");
    }

    [Fact]
    public async Task A_risk_is_treated_verified_and_closed()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var contributor = team.People[Role.Contributor].Id;
        var risk = await team.Auditor.RiskAsync("Old server", 4, 5, contributor);
        Assert.Equal((1, 20, Severity.Critical, RiskStatus.Open), (risk.Number, risk.Score, risk.Severity, risk.Status));
        var action = (await team.Auditor.PostAsync<Created>($"~/risks/{risk.Id}/actions", new { title = "Replace it", assigneeId = contributor, dueOn = "2026-11-20", rowVersion = 0 })).Id;
        async Task<RiskEndpoints.RiskView> ViewAsync() => await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}");
        async Task<object> DecisionAsync(string decision, string? note = null) => new { decision, note, rowVersion = (await ViewAsync()).RowVersion };
        Assert.Equal((RiskStatus.InTreatment, true), ((await ViewAsync()).Status, (await ViewAsync()).Actions[0].Overdue));

        await team.Contributor.FailsAsync(409, "actions_open", HttpMethod.Post, $"~/risks/{risk.Id}/decision", await DecisionAsync("submit"));
        await team.Contributor.FailsAsync(400, "invalid", HttpMethod.Post, $"~/actions/{action}/status", new { status = "verified", rowVersion = 0 });
        await team.Contributor.PostAsync($"~/actions/{action}/status", new { status = "done", rowVersion = (await ViewAsync()).Actions[0].RowVersion });
        await team.Contributor.PostAsync($"~/risks/{risk.Id}/decision", await DecisionAsync("submit"));
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/risks/{risk.Id}/decision", await DecisionAsync("verify", "Looks good"));
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, $"~/risks/{risk.Id}/decision", await DecisionAsync("verify"));
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/decision", await DecisionAsync("reject", "The old one still runs"));
        Assert.Equal((RiskStatus.InTreatment, "The old one still runs"), ((await ViewAsync()).Status, (await ViewAsync()).Comments[0].Body));
        await team.Contributor.PostAsync($"~/risks/{risk.Id}/decision", await DecisionAsync("submit"));
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/decision", await DecisionAsync("verify", "Seen in the server room"));
        var closed = await ViewAsync();
        Assert.Equal((RiskStatus.Closed, ActionStatus.Verified, "Seen in the server room"), (closed.Status, closed.Actions[0].Status, closed.ClosingNote));
        Assert.Contains(closed.History, h => h.Action == "risk.closed");
        await team.Auditor.FailsAsync(409, "status", HttpMethod.Post, $"~/risks/{risk.Id}/decision", await DecisionAsync("accept", "Too late now"));
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/decision", await DecisionAsync("reopen", "It came back"));
        Assert.Equal(RiskStatus.InTreatment, (await ViewAsync()).Status);
    }

    [Fact]
    public async Task Verification_can_require_another_person()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~", new { name = "Company", settings = new OrgSettings { SeparateVerifier = true } });
        var risk = await team.Auditor.RiskAsync(owner: team.People[Role.Auditor].Id);
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/decision", new { decision = "submit", rowVersion = risk.RowVersion });
        var version = (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}")).RowVersion;
        await team.Auditor.FailsAsync(409, "separate_verifier", HttpMethod.Post, $"~/risks/{risk.Id}/decision", new { decision = "verify", note = "I did it", rowVersion = version });
        await team.Admin.PostAsync($"~/risks/{risk.Id}/decision", new { decision = "verify", note = "Checked", rowVersion = version });
    }

    [Fact]
    public async Task Accepting_a_risk_needs_a_reason_and_ends_on_its_day()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var risk = await team.Auditor.RiskAsync();
        object Accept(string? note, string? until) => new { decision = "accept", note, until, rowVersion = risk.RowVersion };
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/risks/{risk.Id}/decision", Accept("Fine by me", null));
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, $"~/risks/{risk.Id}/decision", Accept(null, null));
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, $"~/risks/{risk.Id}/decision", Accept("A good reason", "2026-12-01"));
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/decision", Accept("A good reason", "2026-12-31"));
        app.Time.Now = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        await app.HousekeepAsync();
        async Task<RiskStatus> StatusAsync() => await app.InDbAsync(team.Organization, db => db.Risks.Select(r => r.Status).SingleAsync());
        Assert.Equal(RiskStatus.Accepted, await StatusAsync());
        app.Time.Now = app.Time.Now.AddDays(1);
        await app.HousekeepAsync();
        Assert.Equal(RiskStatus.Open, await StatusAsync());
    }

    [Fact]
    public async Task A_contributor_changes_only_own_risks_and_actions()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var risk = await team.Auditor.RiskAsync();
        object Change(uint version) => new { title = "Changed", likelihood = 1, impact = 1, rowVersion = version };
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Put, $"~/risks/{risk.Id}", Change(risk.RowVersion));
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/risks/{risk.Id}/actions", new { title = "x", rowVersion = 0 });
        var action = (await team.Auditor.PostAsync<Created>($"~/risks/{risk.Id}/actions", new { title = "x", rowVersion = 0 })).Id;
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, $"~/actions/{action}/status", new { status = "done", rowVersion = 0 });
        var own = await team.Contributor.RiskAsync("Own");
        await team.Contributor.PutAsync($"~/risks/{own.Id}", Change(own.RowVersion));
        await team.Contributor.PostAsync($"~/risks/{risk.Id}/comments", new { body = "Hello" });
        var comment = (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}")).Comments[0].Id;
        await team.Auditor.FailsAsync(403, "forbidden", HttpMethod.Delete, $"~/risks/{risk.Id}/comments/{comment}");
        await team.Admin.DeleteAsync($"~/risks/{risk.Id}/comments/{comment}");
    }

    [Fact]
    public async Task Risk_numbers_are_unique_when_many_are_added_at_once()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(i => team.Auditor.PostAsync<Created>("~/risks", new { title = $"Risk {i}", likelihood = 1, impact = 1 })));
        Assert.Equal([new RiskEndpoints.MatrixCell(1, 1, 8)], await team.Viewer.GetAsync<List<RiskEndpoints.MatrixCell>>("~/risks/matrix"));
        Assert.Equal(Enumerable.Range(1, 8), await app.InDbAsync(team.Organization, db => db.Risks.Select(r => r.Number).OrderBy(n => n).ToListAsync()));
    }

    [Fact]
    public async Task New_limits_classify_the_existing_risks_again()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var risk = await team.Auditor.RiskAsync(likelihood: 3, impact: 4);
        Assert.Equal(Severity.High, risk.Severity);
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Put, "~", new { name = "Company", settings = new OrgSettings { MediumFrom = 10, HighFrom = 9 } });
        await team.Admin.PutAsync("~", new { name = "Company", settings = new OrgSettings { MediumFrom = 3, HighFrom = 6, CriticalFrom = 12 } });
        Assert.Equal(Severity.Critical, (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}")).Severity);
    }

    [Fact]
    public async Task A_schedule_makes_one_assessment_for_each_round()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var template = (await team.Auditor.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates"))[0].Id;
        await team.Auditor.PostAsync<Created>("~/schedules", new { title = "Yearly", templateId = template, leadId = team.People[Role.Auditor].Id, intervalMonths = 12, nextDueOn = "2027-01-31", leadDays = 14, enabled = true });
        Task<int> CountAsync() => app.InDbAsync(team.Organization, db => db.Assessments.CountAsync());
        await app.HousekeepAsync();
        Assert.Equal(0, await CountAsync());
        app.Time.Now = new DateTimeOffset(2027, 1, 17, 8, 0, 0, TimeSpan.Zero);
        await Task.WhenAll(app.HousekeepAsync(), app.HousekeepAsync());
        var made = await app.InDbAsync(team.Organization, db => db.Assessments.SingleAsync());
        Assert.Equal(("Yearly 2027-01", new DateOnly(2027, 1, 31)), (made.Title, made.DueOn));
        // The server was off for years: one assessment, not one for each year.
        app.Time.Now = new DateTimeOffset(2030, 6, 1, 8, 0, 0, TimeSpan.Zero);
        await app.HousekeepAsync();
        Assert.Equal(2, await CountAsync());
        Assert.Equal(new DateOnly(2031, 1, 31), await app.InDbAsync(team.Organization, db => db.Schedules.Select(s => s.NextDueOn).SingleAsync()));
    }

    [Fact]
    public async Task Retention_deletes_old_data_only_when_it_is_set()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var a = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        await team.Auditor.PostAsync($"~/assessments/{a.Id}/status", new { status = "completed" });
        await team.Auditor.EvidenceAsync("x", "a.txt", ("expiresOn", "2027-01-01"));
        await team.Auditor.EvidenceAsync("x", "b.txt");
        app.Time.Now = app.Time.Now.AddMonths(14);
        async Task<(int, int, int)> CountAsync() => await app.InDbAsync(team.Organization, async db =>
            (await db.Assessments.CountAsync(), await db.Evidence.CountAsync(), await db.AuditEvents.CountAsync(x => x.Action == "assessment.completed")));
        await app.HousekeepAsync();
        Assert.Equal((1, 2, 1), await CountAsync());

        var admin = await app.SignInAsync(Role.OrgAdmin.ToString(), team.Organization);
        await admin.FailsAsync(400, "invalid", HttpMethod.Put, "~", new { name = "Company", settings = new OrgSettings { AuditRetentionDays = 5 } });
        await admin.PutAsync("~", new { name = "Company", settings = new OrgSettings { AssessmentRetentionMonths = 12, EvidenceRetentionDays = 30, AuditRetentionDays = 365 } });
        await app.HousekeepAsync();
        Assert.Equal((0, 1, 0), await CountAsync());
        Assert.Single(Directory.GetFiles(Path.Combine(app.DataPath, "files"), "*", SearchOption.AllDirectories));
        Assert.Equal(2, await app.InDbAsync(team.Organization, db => db.AuditEvents.CountAsync(x => x.Action.EndsWith("retention_deleted"))));
    }

    [Fact]
    public async Task The_dashboard_counts_what_there_is()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var empty = await team.Viewer.GetAsync<DashboardEndpoints.Dashboard>("~/dashboard");
        Assert.Null(empty.Latest);
        Assert.True(empty.Onboarding is { Assessment: false, Risk: false, Members: true });

        var a = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        var required = a.Items.Count(i => i.EvidenceRequired);
        await team.Auditor.EvidenceAsync("x", "a.txt", ("itemId", a.Items.First(i => i.EvidenceRequired).Id.ToString()));
        await team.Auditor.EvidenceAsync("x", "b.txt", ("collectedOn", "2026-01-01"), ("expiresOn", "2026-11-30"), ("itemId", a.Items.Where(i => i.EvidenceRequired).Skip(1).First().Id.ToString()));
        await team.Auditor.PostAsync($"~/assessments/{a.Id}/status", new { status = "completed" });
        var late = await team.Auditor.AssessmentAsync();
        var risk = await team.Auditor.RiskAsync(likelihood: 5, impact: 5);
        await team.Auditor.PostAsync($"~/risks/{risk.Id}/actions", new { title = "x", dueOn = "2026-11-30", rowVersion = 0 });
        app.Time.Now = app.Time.Now.AddDays(25);

        var d = await (await app.SignInAsync("Viewer", team.Organization)).GetAsync<DashboardEndpoints.Dashboard>("~/dashboard");
        Assert.Equal((a.Id, 100m), (d.Latest!.Id, d.Latest.Score));
        Assert.Equal((required, 1, 1), (d.Evidence.Required, d.Evidence.Covered, d.Evidence.Expired));
        Assert.Equal((1, 1, 1, 1), (d.OpenActions, d.OverdueActions, d.OverdueAssessments, d.ExpiredEvidence));
        Assert.Equal(1, d.Risks.Single(r => r.Severity == Severity.Critical).Count);
        Assert.Equal((13, 12, 1), (d.Categories.Count, d.RiskMonths.Count, d.RiskMonths[^1].Open));
        Assert.Contains(d.Due, x => x.Id == late.Id);
        var platform = Assert.Single(await (await app.SignInAsync("Root")).GetAsync<List<PlatformEndpoints.OrganizationRow>>("platform/organizations"));
        Assert.Equal((2, 1, 1, 1, 100m), (platform.Assessments, platform.OverdueAssessments, platform.OpenRisks, platform.CriticalRisks, platform.LatestScore));
    }
}
