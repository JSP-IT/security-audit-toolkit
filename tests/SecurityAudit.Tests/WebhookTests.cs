using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Tests;

public sealed class WebhookTests
{
    private static readonly string Secret = Convert.ToBase64String("security-audit-toolkit-test-key!"u8);

    /// <summary>A small server at 127.0.0.1 that keeps what it gets and answers what the test wants.</summary>
    private sealed class Receiver : IAsyncDisposable
    {
        public sealed record Request(string Path, Dictionary<string, string> Headers, string Body)
        {
            public JsonElement Json => JsonDocument.Parse(Body).RootElement;
        }

        private readonly WebApplication server;
        private int connections;

        private Receiver(WebApplication server) => this.server = server;

        public ConcurrentQueue<Request> Requests { get; } = [];
        public int Connections => connections;
        public Action<HttpResponse> Answer { get; set; } = r => r.StatusCode = 202;
        public int Port => new Uri(server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port;
        public string Url => $"http://127.0.0.1:{Port}/hooks/1";
        public Request Last => Requests.Last();

        public static async Task<Receiver> StartAsync(X509Certificate2? certificate = null)
        {
            var builder = WebApplication.CreateSlimBuilder();
            builder.Logging.ClearProviders();
            Receiver? receiver = null;
            builder.WebHost.UseKestrelHttpsConfiguration().ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, listen =>
            {
                listen.Use(next => connection =>
                {
                    Interlocked.Increment(ref receiver!.connections);
                    return next(connection);
                });
                if (certificate is not null)
                {
                    listen.UseHttps(certificate);
                }
            }));
            var app = builder.Build();
            receiver = new Receiver(app);
            app.Run(async context =>
            {
                using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
                receiver.Requests.Enqueue(new Request(context.Request.Path, context.Request.Headers.ToDictionary(h => h.Key.ToLowerInvariant(), h => h.Value.ToString()), await reader.ReadToEndAsync()));
                receiver.Answer(context.Response);
            });
            await app.StartAsync();
            return receiver;
        }

        public ValueTask DisposeAsync() => server.DisposeAsync();
    }

    private static Task<TestApp> StartAsync(string privateHosts = "127.0.0.1") => TestApp.StartAsync(("OUTBOUND_PRIVATE_HOSTS", privateHosts));

    private static object Settings(string url, bool enabled = true, bool assessmentCompleted = true, bool riskCritical = true, bool includeReport = false, string? secret = "") =>
        new { url, enabled, assessmentCompleted, riskCritical, includeReport, secret = secret == "" ? Secret : secret };

    private static async Task<List<WebhookEndpoints.DeliveryRow>> HistoryAsync(Browser admin) =>
        [.. (await admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>("~/webhook/deliveries")).Items];

    /// <summary>Straight from the database, because a session does not last over the longest waits.</summary>
    private static Task<List<WebhookDelivery>> RowsAsync(TestApp app, Team team) => app.InDbAsync(team.Organization, db => db.WebhookDeliveries.OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).ToListAsync());

    private static Task<List<string>> AuditAsync(TestApp app, Team team) => app.InDbAsync(team.Organization, db => db.AuditEvents.OrderBy(a => a.Id).Where(a => a.Action.StartsWith("webhook.")).Select(a => a.Action + ": " + a.Detail).ToListAsync());

    private static Task CompleteAsync(Browser auditor, AssessmentEndpoints.AssessmentView assessment) => auditor.PostAsync($"~/assessments/{assessment.Id}/status", new { status = "completed" });

    /// <summary>
    /// The value was made with signature() in server/src/integrations/webhook.ts of AI Workflow Toolkit, and its
    /// verifySignature() accepts it.
    /// </summary>
    [Fact]
    public void The_signature_is_the_one_that_the_receiver_counts()
    {
        const string body = """{"event":"risk.critical","title":"Pääsy"}""";
        Assert.Equal("v1=9ff32219c2c67ca2e92874b518c83d4d02611a928d8747835fc7183438e1de04",
            WebhookSignature.Sign(Secret, "1796115600", "0193f5a0-0000-7000-8000-000000000001", "risk.critical", body));
        Assert.True(WebhookSignature.IsSecret(Secret));
        Assert.True(WebhookSignature.IsSecret(WebhookSignature.NewSecret()));
        Assert.False(WebhookSignature.IsSecret("not base64!"));
        Assert.False(WebhookSignature.IsSecret(Convert.ToBase64String(new byte[15])));
    }

    [Theory]
    [InlineData("8.8.8.8", true)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("::ffff:8.8.8.8", true)]
    [InlineData("0.0.0.0", false)]
    [InlineData("10.1.2.3", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("169.254.169.254", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("::", false)]
    [InlineData("::1", false)]
    [InlineData("::ffff:127.0.0.1", false)]
    [InlineData("64:ff9b::7f00:1", false)]
    [InlineData("2002:7f00:1::", false)]
    [InlineData("fc00::1", false)]
    [InlineData("fe80::1", false)]
    [InlineData("ff02::1", false)]
    public void Only_addresses_of_the_internet_are_public(string address, bool expected) => Assert.Equal(expected, OutboundGate.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("hooks.example.com", "This is not a web address.")]
    [InlineData("ftp://example.com/x", "This is not a web address.")]
    [InlineData("https://user:password@example.com/x", "This is not a web address.")]
    [InlineData("https://example.com/x#part", "This is not a web address.")]
    [InlineData("http://example.com/x", "The address must begin with https://.")]
    [InlineData("https://127.0.0.1/x", "The server does not allow connections to this address.")]
    [InlineData("https://2130706433/x", "The server does not allow connections to this address.")]
    [InlineData("https://[::1]/x", "The server does not allow connections to this address.")]
    [InlineData("https://[::ffff:10.0.0.1]/x", "The server does not allow connections to this address.")]
    [InlineData("https://169.254.169.254/latest", "The server does not allow connections to this address.")]
    [InlineData("http://inside.example.org.evil.com/x", "The address must begin with https://.")]
    [InlineData("http://flows.lan/x", "The address must begin with https://.")]
    [InlineData("https://example.com/x", null)]
    [InlineData("http://workflows:8530/hooks/1", null)]
    [InlineData("http://a.inside.example.org/x", null)]
    [InlineData("https://192.168.1.5/x", null)]
    public async Task Unsuitable_addresses_are_refused_when_they_are_saved(string url, string? message)
    {
        await using var app = await StartAsync("workflows, *.inside.example.org 192.168.1.5");
        var problem = app.Services.GetRequiredService<OutboundGate>().Problem(url, out _);
        Assert.Equal(message, problem?.Fields?["url"]);
    }

    [Fact]
    public async Task Nothing_is_sent_or_kept_before_an_administrator_turns_it_on()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        var empty = await team.Admin.GetAsync<WebhookEndpoints.WebhookView>("~/webhook");
        Assert.Equal(new WebhookEndpoints.WebhookView("", false, false, false, false, null), empty);
        await team.Auditor.RiskAsync("First", 5, 5);
        // Saved, but off; and then on, but for the other event only.
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, enabled: false));
        await team.Auditor.RiskAsync("Second", 5, 5);
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, riskCritical: false));
        await team.Auditor.RiskAsync("Third", 5, 5);
        await team.Auditor.RiskAsync("Not critical", 1, 1);
        await app.SendWebhooksAsync();
        Assert.Empty(await RowsAsync(app, team));
        Assert.Equal(0, receiver.Connections);

        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Put, "~/webhook", Settings(receiver.Url, assessmentCompleted: false, riskCritical: false));
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Put, "~/webhook", Settings("http://192.168.7.7/hook"));
        Assert.Equal(receiver.Url, (await team.Admin.GetAsync<WebhookEndpoints.WebhookView>("~/webhook")).Url);
    }

    [Fact]
    public async Task A_risk_that_becomes_critical_is_sent_once_and_signed()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        var risk = await team.Auditor.RiskAsync("Backups of anna@example.com are missing", 3, 3);
        Assert.Empty(await RowsAsync(app, team));
        async Task ChangeAsync(int likelihood, int impact)
        {
            var now = await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk.Id}");
            await team.Auditor.PutAsync($"~/risks/{risk.Id}", new { title = now.Title, likelihood, impact, dueOn = "2026-12-31", rowVersion = now.RowVersion });
        }
        await ChangeAsync(5, 5);
        await ChangeAsync(5, 4);
        await app.SendWebhooksAsync();
        await app.SendWebhooksAsync();

        var sent = Assert.Single(receiver.Requests);
        Assert.Equal("/hooks/1", sent.Path);
        Assert.Equal("application/json", sent.Headers["content-type"]);
        Assert.Equal("risk.critical", sent.Headers["webhook-event"]);
        Assert.Equal(app.Time.Now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture), sent.Headers["webhook-timestamp"]);
        Assert.Equal(WebhookSignature.Sign(Secret, sent.Headers["webhook-timestamp"], sent.Headers["idempotency-key"], "risk.critical", sent.Body), sent.Headers["webhook-signature"]);
        Assert.DoesNotContain("traceparent", sent.Headers.Keys);
        Assert.Equal(["format", "version", "event", "id", "occurredAt", "organization", "assessment", "risk", "report"], sent.Json.EnumerateObject().Select(p => p.Name));
        Assert.Equal("security-audit-event", sent.Json.GetProperty("format").GetString());
        Assert.Equal(1, sent.Json.GetProperty("version").GetInt32());
        Assert.Equal(sent.Headers["idempotency-key"], sent.Json.GetProperty("id").GetString());
        Assert.Equal("2026-12-01T09:00:00Z", sent.Json.GetProperty("occurredAt").GetString());
        Assert.Equal((team.Organization, "Company"), (sent.Json.GetProperty("organization").GetProperty("id").GetGuid(), sent.Json.GetProperty("organization").GetProperty("name").GetString()));
        var body = sent.Json.GetProperty("risk");
        Assert.Equal(["id", "number", "title", "category", "likelihood", "impact", "score", "severity", "status", "dueOn"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal((risk.Id, 1, 25, "critical", "open", "2026-12-31"),
            (body.GetProperty("id").GetGuid(), body.GetProperty("number").GetInt32(), body.GetProperty("score").GetInt32(), body.GetProperty("severity").GetString(), body.GetProperty("status").GetString(), body.GetProperty("dueOn").GetString()));
        Assert.DoesNotContain("anna@example.com", sent.Body, StringComparison.Ordinal);
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (sent.Json.GetProperty("assessment").ValueKind, sent.Json.GetProperty("report").ValueKind));

        var row = Assert.Single(await HistoryAsync(team.Admin));
        Assert.Equal((DeliveryStatus.Delivered, 1, 202, null, null), (row.Status, row.Attempts, row.HttpStatus, row.Error, row.NextAttemptAt));
        Assert.Equal("", (await RowsAsync(app, team))[0].Body);
    }

    [Fact]
    public async Task A_critical_risk_is_noticed_also_from_an_import_and_from_new_limits()
    {
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings("https://hooks.example.com/1"));
        await team.Auditor.RiskAsync("Close to the limit", 4, 4);
        var import = (await team.Auditor.PostAsync<Created>("~/imports", Browser.File("f.json", Samples.Import("findings.json")))).Id;
        var finding = (await team.Auditor.GetAsync<ImportEndpoints.ImportView>($"~/imports/{import}")).Findings[0].Id;
        await team.Auditor.PostAsync($"~/imports/{import}/findings/{finding}/risk", new { title = "From a report", likelihood = 5, impact = 5 });
        Assert.Equal(["R-2 From a report"], (await RowsAsync(app, team)).Select(d => d.Subject));

        var organization = await team.Admin.GetAsync<OrgEndpoints.OrganizationView>("~");
        await team.Admin.PutAsync("~", new { name = organization.Name, settings = new OrgSettings { HighFrom = 9, CriticalFrom = 15 } });
        Assert.Equal(["R-2 From a report", "R-1 Close to the limit"], (await RowsAsync(app, team)).Select(d => d.Subject));
    }

    [Fact]
    public async Task A_critical_risk_that_is_open_again_is_sent_once_for_each_time()
    {
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        var critical = (await team.Auditor.RiskAsync("No backups", 5, 5)).Id;
        var high = (await team.Auditor.RiskAsync("Old laptops", 3, 4)).Id;
        await team.Admin.PutAsync("~/webhook", Settings("https://hooks.example.com/1"));
        async Task DecideAsync(Guid risk, string decision, string? until = null)
        {
            var version = (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk}")).RowVersion;
            await team.Auditor.PostAsync($"~/risks/{risk}/decision", new { decision, note = "Looked at together", until, rowVersion = version });
        }
        async Task<int> CountAsync() => (await RowsAsync(app, team)).Count;

        foreach (var risk in new[] { critical, high })
        {
            await DecideAsync(risk, "submit");
            await DecideAsync(risk, "reject");
            await DecideAsync(risk, "submit");
            await DecideAsync(risk, "verify");
        }
        Assert.Equal(0, await CountAsync());
        await DecideAsync(critical, "reopen");
        await DecideAsync(high, "reopen");
        Assert.Equal("R-1 No backups", Assert.Single(await RowsAsync(app, team)).Subject);

        await DecideAsync(critical, "accept", "2026-12-20");
        Assert.Equal(1, await CountAsync());
        await DecideAsync(critical, "reopen");
        Assert.Equal(2, await CountAsync());

        // A decision that is refused sends nothing: the event is saved with the change or not at all.
        var old = (await team.Auditor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{critical}")).RowVersion;
        await DecideAsync(critical, "accept", "2026-12-20");
        await team.Auditor.FailsAsync(409, "changed", HttpMethod.Post, $"~/risks/{critical}/decision", new { decision = "reopen", note = "Looked at together", rowVersion = old });
        Assert.Equal(2, await CountAsync());

        await DecideAsync(high, "accept", "2026-12-20");
        app.Time.Now = app.Time.Now.AddDays(19);
        await app.HousekeepAsync();
        Assert.Equal(2, await CountAsync());
        app.Time.Now = app.Time.Now.AddDays(1);
        await app.HousekeepAsync();
        await app.HousekeepAsync();
        var last = (await RowsAsync(app, team))[^1];
        Assert.Equal((3, "risk.critical", "R-1 No backups"), (await CountAsync(), last.Event, last.Subject));
        Assert.Contains("\"status\":\"open\"", last.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_completed_assessment_has_the_report_only_when_chosen_and_always_redacted()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        var first = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        await CompleteAsync(team.Auditor, first);
        await app.SendWebhooksAsync();
        var body = receiver.Last.Json;
        Assert.Equal((first.Id, "Autumn check", "completed"), (body.GetProperty("assessment").GetProperty("id").GetGuid(), body.GetProperty("assessment").GetProperty("title").GetString(), body.GetProperty("assessment").GetProperty("status").GetString()));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (body.GetProperty("risk").ValueKind, body.GetProperty("report").ValueKind));

        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, includeReport: true));
        var second = await team.Auditor.AssessmentAsync();
        foreach (var item in second.Items)
        {
            await team.Auditor.PutAsync($"~/assessments/{second.Id}/items/{item.Id}", new { result = "notMet", notes = "Ask matti.example@example.com, 10.20.30.40, password=hunter2secret", rowVersion = item.RowVersion });
        }
        await CompleteAsync(team.Auditor, second);
        await app.SendWebhooksAsync();
        var report = receiver.Last.Json.GetProperty("report");
        Assert.Equal(("security-audit-report", 1, true), (report.GetProperty("format").GetString(), report.GetProperty("version").GetInt32(), report.GetProperty("redacted").GetBoolean()));
        Assert.Contains("Ask ", receiver.Last.Body, StringComparison.Ordinal);
        foreach (var hidden in new[] { "matti.example", "10.20.30.40", "hunter2secret", "@example.com" })
        {
            Assert.DoesNotContain(hidden, receiver.Last.Body, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_report_that_is_too_large_for_the_receiver_is_left_out()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, includeReport: true));
        var assessment = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        await app.InDbAsync(team.Organization, async db =>
        {
            foreach (var item in await db.Set<AssessmentItem>().Where(i => i.AssessmentId == assessment.Id).ToListAsync())
            {
                item.Notes = string.Concat(Enumerable.Repeat("ä long note ", 8000));
            }
            return await db.SaveChangesAsync();
        });
        await CompleteAsync(team.Auditor, assessment);
        await app.SendWebhooksAsync();
        Assert.Equal(JsonValueKind.Null, receiver.Last.Json.GetProperty("report").ValueKind);
        Assert.True((await HistoryAsync(team.Admin)).Single().ReportLeftOut);
    }

    [Fact]
    public async Task The_event_is_saved_only_together_with_the_change()
    {
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings("https://hooks.example.com/1"));
        await TemplateDatabase.ExecuteAsync("ALTER TABLE \"WebhookDeliveries\" ADD CONSTRAINT refuse CHECK (\"Event\" <> 'assessment.completed')", app.Database);
        var assessment = await team.Auditor.AssessmentAsync(result: ControlResult.Met);
        Assert.Equal(500, (int)(await team.Auditor.SendAsync(HttpMethod.Post, $"~/assessments/{assessment.Id}/status", new { status = "completed" })).StatusCode);
        Assert.Equal(AssessmentStatus.InProgress, (await team.Auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{assessment.Id}")).Status);
        // A change that is refused leaves no event.
        await team.Auditor.FailsAsync(400, "invalid", HttpMethod.Post, "~/risks", new { title = "x", likelihood = 5, impact = 5, ownerId = Guid.NewGuid() });
        Assert.Empty(await RowsAsync(app, team));
    }

    [Fact]
    public async Task A_failed_attempt_is_repeated_with_longer_waits_until_a_limit()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("Down", 5, 5);
        receiver.Answer = r => r.StatusCode = 503;
        var waits = new List<double>();
        for (var i = 1; i <= 7; i++)
        {
            await app.SendWebhooksAsync();
            // Not again before its time.
            await app.SendWebhooksAsync();
            Assert.Equal(i, receiver.Requests.Count);
            var row = Assert.Single(await RowsAsync(app, team));
            Assert.Equal((i, 503, "status"), (row.Attempts, row.HttpStatus, row.Error));
            if (row.NextAttemptAt is { } next)
            {
                Assert.Equal(DeliveryStatus.Pending, row.Status);
                waits.Add((next - app.Time.Now.UtcDateTime).TotalMinutes);
                app.Time.Now = next;
            }
        }
        Assert.Equal([1, 5, 30, 120, 360, 720], waits);
        var failed = Assert.Single(await RowsAsync(app, team));
        Assert.Equal((DeliveryStatus.Failed, null), (failed.Status, failed.NextAttemptAt));
        app.Time.Now = app.Time.Now.AddDays(2);
        await app.SendWebhooksAsync();
        Assert.Equal(7, receiver.Requests.Count);

        // The same event each time, but a fresh time and signature, because receivers refuse old ones.
        Assert.Single(receiver.Requests.Select(r => r.Headers["idempotency-key"]).Distinct());
        Assert.Single(receiver.Requests.Select(r => r.Body).Distinct());
        Assert.Equal(7, receiver.Requests.Select(r => r.Headers["webhook-timestamp"]).Distinct().Count());
        Assert.All(receiver.Requests, r => Assert.Equal(WebhookSignature.Sign(Secret, r.Headers["webhook-timestamp"], r.Headers["idempotency-key"], r.Headers["webhook-event"], r.Body), r.Headers["webhook-signature"]));
        Assert.Equal("webhook.delivery_failed: R-1 Down: {webhookError.status}", (await AuditAsync(app, team))[^1]);

        // By hand it can be sent again, as the same event.
        var admin = await app.SignInAsync(team.People[Role.OrgAdmin].Name, team.Organization);
        receiver.Answer = r => r.StatusCode = 200;
        await admin.PostAsync($"~/webhook/deliveries/{failed.Id}/retry");
        await app.SendWebhooksAsync();
        Assert.Equal(receiver.Requests.First().Headers["idempotency-key"], receiver.Last.Headers["idempotency-key"]);
        Assert.Equal(DeliveryStatus.Delivered, (await RowsAsync(app, team))[0].Status);
        await admin.FailsAsync(409, "status", HttpMethod.Post, $"~/webhook/deliveries/{failed.Id}/retry");
    }

    [Fact]
    public async Task The_receiver_can_ask_for_a_longer_wait()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("Busy", 5, 5);
        async Task<double> WaitAsync(string after)
        {
            receiver.Answer = r =>
            {
                r.StatusCode = 429;
                r.Headers.RetryAfter = after;
            };
            await app.SendWebhooksAsync();
            var next = (await RowsAsync(app, team))[0].NextAttemptAt!.Value;
            var wait = (next - app.Time.Now.UtcDateTime).TotalMinutes;
            app.Time.Now = next;
            return wait;
        }
        Assert.Equal(15, await WaitAsync("900"));
        Assert.Equal(5, await WaitAsync("1"));
        Assert.Equal(720, await WaitAsync("99999999"));
    }

    [Theory]
    [InlineData(400, "status")]
    [InlineData(401, "status")]
    [InlineData(404, "status")]
    [InlineData(301, "redirect")]
    [InlineData(307, "redirect")]
    public async Task A_refusal_is_final_and_a_redirect_is_not_followed(int status, string error)
    {
        await using var elsewhere = await Receiver.StartAsync();
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("Refused", 5, 5);
        receiver.Answer = r =>
        {
            r.StatusCode = status;
            r.Headers.Location = elsewhere.Url;
        };
        await app.SendWebhooksAsync();
        var row = Assert.Single(await RowsAsync(app, team));
        Assert.Equal((DeliveryStatus.Failed, 1, status, error), (row.Status, row.Attempts, row.HttpStatus, row.Error));
        Assert.Single(receiver.Requests);
        Assert.Equal(0, elsewhere.Connections);
    }

    [Fact]
    public async Task A_name_that_leads_to_a_private_address_gets_no_connection()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync("");
        var team = await app.TeamAsync();
        // Nothing is wrong in the address itself. Only its resolution tells where it leads.
        await team.Admin.PutAsync("~/webhook", Settings($"https://localhost:{receiver.Port}/hooks/1"));
        await team.Auditor.RiskAsync("Inside", 5, 5);
        await app.SendWebhooksAsync();
        var row = Assert.Single(await RowsAsync(app, team));
        Assert.Equal((DeliveryStatus.Failed, 1, null, "blocked"), (row.Status, row.Attempts, row.HttpStatus, row.Error));
        Assert.Equal(0, receiver.Connections);
        Assert.Equal("blocked", (await team.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test")).Error);
        Assert.Equal(0, receiver.Connections);
    }

    [Fact]
    public async Task An_address_that_the_server_no_longer_allows_is_not_used()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync("");
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings("https://hooks.example.com/1"));
        await app.InDbAsync(team.Organization, db => db.Webhooks.ExecuteUpdateAsync(w => w.SetProperty(x => x.Url, receiver.Url)));
        Assert.Equal("blocked", (await team.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test")).Error);
        Assert.Equal(0, receiver.Connections);
    }

    [Fact]
    public async Task The_certificate_is_checked_for_allowed_hosts_too()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var made = new CertificateRequest("CN=127.0.0.1", key, HashAlgorithmName.SHA256).CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        using var certificate = X509CertificateLoader.LoadPkcs12(made.Export(X509ContentType.Pkcs12), null);
        await using var receiver = await Receiver.StartAsync(certificate);
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings($"https://127.0.0.1:{receiver.Port}/hooks/1"));
        Assert.Equal("tls", (await team.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test")).Error);
        Assert.Empty(receiver.Requests);
    }

    [Fact]
    public async Task A_test_is_sent_at_once_also_when_the_webhook_is_off()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.FailsAsync(404, "not_found", HttpMethod.Post, "~/webhook/test");
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, enabled: false));
        var sent = await team.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test");
        Assert.Equal((DeliveryStatus.Delivered, 202, 1), (sent.Status, sent.HttpStatus, sent.Attempts));
        Assert.Equal("webhook.test", receiver.Last.Headers["webhook-event"]);
        Assert.Equal(JsonValueKind.Null, receiver.Last.Json.GetProperty("report").ValueKind);

        // A failed test is not repeated: the administrator sees the reason and tries again.
        receiver.Answer = r => r.StatusCode = 500;
        var failed = await team.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test");
        Assert.Equal((DeliveryStatus.Failed, 500, "status"), (failed.Status, failed.HttpStatus, failed.Error));
        app.Time.Now = app.Time.Now.AddMinutes(5);
        await app.SendWebhooksAsync();
        Assert.Equal(2, receiver.Requests.Count);
        await team.Admin.FailsAsync(409, "status", HttpMethod.Post, $"~/webhook/deliveries/{failed.Id}/retry");
    }

    [Fact]
    public async Task The_secret_is_shown_once_and_kept_encrypted()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Put, "~/webhook", Settings(receiver.Url, secret: "too short"));
        async Task<string?> ChangeAsync(HttpMethod method, string path, object body)
        {
            var response = await team.Admin.SendAsync(method, path, body);
            Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("secret").GetString();
        }
        var made = (await ChangeAsync(HttpMethod.Put, "~/webhook", Settings(receiver.Url, secret: null)))!;
        Assert.True(WebhookSignature.IsSecret(made));
        // Changing the other settings tells nothing and leaves the secret as it is.
        Assert.Null(await ChangeAsync(HttpMethod.Put, "~/webhook", Settings(receiver.Url, secret: Secret)));
        async Task SignedWithAsync(string secret)
        {
            await team.Admin.PostAsync("~/webhook/test");
            var r = receiver.Last;
            Assert.Equal(WebhookSignature.Sign(secret, r.Headers["webhook-timestamp"], r.Headers["idempotency-key"], r.Headers["webhook-event"], r.Body), r.Headers["webhook-signature"]);
        }
        await SignedWithAsync(made);
        Assert.Null(await ChangeAsync(HttpMethod.Post, "~/webhook/secret", new { secret = Secret }));
        await SignedWithAsync(Secret);
        var another = (await ChangeAsync(HttpMethod.Post, "~/webhook/secret", new { }))!;
        await SignedWithAsync(another);

        var pages = (await team.Admin.GetAsync<JsonElement>("~/webhook")).GetRawText() + (await team.Admin.GetAsync<JsonElement>("~/webhook/deliveries")).GetRawText() + (await team.Admin.GetAsync<JsonElement>("~/audit")).GetRawText();
        var stored = await app.InDbAsync(team.Organization, db => db.Webhooks.Select(w => w.Secret).SingleAsync());
        Assert.All(new[] { made, Secret, another }, secret => Assert.DoesNotContain(secret, pages + stored, StringComparison.Ordinal));
        var log = await AuditAsync(app, team);
        Assert.Equal(["webhook.created: Webhook: 127.0.0.1, {webhookState.on}", "webhook.changed: Webhook: 127.0.0.1, {webhookState.on}", "webhook.tested: Webhook: 127.0.0.1", "webhook.secret_changed: Webhook: 127.0.0.1"], log.Take(4));
        // The path of an address can have a key in it.
        Assert.DoesNotContain(log, line => line.Contains("/hooks", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_secret_of_one_organisation_does_not_open_in_another()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await ours.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await theirs.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        var stored = await app.InDbAsync(theirs.Organization, db => db.Webhooks.Select(w => w.Secret).SingleAsync());
        await app.InDbAsync(ours.Organization, db => db.Webhooks.ExecuteUpdateAsync(w => w.SetProperty(x => x.Secret, stored)));
        Assert.Equal("secret", (await ours.Admin.PostAsync<WebhookEndpoints.DeliveryRow>("~/webhook/test")).Error);
        Assert.Empty(receiver.Requests);
    }

    [Fact]
    public async Task Events_go_only_to_the_webhook_of_their_own_organisation()
    {
        await using var our = await Receiver.StartAsync();
        await using var their = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await ours.Admin.PutAsync("~/webhook", Settings(our.Url));
        await theirs.Admin.PutAsync("~/webhook", Settings(their.Url));
        our.Answer = r => r.StatusCode = 500;
        for (var i = 1; i <= 3; i++)
        {
            await ours.Auditor.RiskAsync($"Our {i}", 5, 5);
            await theirs.Auditor.RiskAsync($"Their {i}", 5, 5);
        }
        await app.SendWebhooksAsync();
        // A server that does not answer is asked once in a round, and it does not hold up the others.
        Assert.Contains("Our 1", Assert.Single(our.Requests).Body, StringComparison.Ordinal);
        Assert.Equal(["Their 1", "Their 2", "Their 3"], their.Requests.Select(r => r.Json.GetProperty("risk").GetProperty("title").GetString()));
        Assert.All(their.Requests, r => Assert.Equal(theirs.Organization, r.Json.GetProperty("organization").GetProperty("id").GetGuid()));

        // Deleting the organisation removes its webhook and events.
        await theirs.Platform.DeleteAsync($"platform/organizations/{theirs.Organization}?confirm=TheirCompany");
        Assert.Equal((1, 3), await app.InDbAsync(null, async db => (await db.Webhooks.IgnoreQueryFilters().CountAsync(), await db.WebhookDeliveries.IgnoreQueryFilters().CountAsync())));
    }

    private static object Named(string name, string url, bool assessmentCompleted = false, bool riskCritical = false, bool includeReport = false, string? secret = null) =>
        new { name, url, enabled = true, assessmentCompleted, riskCritical, includeReport, secret };

    private static Task<List<WebhookEndpoints.WebhookRow>> ListAsync(Browser admin) => admin.GetAsync<List<WebhookEndpoints.WebhookRow>>("~/webhooks");

    [Fact]
    public async Task Each_webhook_gets_its_own_events_with_its_own_secret()
    {
        await using var workflows = await Receiver.StartAsync();
        await using var alarms = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        var first = await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", Named("Assessments", workflows.Url, assessmentCompleted: true, includeReport: true, secret: Secret));
        var second = await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", Named("Alarms", alarms.Url, assessmentCompleted: true, riskCritical: true));
        Assert.Null(first.Secret);
        Assert.Equal(["Assessments", "Alarms"], (await ListAsync(team.Admin)).Select(w => w.Name));

        await team.Auditor.RiskAsync("No backups", 5, 5);
        await app.SendWebhooksAsync();
        Assert.Empty(workflows.Requests);
        Assert.Equal("risk.critical", Assert.Single(alarms.Requests).Headers["webhook-event"]);
        await CompleteAsync(team.Auditor, await team.Auditor.AssessmentAsync(result: ControlResult.Met));
        await app.SendWebhooksAsync();

        // The report goes only to the one that asked for it, and each event has an id and a signature of its own.
        Assert.Equal((JsonValueKind.Object, JsonValueKind.Null), (workflows.Last.Json.GetProperty("report").ValueKind, alarms.Last.Json.GetProperty("report").ValueKind));
        Assert.NotEqual(workflows.Last.Headers["idempotency-key"], alarms.Last.Headers["idempotency-key"]);
        foreach (var (request, secret) in new[] { (workflows.Last, Secret), (alarms.Last, second.Secret!) })
        {
            Assert.Equal(WebhookSignature.Sign(secret, request.Headers["webhook-timestamp"], request.Headers["idempotency-key"], request.Headers["webhook-event"], request.Body), request.Headers["webhook-signature"]);
        }
        var history = await team.Admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>($"~/webhooks/{second.Id}/deliveries");
        Assert.Equal(["assessment.completed", "risk.critical"], history.Items.Select(d => d.Event));
        Assert.Single(await HistoryAsync(team.Admin));

        // Another secret, a test and a deletion touch only the one that was named.
        await team.Admin.PostAsync($"~/webhooks/{second.Id}/secret", new { secret = Secret });
        await team.Admin.PostAsync($"~/webhooks/{second.Id}/test");
        Assert.Equal(("webhook.test", 1, 3), (alarms.Last.Headers["webhook-event"], workflows.Requests.Count, alarms.Requests.Count));
        await team.Admin.DeleteAsync($"~/webhooks/{second.Id}");
        Assert.Equal("Assessments", Assert.Single(await ListAsync(team.Admin)).Name);
        Assert.Single(await RowsAsync(app, team));
        await team.Admin.FailsAsync(404, "not_found", HttpMethod.Get, $"~/webhooks/{second.Id}/deliveries");
    }

    [Fact]
    public async Task The_address_for_one_webhook_is_the_oldest_of_them()
    {
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings("https://one.example.com/1", riskCritical: false, includeReport: true));
        Assert.Equal("Webhook", Assert.Single(await ListAsync(team.Admin)).Name);
        app.Time.Now = app.Time.Now.AddMinutes(1);
        var second = (await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", Named("Alarms", "https://two.example.com/2", riskCritical: true))).Id;
        await team.Auditor.RiskAsync("No backups", 5, 5);

        Assert.Equal("https://one.example.com/1", (await team.Admin.GetAsync<WebhookEndpoints.WebhookView>("~/webhook")).Url);
        Assert.Empty(await HistoryAsync(team.Admin));
        await team.Admin.PutAsync("~/webhook", Settings("https://three.example.com/3", riskCritical: false));
        var all = await ListAsync(team.Admin);
        Assert.Equal([("Webhook", "https://three.example.com/3", false), ("Alarms", "https://two.example.com/2", true)], all.Select(w => (w.Name, w.Url, w.RiskCritical)));
        var delivery = (await team.Admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>($"~/webhooks/{second}/deliveries")).Items.Single().Id;
        await team.Admin.FailsAsync(404, "not_found", HttpMethod.Post, $"~/webhook/deliveries/{delivery}/retry");

        await team.Admin.PutAsync($"~/webhooks/{second}", Named("Critical risks", "https://two.example.com/2", riskCritical: true));
        await team.Admin.DeleteAsync("~/webhook");
        Assert.Equal("Critical risks", Assert.Single(await ListAsync(team.Admin)).Name);
    }

    [Fact]
    public async Task An_organisation_has_at_most_five_webhooks()
    {
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Post, "~/webhooks", Named("", "https://hooks.example.com/1", riskCritical: true));
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Post, "~/webhooks", Named("Nothing to send", "https://hooks.example.com/1"));
        await team.Admin.FailsAsync(400, "invalid", HttpMethod.Post, "~/webhooks", Named("Inside", "https://192.168.7.7/1", riskCritical: true));
        // All at once, so that the limit holds also for those who press at the same time.
        var answers = await Task.WhenAll(Enumerable.Range(1, 8).Select(i => team.Admin.SendAsync(HttpMethod.Post, "~/webhooks", Named($"Number {i}", $"https://hooks.example.com/{i}", riskCritical: true))));
        Assert.Equal((5, 3), (answers.Count(a => a.IsSuccessStatusCode), answers.Count(a => (int)a.StatusCode == 409)));
        await team.Admin.FailsAsync(409, "webhook_limit", HttpMethod.Post, "~/webhooks", Named("One more", "https://hooks.example.com/9", riskCritical: true));
        await team.Admin.PutAsync("~/webhook", Settings("https://hooks.example.com/10"));
        Assert.Equal(5, (await ListAsync(team.Admin)).Count);
    }

    [Fact]
    public async Task Failed_events_are_counted_for_a_week_and_found_with_a_filter()
    {
        await using var broken = await Receiver.StartAsync();
        await using var working = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        var first = (await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", Named("Broken", broken.Url, riskCritical: true))).Id;
        var second = (await team.Admin.PostAsync<WebhookEndpoints.NewWebhook>("~/webhooks", Named("Working", working.Url, riskCritical: true))).Id;
        broken.Answer = r => r.StatusCode = 400;
        foreach (var title in new[] { "One", "Two", "Three" })
        {
            await team.Auditor.RiskAsync(title, 5, 5);
        }
        // One that refuses does not hold up the other.
        await app.SendWebhooksAsync();
        Assert.Equal((1, 3), (broken.Requests.Count, working.Requests.Count));
        await app.SendWebhooksAsync();
        // A failed test was seen by the one who made it.
        await team.Admin.PostAsync($"~/webhooks/{first}/test");
        Assert.Equal([2, 0], (await ListAsync(team.Admin)).Select(w => w.FailedLately));

        async Task<int> CountAsync(Guid webhook, string status) => (await team.Admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>($"~/webhooks/{webhook}/deliveries?status={status}")).Total;
        Assert.Equal((3, 1, 0), (await CountAsync(first, "failed"), await CountAsync(first, "pending"), await CountAsync(first, "delivered")));
        Assert.Equal((0, 3), (await CountAsync(second, "failed"), await CountAsync(second, "delivered")));
        Assert.Equal(1, (await team.Admin.GetAsync<Paged<WebhookEndpoints.DeliveryRow>>("~/webhook/deliveries?status=pending")).Total);

        app.Time.Now = app.Time.Now.AddDays(8);
        Assert.Equal([0, 0], (await ListAsync(await app.SignInAsync(team.People[Role.OrgAdmin].Name, team.Organization))).Select(w => w.FailedLately));
    }

    [Fact]
    public async Task Several_servers_send_an_event_once_and_an_interrupted_attempt_continues()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("One", 5, 5);
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => app.SendWebhooksAsync()));
        Assert.Single(receiver.Requests);

        // As if the server had stopped in the middle of the attempt.
        await team.Auditor.RiskAsync("Two", 5, 5);
        var until = app.Time.Now.UtcDateTime + WebhookSender.Lease;
        await app.InDbAsync(team.Organization, db => db.WebhookDeliveries.Where(d => d.Status == DeliveryStatus.Pending).ExecuteUpdateAsync(d => d.SetProperty(x => x.Attempts, 1).SetProperty(x => x.NextAttemptAt, until)));
        await app.SendWebhooksAsync();
        Assert.Single(receiver.Requests);
        app.Time.Now = until;
        await app.SendWebhooksAsync();
        Assert.Equal((2, "2"), (receiver.Requests.Count, receiver.Last.Headers["webhook-attempt"]));
    }

    [Fact]
    public async Task Turning_off_or_deleting_stops_the_waiting_events()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("Waiting", 5, 5);
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url, enabled: false));
        await app.SendWebhooksAsync();
        var row = Assert.Single(await HistoryAsync(team.Admin));
        Assert.Equal((DeliveryStatus.Failed, "off"), (row.Status, row.Error));
        await team.Admin.FailsAsync(409, "webhook_off", HttpMethod.Post, $"~/webhook/deliveries/{row.Id}/retry");

        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Admin.PostAsync($"~/webhook/deliveries/{row.Id}/retry");
        await team.Admin.DeleteAsync("~/webhook");
        await app.SendWebhooksAsync();
        Assert.Empty(await RowsAsync(app, team));
        Assert.Equal(0, receiver.Connections);
        Assert.Null((await team.Admin.GetAsync<WebhookEndpoints.WebhookView>("~/webhook")).SecretCreatedAt);
    }

    [Fact]
    public async Task Old_history_is_removed_but_not_what_still_waits()
    {
        await using var receiver = await Receiver.StartAsync();
        await using var app = await StartAsync();
        var team = await app.TeamAsync();
        await team.Admin.PutAsync("~/webhook", Settings(receiver.Url));
        await team.Auditor.RiskAsync("Sent", 5, 5);
        await app.SendWebhooksAsync();
        await team.Auditor.RiskAsync("Waits", 5, 5);
        app.Time.Now = app.Time.Now.AddDays(29);
        await app.HousekeepAsync();
        Assert.Equal(2, (await RowsAsync(app, team)).Count);
        app.Time.Now = app.Time.Now.AddDays(2);
        await app.HousekeepAsync();
        Assert.Equal("R-2 Waits", Assert.Single(await RowsAsync(app, team)).Subject);
    }
}
