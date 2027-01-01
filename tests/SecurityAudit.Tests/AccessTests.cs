using System.Text.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

/// <summary>Authorization and organisation isolation, checked for every endpoint that the application has.</summary>
public sealed class AccessTests
{
    private const string Prefix = "/api/v1/organizations/{org}";

    private sealed record Endpoint(HttpMethod Method, string Path, Permission? Permission)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    private static List<Endpoint> Endpoints(TestApp app) => [.. app.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        .Where(e => e.RoutePattern.RawText!.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(e => new Endpoint(new HttpMethod(e.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods[0]), "~" + e.RoutePattern.RawText![Prefix.Length..].TrimEnd('/'),
            e.Metadata.OfType<Permission>().Cast<Permission?>().LastOrDefault()))];

    /// <summary>Fills the route values: with the given objects, or with ids that nothing has.</summary>
    private static string Fill(string path, IReadOnlyDictionary<string, string>? ids = null)
    {
        foreach (var (name, value) in ids ?? new Dictionary<string, string>())
        {
            path = path.Replace($"{{{name}:guid}}", value, StringComparison.Ordinal);
        }
        return System.Text.RegularExpressions.Regex.Replace(path.Replace("{kind}", "remediation", StringComparison.Ordinal), @"\{\w+:guid\}", _ => Guid.NewGuid().ToString());
    }

    /// <summary>A body that every handler can read, so that the answer comes from the access rules or the handler and not from the parser.</summary>
    private static object? Body(Endpoint endpoint)
    {
        if (endpoint.Method == HttpMethod.Get || endpoint.Method == HttpMethod.Delete)
        {
            return null;
        }
        return endpoint.Path is "~/evidence" or "~/evidence/{id:guid}/versions" or "~/imports" or "~/imports/preview" ? Browser.File("a.txt", "text")
            : endpoint.Path is "~/templates/file" ? new { format = "x", version = 1, name = "x", controls = Array.Empty<object>() }
            : new Dictionary<string, object?>
            {
                ["name"] = "Changed",
                ["title"] = "Changed",
                ["email"] = "new@example.com",
                ["body"] = "Changed",
                ["note"] = "Changed text",
                ["decision"] = "accept",
                ["role"] = "viewer",
                ["days"] = 5,
                ["templateId"] = Guid.NewGuid(),
                ["evidenceId"] = Guid.NewGuid(),
                ["collectedOn"] = "2026-11-01",
                ["nextDueOn"] = "2027-01-01",
                ["intervalMonths"] = 12,
                ["leadDays"] = 1,
                ["enabled"] = true,
                ["url"] = "https://hooks.example.com/x",
                ["riskCritical"] = true,
                ["likelihood"] = 1,
                ["impact"] = 1,
                ["archived"] = false,
                ["rowVersion"] = 0,
                ["controls"] = Array.Empty<object>(),
                ["settings"] = new OrgSettings(),
                ["result"] = "met",
                ["status"] = endpoint.Path.Contains("findings", StringComparison.Ordinal) ? "dismissed" : "inProgress",
            };
    }

    [Fact]
    public async Task Every_organisation_endpoint_names_its_permission()
    {
        await using var app = await TestApp.StartAsync();
        var endpoints = Endpoints(app);
        Assert.True(endpoints.Count > 60, $"{endpoints.Count}");
        Assert.DoesNotContain(endpoints, e => e.Permission is null);
        // Reading needs no more than its label says, and nothing that changes data is open to viewers.
        Assert.DoesNotContain(endpoints, e => e.Method != HttpMethod.Get && e.Permission == Permission.View);
    }

    [Fact]
    public async Task Every_endpoint_refuses_roles_below_its_permission_and_people_who_are_not_signed_in()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var anonymous = app.Anonymous();
        anonymous.Organization = team.Organization;
        var wrong = new List<string>();
        foreach (var endpoint in Endpoints(app))
        {
            var response = await anonymous.SendAsync(endpoint.Method, Fill(endpoint.Path), Body(endpoint));
            if ((int)response.StatusCode != 401)
            {
                wrong.Add($"not signed in, {endpoint}: {(int)response.StatusCode}");
            }
            foreach (var role in Enum.GetValues<Role>())
            {
                var allowed = role >= Access.LowestRole(endpoint.Permission!.Value);
                // An administrator who really could change the organisation is not tried here: the workflow tests do it.
                if (allowed && endpoint.Method != HttpMethod.Get)
                {
                    continue;
                }
                var status = (int)(await team.Of(role).SendAsync(endpoint.Method, Fill(endpoint.Path), Body(endpoint))).StatusCode;
                if (allowed ? status is 401 or 403 or >= 500 : status != 403)
                {
                    wrong.Add($"{role}, {endpoint}: {status}");
                }
            }
        }
        Assert.Empty(wrong);
    }

    [Fact]
    public async Task An_auditor_reads_the_audit_log_and_nothing_else_of_the_administration()
    {
        await using var app = await TestApp.StartAsync();
        string[] Reading(Permission permission) => [.. Endpoints(app).Where(e => e.Method == HttpMethod.Get && e.Permission == permission).Select(e => e.Path).Order(StringComparer.Ordinal)];
        Assert.Equal(["~/audit"], Reading(Permission.Audit));
        // Whoever adds an endpoint here decides about the auditor too.
        Assert.Equal(["~/import-tokens", "~/members", "~/webhook", "~/webhook/deliveries", "~/webhooks", "~/webhooks/{id:guid}/deliveries"], Reading(Permission.Manage));

        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await theirs.Auditor.RiskAsync("Their risk");
        await ours.Auditor.RiskAsync("Our risk");
        var log = await ours.Auditor.GetAsync<Paged<OrgEndpoints.AuditRow>>("~/audit");
        Assert.Contains(log.Items, a => a.Action == "risk.created" && a.Detail == "R-1 Our risk");
        Assert.DoesNotContain(log.Items, a => a.Detail.Contains("Their", StringComparison.Ordinal) || a.Actor.Contains("Their", StringComparison.Ordinal));
        await ours.Contributor.FailsAsync(403, "forbidden", HttpMethod.Get, "~/audit");
        await ours.Auditor.FailsAsync(403, "forbidden", HttpMethod.Get, "platform/audit");
    }

    [Fact]
    public async Task Nobody_reaches_another_organisation_through_any_endpoint()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        var ids = await FillOrganisationAsync(app, theirs);
        var before = await SnapshotAsync(app, theirs.Organization);

        // Their organisation in the address: the same answer as for one that does not exist.
        ours.Admin.Organization = theirs.Organization;
        ours.Platform.Organization = theirs.Organization;
        var wrong = new List<string>();
        foreach (var endpoint in Endpoints(app))
        {
            foreach (var (who, browser) in new[] { ("administrator", ours.Admin), ("platform administrator", ours.Platform) })
            {
                var status = (int)(await browser.SendAsync(endpoint.Method, Fill(endpoint.Path, ids[endpoint.Path.Split('/')[1..].FirstOrDefault() ?? ""]), Body(endpoint))).StatusCode;
                if (status != 404)
                {
                    wrong.Add($"{who}, their address, {endpoint}: {status}");
                }
            }
        }

        // Our organisation in the address, and their objects in it.
        ours.Admin.Organization = ours.Organization;
        foreach (var endpoint in Endpoints(app).Where(e => e.Path.Contains(":guid", StringComparison.Ordinal)))
        {
            var status = (int)(await ours.Admin.SendAsync(endpoint.Method, Fill(endpoint.Path, ids[endpoint.Path.Split('/')[1]]), Body(endpoint))).StatusCode;
            // 400 is a wrong reference in the body, which is refused before the object is looked for.
            if (status is not (404 or 400) && !(status == 200 && endpoint.Path.EndsWith("/history", StringComparison.Ordinal)))
            {
                wrong.Add($"their object, {endpoint}: {status}");
            }
        }
        Assert.Empty(wrong);
        Assert.Equal(before, await SnapshotAsync(app, theirs.Organization));
    }

    [Fact]
    public async Task References_to_objects_of_another_organisation_are_refused()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        var ids = await FillOrganisationAsync(app, theirs);
        var (assessment, item) = (ids["assessments"]["id"], ids["assessments"]["item"]);
        var (evidence, risk, template, category) = (ids["evidence"]["id"], ids["risks"]["id"], ids["templates"]["id"], ids["categories"]["id"]);
        var stranger = theirs.People[Role.Auditor].Id;
        var our = await ours.Auditor.AssessmentAsync();
        var ourItem = our.Items[0].Id;
        var ourRisk = await ours.Auditor.RiskAsync();
        var ourTemplate = (await ours.Auditor.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates"))[0].Id;

        foreach (var (path, body) in new (string, object)[]
        {
            ("~/assessments", new { title = "x", templateId = template }),
            ("~/assessments", new { title = "x", templateId = ourTemplate, leadId = stranger }),
            ("~/risks", new { title = "x", likelihood = 1, impact = 1, ownerId = stranger }),
            ("~/risks", new { title = "x", likelihood = 1, impact = 1, categoryId = category }),
            ("~/risks", new { title = "x", likelihood = 1, impact = 1, itemId = item }),
            ($"~/risks/{ourRisk.Id}/actions", new { title = "x", assigneeId = stranger, rowVersion = 0 }),
            ($"~/risks/{ourRisk.Id}/attachments", new { evidenceId = evidence }),
            ($"~/assessments/{our.Id}/items/{ourItem}/evidence", new { evidenceId = evidence }),
            ("~/schedules", new { title = "x", templateId = template, intervalMonths = 12, nextDueOn = "2027-01-01", leadDays = 1, enabled = true }),
            ("~/templates", new { name = "x", archived = false, rowVersion = 0, controls = new[] { new { categoryId = category, code = "A", title = "A", weight = 1, evidenceRequired = false } } }),
        })
        {
            await ours.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, path, body);
        }
        foreach (var (field, value) in new[] { ("itemId", item), ("riskId", risk), ("ownerId", stranger.ToString()) })
        {
            await ours.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, "~/evidence", Browser.File("a.txt", "x", (field, value)));
        }
        await ours.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, "~/imports", Browser.File("f.json", Samples.Import("findings.json"), ("itemIds", item)));
        await ours.Auditor.FailsAsync(400, "invalid", HttpMethod.Get, $"~/reports/executive?format=json&assessmentId={assessment}");
        await ours.Auditor.FailsAsync(400, "invalid", HttpMethod.Get, $"~/reports/comparison?format=json&assessmentId={our.Id}&compareToId={assessment}");
        // Copying notes from another organisation's assessment gives nothing.
        var copy = (await ours.Auditor.PostAsync<Created>("~/assessments", new { title = "x", templateId = ourTemplate, copyFromId = assessment })).Id;
        Assert.All((await ours.Auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{copy}")).Items, i => Assert.Empty(i.Notes));
    }

    [Fact]
    public async Task Lists_dashboards_and_reports_show_only_the_own_organisation()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await FillOrganisationAsync(app, theirs);
        foreach (var path in new[] { "~/assessments", "~/evidence", "~/imports", "~/risks", "~/actions", "~/webhook/deliveries" })
        {
            Assert.Equal(0, (await ours.Admin.GetAsync<JsonElement>(path)).GetProperty("total").GetInt32());
            Assert.True((await theirs.Admin.GetAsync<JsonElement>(path)).GetProperty("total").GetInt32() > 0, path);
        }
        foreach (var path in new[] { "~/dashboard", "~/people", "~/members", "~/audit", "~/schedules", "~/import-tokens", "~/reports/remediation?format=json", "~/webhook", "~/webhooks", "" })
        {
            Assert.DoesNotContain("their", (await ours.Admin.GetAsync<JsonElement>(path.Length == 0 ? "~" : path)).GetRawText(), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_database_layer_hides_and_refuses_rows_of_other_organisations()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await theirs.Auditor.RiskAsync();

        await using var none = TemplateDatabase.Context(app.Database);
        Assert.DoesNotContain(none.Model.GetEntityTypes(), t => typeof(IOrgOwned).IsAssignableFrom(t.ClrType) && t.GetDeclaredQueryFilters().Count == 0);
        Assert.Empty(await none.Risks.ToListAsync());
        Assert.Empty(await none.Categories.ToListAsync());

        var tenant = new Tenant();
        tenant.Enter(ours.Organization, Role.OrgAdmin);
        await using var db = TemplateDatabase.Context(app.Database, tenant);
        Assert.Empty(await db.Risks.ToListAsync());
        db.Risks.Add(new Risk { Title = "x", Likelihood = 1, Impact = 1, Number = 99, OrganizationId = theirs.Organization });
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        db.Risks.Remove(await db.Risks.IgnoreQueryFilters().SingleAsync());
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        Assert.Throws<InvalidOperationException>(() => tenant.Enter(theirs.Organization, Role.OrgAdmin));
    }

    [Fact]
    public async Task Platform_pages_are_only_for_the_platform_administrator()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        foreach (var (method, path) in new[] { (HttpMethod.Get, "platform/organizations"), (HttpMethod.Get, "platform/users"), (HttpMethod.Get, "platform/audit"), (HttpMethod.Post, $"platform/users/{Guid.NewGuid()}/setup-link"),
            (HttpMethod.Post, $"platform/users/{Guid.NewGuid()}/reset-totp"), (HttpMethod.Delete, $"platform/organizations/{team.Organization}?confirm=Company") })
        {
            await team.Admin.FailsAsync(403, "forbidden", method, path);
            await app.Anonymous().FailsAsync(401, "signed_out", method, path);
        }
        await team.Admin.FailsAsync(403, "forbidden", HttpMethod.Post, "platform/organizations", new { name = "x", language = "en" });
        await team.Admin.FailsAsync(403, "forbidden", HttpMethod.Put, $"platform/users/{team.People[Role.OrgAdmin].Id}", new { disabled = false, isPlatformAdmin = true });
        await team.Admin.FailsAsync(403, "forbidden", HttpMethod.Post, $"platform/organizations/{team.Organization}/members", new { userId = team.People[Role.Viewer].Id, role = "orgAdmin" });
    }

    /// <summary>One object of every kind, by the first part of the address.</summary>
    private static async Task<Dictionary<string, Dictionary<string, string>>> FillOrganisationAsync(TestApp app, Team team)
    {
        var a = team.Auditor;
        var assessment = await a.AssessmentAsync();
        var item = assessment.Items[0].Id;
        await a.PutAsync($"~/assessments/{assessment.Id}/items/{item}", new { result = "met", notes = "Their notes", rowVersion = assessment.Items[0].RowVersion });
        var evidence = await a.EvidenceAsync("Their text", "their.txt", ("title", "Their evidence"), ("itemId", item.ToString()));
        var view = await a.GetAsync<EvidenceEndpoints.EvidenceView>($"~/evidence/{evidence}");
        var risk = (await a.RiskAsync("Their risk")).Id;
        var action = (await a.PostAsync<Created>($"~/risks/{risk}/actions", new { title = "Their action", dueOn = "2026-12-05", rowVersion = 0 })).Id;
        await a.PostAsync($"~/risks/{risk}/comments", new { body = "Their comment" });
        await a.PostAsync($"~/risks/{risk}/attachments", new { evidenceId = evidence });
        var import = (await a.PostAsync<Created>("~/imports", Browser.File("their.json", Samples.Import("findings.json")))).Id;
        var finding = (await a.GetAsync<ImportEndpoints.ImportView>($"~/imports/{import}")).Findings[0].Id;
        var template = (await a.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates"))[0].Id;
        var schedule = (await a.PostAsync<Created>("~/schedules", new { title = "Their schedule", templateId = template, intervalMonths = 12, nextDueOn = "2027-06-01", leadDays = 10, enabled = true })).Id;
        var token = (await team.Admin.PostAsync<OrgEndpoints.NewToken>("~/import-tokens", new { name = "Their token", days = 5 })).Id;
        var category = (await a.GetAsync<List<OrgEndpoints.CategoryView>>("~/categories"))[0].Id;
        await team.Admin.PutAsync("~/webhook", new { url = "https://their.example.com/hook", enabled = true, riskCritical = true });
        await a.RiskAsync("Their worst risk", 5, 5);
        var delivery = (await team.Admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>("~/webhook/deliveries")).Items[0].Id;
        var comment = (await a.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk}")).Comments[0].Id;
        Dictionary<string, string> Ids(params (string Key, object? Value)[] values) => values.ToDictionary(v => v.Key, v => v.Value!.ToString()!);
        var result = new Dictionary<string, Dictionary<string, string>>
        {
            ["assessments"] = Ids(("id", assessment.Id), ("item", item), ("evidence", evidence)),
            ["evidence"] = Ids(("id", evidence), ("version", view.Versions[0].Id)),
            ["risks"] = Ids(("id", risk), ("comment", comment), ("evidence", evidence)),
            ["actions"] = Ids(("id", action)),
            ["imports"] = Ids(("id", import), ("finding", finding)),
            ["templates"] = Ids(("id", template)),
            ["schedules"] = Ids(("id", schedule)),
            ["import-tokens"] = Ids(("id", token)),
            ["categories"] = Ids(("id", category)),
            ["webhook"] = Ids(("id", delivery)),
            ["webhooks"] = Ids(("id", (await team.Admin.GetAsync<List<WebhookEndpoints.WebhookRow>>("~/webhooks"))[0].Id), ("delivery", delivery)),
            ["members"] = Ids(("user", team.People[Role.Viewer].Id)),
        };
        foreach (var other in new[] { "", "onboarding", "people", "audit", "dashboard", "reports" })
        {
            result[other] = [];
        }
        return result;
    }

    /// <summary>Everything of the organisation as text, to see that nothing has changed.</summary>
    private static Task<string> SnapshotAsync(TestApp app, Guid organization) => app.InDbAsync(organization, async db =>
    {
        var text = new System.Text.StringBuilder();
        foreach (var type in db.Model.GetEntityTypes().Where(t => typeof(IOrgOwned).IsAssignableFrom(t.ClrType)).OrderBy(t => t.Name))
        {
            var table = type.GetTableName();
#pragma warning disable EF1002 // The table names come from the model.
            var rows = await db.Database.SqlQueryRaw<string>($"SELECT t::text AS \"Value\" FROM \"{table}\" t WHERE \"OrganizationId\" = '{organization}' ORDER BY 1").ToListAsync();
#pragma warning restore EF1002
            Assert.True(rows.Count > 0, $"{table} is empty, so the test would not notice a change.");
            text.AppendJoin('\n', rows);
        }
        return text.Append(await db.Organizations.Where(o => o.Id == organization).Select(o => o.Name).SingleAsync()).ToString();
    });
}
