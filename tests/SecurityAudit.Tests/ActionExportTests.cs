using System.Text.Json;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

public sealed class ActionExportTests
{
    private const string Path = "~/actions/export";

    private static async Task<Guid> ActionAsync(Browser person, Guid risk, string title, string? instructions = null, string? dueOn = null, Guid? assignee = null) =>
        (await person.PostAsync<Created>($"~/risks/{risk}/actions", new { title, instructions, dueOn, assigneeId = assignee, rowVersion = 0 })).Id;

    private static async Task<string[]> OfferedAsync(Browser person, string query = "") =>
        [.. (await person.GetAsync<ActionExport.ExportChoices>(Path + query)).Actions.Select(a => a.Title)];

    private static async Task DoneAsync(Browser person, Guid risk, Guid action)
    {
        var view = await person.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk}");
        await person.PostAsync($"~/actions/{action}/status", new { status = "done", rowVersion = view.Actions.Single(a => a.Id == action).RowVersion });
    }

    [Fact]
    public async Task The_file_has_the_chosen_actions_in_the_agreed_format_and_no_people()
    {
        await using var app = await TestApp.StartAsync(("PUBLIC_URL", "https://audit.example.com/"));
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~", new { name = "Company", settings = new OrgSettings { RedactionTerms = ["Kettu"] } });
        var owner = team.People[Role.Contributor].Id;
        var risk = await team.Auditor.RiskAsync("The database cannot be restored", 5, 5, owner);
        var first = await ActionAsync(team.Auditor, risk.Id, "Repair the job", "Ask help@example.com.\nProject Kettu, password=hunter22", "2027-02-01", owner);
        var second = await ActionAsync(team.Auditor, risk.Id, "Test again");
        await ActionAsync(team.Auditor, risk.Id, "Not chosen");

        var response = await team.Auditor.SendAsync(HttpMethod.Post, Path, new { ids = new[] { second, first, first } });
        Assert.Equal(("application/json", "corrective-actions-2026-12-01.json"), (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentDisposition!.FileName));
        var text = await response.Content.ReadAsStringAsync();
        var expected = $$"""
            {"format":"business-suite/corrective-actions","version":1,"source":"security-audit-toolkit","exportedAt":"{{app.Time.Now.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}}","actions":[
            {"id":"{{first}}","title":"Repair the job","instructions":"Ask [redacted email].\nProject [redacted], password=[redacted]","dueOn":"2027-02-01","severity":"critical",
            "risk":{"number":1,"title":"The database cannot be restored"},"url":"https://audit.example.com/o/{{team.Organization}}/risks/{{risk.Id}}"},
            {"id":"{{second}}","title":"Test again","instructions":"","dueOn":null,"severity":"critical",
            "risk":{"number":1,"title":"The database cannot be restored"},"url":"https://audit.example.com/o/{{team.Organization}}/risks/{{risk.Id}}"}]}
            """;
        Assert.Equal(JsonSerializer.Serialize(JsonDocument.Parse(expected)), JsonSerializer.Serialize(JsonDocument.Parse(text)));
        foreach (var person in team.People.Values)
        {
            Assert.DoesNotContain(person.Name, text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(person.Email, text, StringComparison.OrdinalIgnoreCase);
        }

        // What was shown before saving is what was saved, and the history tells about it.
        var shown = (await team.Auditor.GetAsync<JsonElement>(Path)).GetProperty("actions").EnumerateArray().Where(a => a.GetProperty("title").GetString() != "Not chosen");
        Assert.Equal(JsonDocument.Parse(text).RootElement.GetProperty("actions").EnumerateArray().Select(a => JsonSerializer.Serialize(a)), shown.Select(a => JsonSerializer.Serialize(a)));
        Assert.Equal("R-1 The database cannot be restored (2)", (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}")).History.Single(h => h.Action == "action.exported").Detail);
    }

    [Fact]
    public async Task Only_open_actions_that_the_person_can_edit_are_offered_and_given()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var own = await team.Contributor.RiskAsync("Own");
        var other = await team.Auditor.RiskAsync("Other");
        var accepted = await team.Auditor.RiskAsync("Accepted");
        var ownAction = await ActionAsync(team.Contributor, own.Id, "Own action", dueOn: "2026-11-20");
        var otherAction = await ActionAsync(team.Auditor, other.Id, "Other action", assignee: team.People[Role.Contributor].Id);
        var doneAction = await ActionAsync(team.Auditor, other.Id, "Done action");
        var acceptedAction = await ActionAsync(team.Auditor, accepted.Id, "Accepted action");
        await DoneAsync(team.Auditor, other.Id, doneAction);
        accepted = await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{accepted.Id}");
        await team.Auditor.PostAsync($"~/risks/{accepted.Id}/decision", new { decision = "accept", note = "Looked at together", rowVersion = accepted.RowVersion });

        Assert.Equal(["Own action", "Other action"], await OfferedAsync(team.Auditor));
        Assert.Equal(["Own action"], await OfferedAsync(team.Contributor));
        Assert.Equal(["Other action"], await OfferedAsync(team.Auditor, $"?riskId={other.Id}"));
        Assert.Equal(["Own action"], await OfferedAsync(team.Auditor, "?overdue=true"));
        Assert.Equal(["Other action"], await OfferedAsync(team.Auditor, "?search=other"));
        Assert.Empty(await OfferedAsync(team.Auditor, "?status=done"));
        await team.Viewer.FailsAsync(403, "forbidden", HttpMethod.Get, Path);

        // The choice is checked again when the file is made, all or nothing.
        var file = await team.Contributor.PostAsync<JsonElement>(Path, new { ids = new[] { ownAction } });
        Assert.Equal(JsonValueKind.Null, file.GetProperty("actions")[0].GetProperty("url").ValueKind);
        await team.Contributor.FailsAsync(403, "forbidden", HttpMethod.Post, Path, new { ids = new[] { ownAction, otherAction } });
        await team.Auditor.FailsAsync(409, "action_finished", HttpMethod.Post, Path, new { ids = new[] { otherAction, doneAction } });
        await team.Auditor.FailsAsync(409, "status", HttpMethod.Post, Path, new { ids = new[] { acceptedAction } });
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, Path, new { ids = Array.Empty<Guid>() });
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, Path, new { ids = Enumerable.Range(0, 201).Select(_ => Guid.NewGuid()) });

        var theirs = await app.TeamAsync("Their");
        await theirs.Admin.FailsAsync(404, "not_found", HttpMethod.Post, Path, new { ids = new[] { ownAction } });
        Assert.Empty(await OfferedAsync(theirs.Admin));
    }
}
