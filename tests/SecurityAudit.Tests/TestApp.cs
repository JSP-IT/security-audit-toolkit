using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Jobs;
using SecurityAudit.Webhooks;

[assembly: AssemblyFixture(typeof(SecurityAudit.Tests.TemplateDatabase))]

namespace SecurityAudit.Tests;

/// <summary>Migrates one database once. Every test copies it, which is much faster than migrating again.</summary>
public sealed class TemplateDatabase : IAsyncLifetime
{
    /// <summary>The tests need a PostgreSQL server where they may create databases: see CONTRIBUTING.md.</summary>
    public static string Server { get; } = Environment.GetEnvironmentVariable("SAT_TEST_POSTGRES") ?? "Host=127.0.0.1;Port=8515;Username=postgres;Password=test";
    public static string Name { get; } = $"sat_template_{Guid.NewGuid():N}";

    public async ValueTask InitializeAsync()
    {
        await ExecuteAsync($"CREATE DATABASE {Name}");
        await using (var db = Context(Name))
        {
            await db.Database.MigrateAsync();
        }
        NpgsqlConnection.ClearAllPools();
    }

    public async ValueTask DisposeAsync() => await ExecuteAsync($"DROP DATABASE IF EXISTS {Name} WITH (FORCE)");

    public static async Task<string> CopyAsync()
    {
        var name = $"sat_test_{Guid.NewGuid():N}";
        await ExecuteAsync($"CREATE DATABASE {name} TEMPLATE {Name}");
        return name;
    }

    public static async Task ExecuteAsync(string sql, string database = "postgres")
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(Server) { Database = database, Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public static AuditDb Context(string database, Tenant? tenant = null) => new(new DbContextOptionsBuilder<AuditDb>()
        .UseNpgsql(new NpgsqlConnectionStringBuilder(Server) { Database = database, Pooling = false }.ConnectionString).Options, tenant ?? new Tenant());
}

public sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;
    public override DateTimeOffset GetUtcNow() => Now;
    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>The whole application on a database and a data folder of its own, on 1 December 2026.</summary>
public sealed class TestApp : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "correct horse battery";
    public const string SetupCode = "setup-code-for-tests";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
    private static readonly Lazy<string> Hash = new(() => Secrets.HashPassword(new User { Email = "x", Name = "x" }, Password));
    private string database = "";

    public Dictionary<string, string> Settings { get; } = [];
    public ManualTime Time { get; } = new(new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero));
    public string DataPath { get; } = Path.Combine(Path.GetTempPath(), $"sat-{Guid.NewGuid():N}");
    public string Database => database;
    /// <summary>Answers instead of the single sign-on provider.</summary>
    public HttpMessageHandler? Provider { get; init; }

    public async ValueTask InitializeAsync() => database = await TemplateDatabase.CopyAsync();

    public static async Task<TestApp> StartAsync(params (string Key, string Value)[] settings)
    {
        var app = new TestApp();
        await app.InitializeAsync();
        foreach (var (key, value) in settings)
        {
            app.Settings[key] = value;
        }
        return app;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var server = new NpgsqlConnectionStringBuilder(TemplateDatabase.Server);
        builder.UseEnvironment("Production");
        foreach (var (key, value) in new Dictionary<string, string>
        {
            ["DB_HOST"] = server.Host!,
            ["DB_PORT"] = $"{server.Port}",
            ["DB_USER"] = server.Username!,
            ["DB_PASSWORD"] = server.Password!,
            ["DB_NAME"] = database,
            ["DB_POOL_SIZE"] = "10",
            ["DATA_PATH"] = DataPath,
            ["SETUP_CODE"] = SetupCode,
            ["SIGN_INS_PER_MINUTE"] = "10000",
            ["Logging:LogLevel:Default"] = "Error",
        }.Concat(Settings))
        {
            builder.UseSetting(key, value);
        }
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Time);
            if (Provider is { } provider)
            {
                services.Configure<OpenIdConnectOptions>(SingleSignOn.SchemeName, oidc => oidc.BackchannelHttpHandler = provider);
            }
            // The tests start the jobs themselves.
            foreach (var job in services.Where(s => s.ServiceType == typeof(IHostedService) && s.ImplementationFactory is not null).ToList())
            {
                services.Remove(job);
            }
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await TemplateDatabase.ExecuteAsync($"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        if (Directory.Exists(DataPath))
        {
            Directory.Delete(DataPath, recursive: true);
        }
    }

    public Task HousekeepAsync() => Services.GetRequiredService<HousekeepingService>().RunAsync(CancellationToken.None);
    public Task SendWebhooksAsync() => Services.GetRequiredService<WebhookService>().RunAsync(CancellationToken.None);

    /// <summary>Works on the database directly, inside an organisation or outside all of them.</summary>
    public async Task<T> InDbAsync<T>(Guid? organization, Func<AuditDb, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        if (organization is { } id)
        {
            scope.ServiceProvider.GetRequiredService<Tenant>().Enter(id, Role.OrgAdmin);
        }
        return await work(scope.ServiceProvider.GetRequiredService<AuditDb>());
    }

    public Browser Anonymous() => new(CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false }));

    public async Task<User> UserAsync(string name, bool platformAdmin = false) => await InDbAsync(null, async db =>
    {
        var user = new User { Name = name, Email = $"{name.ToLowerInvariant()}@example.com", PasswordHash = Hash.Value, IsPlatformAdmin = platformAdmin, CreatedAt = Time.Now.UtcDateTime };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return user;
    });

    public async Task<Browser> SignInAsync(string name, Guid? organization = null)
    {
        var browser = Anonymous();
        await browser.PostAsync("sign-in", new { email = $"{name.ToLowerInvariant()}@example.com", password = Password });
        browser.Organization = organization;
        return browser;
    }

    /// <summary>An organisation with one person of each role, whose names start with the prefix.</summary>
    public async Task<Team> TeamAsync(string prefix = "", string language = "en")
    {
        var root = await UserAsync(prefix + "Root", platformAdmin: true);
        var platform = await SignInAsync(root.Name);
        var organization = (await platform.PostAsync<Created>("platform/organizations", new { name = $"{prefix}Company", language })).Id;
        var people = new Dictionary<Role, User>();
        foreach (var role in Enum.GetValues<Role>())
        {
            people[role] = await UserAsync(prefix + role);
            await platform.PostAsync($"platform/organizations/{organization}/members", new { userId = people[role].Id, role });
        }
        return new Team(organization, people, platform, await SignInAsync(prefix + Role.OrgAdmin, organization), await SignInAsync(prefix + Role.Auditor, organization),
            await SignInAsync(prefix + Role.Contributor, organization), await SignInAsync(prefix + Role.Viewer, organization));
    }
}

public sealed record Team(Guid Organization, Dictionary<Role, User> People, Browser Platform, Browser Admin, Browser Auditor, Browser Contributor, Browser Viewer)
{
    public Browser Of(Role role) => role switch { Role.OrgAdmin => Admin, Role.Auditor => Auditor, Role.Contributor => Contributor, _ => Viewer };
}

/// <summary>A signed-in client. Paths that start with ~ are inside its organisation.</summary>
public sealed class Browser(HttpClient client)
{
    public Guid? Organization { get; set; }
    public HttpClient Client => client;

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, object? body = null, bool header = true)
    {
        using var request = new HttpRequestMessage(method, "/api/v1/" + (path.StartsWith('~') ? $"organizations/{Organization}{path[1..]}" : path));
        if (header)
        {
            request.Headers.Add("X-Requested-With", "security-audit-toolkit");
        }
        request.Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body, options: TestApp.Json));
        return await client.SendAsync(request);
    }

    public async Task<T> GetAsync<T>(string path) => await ReadAsync<T>(await SendAsync(HttpMethod.Get, path));
    public async Task<T> PostAsync<T>(string path, object? body = null) => await ReadAsync<T>(await SendAsync(HttpMethod.Post, path, body));
    public async Task PostAsync(string path, object? body = null) => await OkAsync(await SendAsync(HttpMethod.Post, path, body));
    public async Task PutAsync(string path, object? body) => await OkAsync(await SendAsync(HttpMethod.Put, path, body));
    public async Task DeleteAsync(string path) => await OkAsync(await SendAsync(HttpMethod.Delete, path));

    /// <summary>The request must fail with this status and code.</summary>
    public async Task FailsAsync(int status, string code, HttpMethod method, string path, object? body = null)
    {
        var response = await SendAsync(method, path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True((int)response.StatusCode == status, $"{method} {path}: {(int)response.StatusCode} {text}");
        Assert.Equal(code, JsonDocument.Parse(text).RootElement.GetProperty("code").GetString());
    }

    public static MultipartFormDataContent File(string name, byte[] content, params (string Name, string Value)[] fields)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(content) { Headers = { ContentType = new MediaTypeHeaderValue("application/octet-stream") } }, "file", name } };
        foreach (var (field, value) in fields)
        {
            form.Add(new StringContent(value), field);
        }
        return form;
    }

    public static MultipartFormDataContent File(string name, string content, params (string Name, string Value)[] fields) => File(name, Encoding.UTF8.GetBytes(content), fields);

    private static async Task OkAsync(HttpResponseMessage response) =>
        Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        await OkAsync(response);
        return (await response.Content.ReadFromJsonAsync<T>(TestApp.Json))!;
    }
}

public static class Samples
{
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "examples");
    public static byte[] Import(string name) => File.ReadAllBytes(Path.Combine(Folder, "imports", name));
    public static HttpStatusCode Status(this Task<HttpResponseMessage> response) => response.Result.StatusCode;

    public static async Task<AssessmentEndpoints.AssessmentView> AssessmentAsync(this Browser auditor, string template = "Quick check", ControlResult? result = null)
    {
        var templates = await auditor.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates");
        var id = (await auditor.PostAsync<Created>("~/assessments", new { title = "Autumn check", templateId = templates.Single(t => t.Name == template).Id, dueOn = "2026-12-20" })).Id;
        var view = await auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{id}");
        foreach (var item in result is null ? [] : view.Items)
        {
            await auditor.PutAsync($"~/assessments/{id}/items/{item.Id}", new { result, notes = "Seen", rowVersion = item.RowVersion });
        }
        return await auditor.GetAsync<AssessmentEndpoints.AssessmentView>($"~/assessments/{id}");
    }

    public static async Task<RiskEndpoints.RiskView> RiskAsync(this Browser person, string title = "A risk", int likelihood = 3, int impact = 4, Guid? owner = null)
    {
        var id = (await person.PostAsync<Created>("~/risks", new { title, likelihood, impact, ownerId = owner })).Id;
        return await person.GetAsync<RiskEndpoints.RiskView>($"~/risks/{id}");
    }

    public static async Task<Guid> EvidenceAsync(this Browser person, string text = "evidence", string name = "note.txt", params (string, string)[] fields) =>
        (await person.PostAsync<Created>("~/evidence", Browser.File(name, text, fields))).Id;
}
