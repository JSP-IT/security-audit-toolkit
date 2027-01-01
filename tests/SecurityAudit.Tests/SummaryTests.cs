using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

public sealed class SummaryTests
{
    private const string Workbench = "https://workbench.example.com";

    private static async Task<HttpResponseMessage> AskAsync(Browser browser, string? origin, string path = "summary", HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Get, "/api/v1/" + path);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }
        return await browser.Client.SendAsync(request);
    }

    private static string Header(HttpResponseMessage response, string name) => response.Headers.TryGetValues(name, out var values) ? string.Join(", ", values) : "";

    private static Task<JsonElement> ReadAsync(Browser browser) => browser.GetAsync<JsonElement>("summary");

    private static string Values(JsonElement summary) => string.Join(", ", summary.GetProperty("items").EnumerateArray().Select(i =>
        $"{i.GetProperty("key").GetString()} {i.GetProperty("value").GetInt32()}{(i.GetProperty("attention").GetBoolean() ? "!" : "")}"));

    /// <summary>A critical and another open risk, an overdue action, a closed and an accepted risk, findings, a token and a failed webhook.</summary>
    private static async Task<Guid> FillAsync(TestApp app, Team team)
    {
        await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", new { name = "Secret name of a webhook", url = "https://hooks.example.com/1", enabled = true, riskCritical = true });
        var critical = (await team.Auditor.RiskAsync("Title of a critical risk", 5, 5)).Id;
        var other = (await team.Auditor.RiskAsync("Title of another risk")).Id;
        var accepted = await team.Auditor.RiskAsync("Title of an accepted risk", 5, 5);
        await team.Auditor.PostAsync($"~/risks/{accepted.Id}/actions", new { title = "Title of an action", dueOn = "2026-11-30", rowVersion = 0 });
        accepted = await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{accepted.Id}");
        await team.Auditor.PostAsync($"~/risks/{accepted.Id}/decision", new { decision = "accept", note = "Looked at together", rowVersion = accepted.RowVersion });
        await team.Auditor.PostAsync($"~/risks/{other}/actions", new { title = "Title of an action", dueOn = "2026-11-30", rowVersion = 0 });
        await team.Auditor.PostAsync($"~/risks/{critical}/actions", new { title = "Title of an action", dueOn = "2026-12-01", rowVersion = 0 });
        await team.Contributor.PostAsync<Created>("~/imports", Browser.File("f.json", Samples.Import("findings.json")));
        await team.Admin.PostAsync<OrgEndpoints.NewToken>("~/import-tokens", new { name = "AI Workflow Toolkit", days = 30 });
        await app.InDbAsync(team.Organization, db => db.WebhookDeliveries.ExecuteUpdateAsync(d => d.SetProperty(x => x.Status, DeliveryStatus.Failed).SetProperty(x => x.LastAttemptAt, app.Time.Now.UtcDateTime)));
        return critical;
    }

    [Fact]
    public async Task It_has_the_numbers_of_the_lists_that_its_addresses_open()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await FillAsync(app, team);
        var summary = await ReadAsync(team.Admin);
        Assert.Equal(1, summary.GetProperty("version").GetInt32());
        Assert.Equal("risks.critical 1!, risks.open 2, actions.overdue 1!, findings.new 2, webhooks.failed 2!", Values(summary));
        Assert.All(summary.GetProperty("items").EnumerateArray(), i => Assert.Equal(["key", "value", "unit", "attention", "path"], i.EnumerateObject().Select(p => p.Name)));

        foreach (var item in summary.GetProperty("items").EnumerateArray())
        {
            var (key, path) = (item.GetProperty("key").GetString()!, item.GetProperty("path").GetString()!);
            Assert.StartsWith($"/o/{team.Organization}/", path, StringComparison.Ordinal);
            if (key.StartsWith("risks.", StringComparison.Ordinal) || key.StartsWith("actions.", StringComparison.Ordinal))
            {
                // The page sends its filters to the list as they are in the address.
                Assert.Equal(item.GetProperty("value").GetInt32(), (await team.Admin.GetAsync<JsonElement>("~" + path[$"/o/{team.Organization}".Length..])).GetProperty("total").GetInt32());
            }
        }
        Assert.Equal($$"""[{"key":"importToken","name":"AI Workflow Toolkit","expiresOn":"2026-12-31","path":"/o/{{team.Organization}}/settings/tokens"}]""", summary.GetProperty("keys").GetRawText());
    }

    [Fact]
    public async Task Keys_and_webhooks_are_only_for_administrators_and_nothing_tells_names_or_secrets()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await FillAsync(app, team);
        foreach (var browser in new[] { team.Viewer, team.Contributor, team.Auditor })
        {
            var summary = await ReadAsync(browser);
            Assert.Equal("risks.critical 1!, risks.open 2, actions.overdue 1!, findings.new 2", Values(summary));
            Assert.False(summary.TryGetProperty("keys", out _));
        }
        // A platform administrator who is not a member sees nothing of the organisation.
        await app.UserAsync("Outsider", platformAdmin: true);
        Assert.Equal("""{"version":1,"items":[]}""", (await ReadAsync(await app.SignInAsync("Outsider"))).GetRawText());

        var text = (await ReadAsync(team.Admin)).GetRawText();
        foreach (var hidden in new[] { "Title", "Secret", "sati_", "example.com", "Company", "OrgAdmin" })
        {
            Assert.DoesNotContain(hidden, text, StringComparison.OrdinalIgnoreCase);
        }
        // An ended token is not a working connection any more.
        app.Time.Now = app.Time.Now.AddDays(31);
        var later = await app.SignInAsync(team.People[Role.OrgAdmin].Name);
        Assert.Equal(0, (await ReadAsync(later)).GetProperty("keys").GetArrayLength());
    }

    [Fact]
    public async Task It_adds_up_the_persons_own_organisations_and_no_others()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        var strangers = await app.TeamAsync("Strange");
        await FillAsync(app, strangers);
        await theirs.Auditor.RiskAsync("One");
        await ours.Admin.PostAsync<OrgEndpoints.NewToken>("~/import-tokens", new { name = "Ours", days = 5 });
        await theirs.Admin.PostAsync<OrgEndpoints.NewToken>("~/import-tokens", new { name = "Theirs", days = 5 });
        // An administrator at home, and a reader at the neighbour's.
        await theirs.Platform.PostAsync($"platform/organizations/{theirs.Organization}/members", new { userId = ours.People[Role.OrgAdmin].Id, role = "viewer" });

        string PathOf(JsonElement summary, string key) => summary.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("key").GetString() == key).GetProperty("path").GetString()!;
        var summary = await ReadAsync(ours.Admin);
        Assert.Equal("risks.critical 0, risks.open 1, actions.overdue 0, findings.new 0, webhooks.failed 0", Values(summary));
        Assert.Equal($"/o/{theirs.Organization}/risks?open=true", PathOf(summary, "risks.open"));
        Assert.Equal($"/o/{ours.Organization}/settings/webhook", PathOf(summary, "webhooks.failed"));
        Assert.Equal("Ours", Assert.Single(summary.GetProperty("keys").EnumerateArray()).GetProperty("name").GetString());

        await ours.Auditor.RiskAsync("Two");
        await ours.Auditor.RiskAsync("Three");
        summary = await ReadAsync(ours.Admin);
        Assert.Equal("risks.critical 0, risks.open 3, actions.overdue 0, findings.new 0, webhooks.failed 0", Values(summary));
        Assert.Equal($"/o/{ours.Organization}/risks?open=true", PathOf(summary, "risks.open"));
    }

    [Fact]
    public async Task It_needs_a_session_and_does_not_keep_one_open()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await app.Anonymous().FailsAsync(401, "signed_out", HttpMethod.Get, "summary");
        for (var i = 0; i < 7; i++)
        {
            app.Time.Now = app.Time.Now.AddHours(1);
            await ReadAsync(team.Viewer);
        }
        // Another page keeps its session, and the one that only asks the summary loses it after the idle time.
        await team.Auditor.GetAsync<JsonElement>("me");
        app.Time.Now = app.Time.Now.AddHours(1);
        await team.Viewer.FailsAsync(401, "signed_out", HttpMethod.Get, "summary");
        await ReadAsync(team.Auditor);
    }

    [Fact]
    public async Task Only_the_origin_of_the_setting_can_read_it_from_another_site()
    {
        await using var app = await TestApp.StartAsync(("SUMMARY_ORIGIN", Workbench));
        var team = await app.TeamAsync();
        foreach (var (browser, status) in new[] { (team.Viewer, HttpStatusCode.OK), (app.Anonymous(), HttpStatusCode.Unauthorized) })
        {
            var allowed = await AskAsync(browser, Workbench);
            Assert.Equal((status, Workbench, "true"), (allowed.StatusCode, Header(allowed, "Access-Control-Allow-Origin"), Header(allowed, "Access-Control-Allow-Credentials")));
            Assert.Contains("Origin", Header(allowed, "Vary"), StringComparison.Ordinal);
            foreach (var origin in new[] { null, "null", "https://evil.example.com", "http://workbench.example.com", "https://workbench.example.com:8443", "https://workbench.example.com.evil.example" })
            {
                var other = await AskAsync(browser, origin);
                Assert.Equal((status, "", ""), (other.StatusCode, Header(other, "Access-Control-Allow-Origin"), Header(other, "Access-Control-Allow-Credentials")));
                Assert.Contains("Origin", Header(other, "Vary"), StringComparison.Ordinal);
            }
        }
        // No other address and no other method, also not the question that a browser asks before a change.
        foreach (var (path, method) in new[] { ("me", HttpMethod.Get), ("info", HttpMethod.Get), ("summary/", HttpMethod.Options), ("summary", HttpMethod.Options), ("summary", HttpMethod.Post), ("summary/more", HttpMethod.Get) })
        {
            var other = await AskAsync(team.Viewer, Workbench, path, method);
            Assert.DoesNotContain(other.Headers, h => h.Key.StartsWith("Access-Control", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public async Task Without_the_setting_no_other_site_can_read_it()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var answer = await AskAsync(team.Viewer, Workbench);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.DoesNotContain(answer.Headers, h => h.Key.StartsWith("Access-Control", StringComparison.OrdinalIgnoreCase));
    }
}
