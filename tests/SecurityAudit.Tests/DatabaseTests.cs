using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace SecurityAudit.Tests;

public sealed class DatabaseTests
{
    [Fact]
    public async Task Migrations_build_the_model_from_nothing_and_can_be_undone()
    {
        var name = $"sat_migrate_{Guid.NewGuid():N}";
        await TemplateDatabase.ExecuteAsync($"CREATE DATABASE {name}");
        try
        {
            await using var db = TemplateDatabase.Context(name);
            Assert.False(db.Database.HasPendingModelChanges());
            await db.Database.MigrateAsync();
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());
            await db.Database.MigrateAsync();
            Assert.Equal(0, await db.Organizations.CountAsync());
            await db.GetService<IMigrator>().MigrateAsync("0");
            Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'").SingleAsync());
            await db.Database.MigrateAsync();
        }
        finally
        {
            await TemplateDatabase.ExecuteAsync($"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Fact]
    public async Task The_webhook_of_an_older_version_gets_a_name_and_stays_alone_when_going_back()
    {
        var name = $"sat_migrate_{Guid.NewGuid():N}";
        await TemplateDatabase.ExecuteAsync($"CREATE DATABASE {name}");
        try
        {
            await using var db = TemplateDatabase.Context(name);
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("SingleSignOn");
            static string Insert(string columns, string values, string id) =>
                $"""INSERT INTO "Webhooks" ("Id", "OrganizationId", {columns} "Url", "Secret", "SecretCreatedAt", "Enabled", "AssessmentCompleted", "RiskCritical", "IncludeReport") SELECT '{id}', "Id", {values} 'https://hooks.example.com/1', 'x', now(), true, true, false, true FROM "Organizations";""";
            await TemplateDatabase.ExecuteAsync("""INSERT INTO "Organizations" ("Id", "Name", "Language", "CreatedAt", "Settings", "NextRiskNumber") VALUES (gen_random_uuid(), 'Company', 'en', now(), '{}', 1);""" + Insert("", "", "019ad8f0-1111-7000-8000-000000000001"), name);
            await migrator.MigrateAsync();
            Assert.Equal(("Webhook", "https://hooks.example.com/1", true), await db.Webhooks.IgnoreQueryFilters().Select(w => new ValueTuple<string, string, bool>(w.Name, w.Url, w.IncludeReport)).SingleAsync());

            await TemplateDatabase.ExecuteAsync(Insert("\"Name\",", "'Second',", "019ad8f0-1111-7000-8000-000000000002"), name);
            await migrator.MigrateAsync("SingleSignOn");
            Assert.Equal("019ad8f0-1111-7000-8000-000000000001", await db.Database.SqlQueryRaw<string>("SELECT \"Id\"::text AS \"Value\" FROM \"Webhooks\"").SingleAsync());
        }
        finally
        {
            await TemplateDatabase.ExecuteAsync($"DROP DATABASE IF EXISTS {name} WITH (FORCE)");
        }
    }

    [Theory]
    [InlineData("UPDATE \"AuditEvents\" SET \"Actor\" = 'someone else'")]
    [InlineData("DELETE FROM \"AuditEvents\"")]
    [InlineData("TRUNCATE \"AuditEvents\"")]
    public async Task The_database_refuses_changes_to_the_audit_log(string sql)
    {
        await using var app = await TestApp.StartAsync();
        await app.TeamAsync();
        Assert.Contains("cannot be changed", (await Assert.ThrowsAsync<PostgresException>(() => TemplateDatabase.ExecuteAsync(sql, app.Database))).MessageText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "Example Engineering Ltd")]
    [InlineData("fi", "Esimerkki Suunnittelu Oy")]
    public async Task Demonstration_data_works_in_both_languages_and_is_added_once(string language, string name)
    {
        await using var app = await TestApp.StartAsync(("DEMO_DATA", language));
        var browser = app.Anonymous();
        await browser.PostAsync("sign-in", new { email = "admin@example.com", password = SecurityAudit.Seed.DemoData.Password });
        var me = await browser.GetAsync<JsonElement>("me");
        Assert.Equal(name, me.GetProperty("organizations")[0].GetProperty("name").GetString());
        browser.Organization = me.GetProperty("organizations")[0].GetProperty("id").GetGuid();
        var dashboard = await browser.GetAsync<JsonElement>("~/dashboard");
        Assert.Equal(3, dashboard.GetProperty("scores").GetArrayLength());
        await using var second = app.WithWebHostBuilder(_ => { });
        using var client = second.CreateClient();
        Assert.Equal(2, await app.InDbAsync(null, db => db.Organizations.CountAsync()));
    }

    [Fact]
    public async Task The_published_api_description_is_up_to_date()
    {
        await using var app = await TestApp.StartAsync();
        var served = JsonNode.Parse(await app.Anonymous().Client.GetStringAsync("/openapi/v1.json"))!;
        var file = Path.Combine(Samples.Folder, "..", "openapi.json");
        if (Environment.GetEnvironmentVariable("UPDATE_OPENAPI") is { Length: > 0 } target)
        {
            await File.WriteAllTextAsync(target, served.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
            return;
        }
        Assert.True(JsonNode.DeepEquals(served, JsonNode.Parse(await File.ReadAllTextAsync(file))), "docs/openapi.json is old. See CONTRIBUTING.md for how to write it again.");
    }

    [Fact]
    public async Task Unknown_addresses_of_the_api_are_not_the_web_page()
    {
        await using var app = await TestApp.StartAsync();
        await app.Anonymous().FailsAsync(404, "not_found", HttpMethod.Get, "nothing/here");
    }

    [Fact]
    public async Task An_unexpected_error_is_logged_with_its_place_and_without_the_values()
    {
        await using var app = await TestApp.StartAsync();
        var log = new LogLines();
        await using var logged = app.WithWebHostBuilder(host => host.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(log)));
        using var client = logged.CreateClient();
        Assert.True((await client.GetAsync(new Uri("/api/v1/info", UriKind.Relative))).IsSuccessStatusCode);
        await TemplateDatabase.ExecuteAsync("ALTER TABLE \"Users\" RENAME TO \"Hidden\"", app.Database);

        Assert.Equal(500, (int)(await client.GetAsync(new Uri("/api/v1/info?secret=value", UriKind.Relative))).StatusCode);

        var line = Assert.Single(log.Lines, l => l.StartsWith("Unhandled", StringComparison.Ordinal));
        Assert.StartsWith("Unhandled PostgresException in GET /api/v1/info", line, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", line, StringComparison.Ordinal);
    }

    private sealed class LogLines : ILoggerProvider, ILogger
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = [];
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue(formatter(state, exception));
        public void Dispose() { }
    }
}
