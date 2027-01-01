using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using SecurityAudit;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Files;
using SecurityAudit.Imports;
using SecurityAudit.Jobs;
using SecurityAudit.Reports;
using SecurityAudit.Seed;
using SecurityAudit.Webhooks;

if (args is ["--health-check"])
{
    // The image has no shell and no curl, so the application asks itself.
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    var port = Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';')[0] ?? "8080";
    try
    {
        return (await client.GetAsync(new Uri($"http://127.0.0.1:{port}/health"))).IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception error) when (error is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);
var settings = AppSettings.Read(builder.Configuration);
Directory.CreateDirectory(Path.Combine(settings.DataPath, "files"));

builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.AddServerHeader = false;
    kestrel.Limits.MaxRequestBodySize = settings.MaxUploadBytes + (1024 * 1024);
});
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(form => form.MultipartBodyLengthLimit = settings.MaxUploadBytes + (1024 * 1024));
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<AuditDb>(db => db.UseNpgsql(settings.ConnectionString));
builder.Services.AddDataProtection().SetApplicationName("security-audit-toolkit").PersistKeysToFileSystem(Directory.CreateDirectory(Path.Combine(settings.DataPath, "keys")));
builder.Services.AddScoped<Tenant>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AuditLog>();
builder.Services.AddScoped<ImportService>();
builder.Services.AddScoped<ReportBuilder>();
builder.Services.AddScoped<Housekeeping>();
builder.Services.AddScoped<DemoData>();
builder.Services.AddSingleton<FileStore>();
builder.Services.AddSingleton<SetupGate>();
foreach (var adapter in new IImportAdapter[] { new ConfigurationBaselineAdapter(), new DataRetentionAdapter(), new RestoreEvidenceAdapter(), new SbomReleaseDiffAdapter(), new DocumentPrivacyAdapter(), new RedactionAdapter(), new AssetInventoryAdapter(), new FindingsAdapter() })
{
    builder.Services.AddSingleton(adapter);
}
builder.Services.AddSingleton<ImportReader>();
builder.Services.AddSingleton<HousekeepingService>();
builder.Services.AddHostedService(services => services.GetRequiredService<HousekeepingService>());
builder.Services.AddScoped<WebhookOutbox>();
builder.Services.AddScoped<WebhookSender>();
builder.Services.AddSingleton<OutboundGate>();
builder.Services.AddSingleton<WebhookService>();
builder.Services.AddHostedService(services => services.GetRequiredService<WebhookService>());

var authentication = builder.Services.AddAuthentication(SessionHandler.SchemeName).AddScheme<AuthenticationSchemeOptions, SessionHandler>(SessionHandler.SchemeName, null);
builder.Services.AddScoped<SsoAccounts>();
if (settings.Sso is { } sso)
{
    authentication.AddSingleSignOn(sso, settings.RequireHttps);
}
// Closed by default: an endpoint without its own rule needs a session.
builder.Services.AddAuthorizationBuilder().SetFallbackPolicy(new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ErrorHandler>();
// Without this a request that cannot be read gets an empty reply outside development.
builder.Services.Configure<RouteHandlerOptions>(routes => routes.ThrowOnBadRequest = true);
builder.Services.AddHealthChecks().AddCheck<DatabaseCheck>("database");
builder.Services.ConfigureHttpJsonOptions(json =>
{
    json.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    json.SerializerOptions.AllowDuplicateProperties = false;
});
builder.Services.AddRateLimiter(limits =>
{
    static string Address(HttpContext http) => http.Connection.RemoteIpAddress?.ToString() ?? "";
    limits.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    limits.OnRejected = (_, _) => throw new AppException(429, "too_many", "Too many attempts. Wait a minute.");
    limits.AddPolicy("sign-in", http => RateLimitPartition.GetFixedWindowLimiter(Address(http), _ => new FixedWindowRateLimiterOptions { PermitLimit = settings.SignInsPerMinute, Window = TimeSpan.FromMinutes(1) }));
    limits.AddPolicy("ingest", http => RateLimitPartition.GetFixedWindowLimiter(Address(http), _ => new FixedWindowRateLimiterOptions { PermitLimit = Math.Max(30, settings.SignInsPerMinute), Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.AddOpenApi(api => api.AddOperationTransformer((operation, context, _) =>
{
    foreach (var parameter in context.Description.ParameterDescriptions)
    {
        var type = parameter.ParameterDescriptor?.ParameterType;
        type = type is null ? null : Nullable.GetUnderlyingType(type) ?? type;
        if (type is { IsGenericType: true } && type.GetGenericTypeDefinition() == typeof(Choice<>)
            && operation.Parameters?.SingleOrDefault(p => p.Name == parameter.Name) is OpenApiParameter described)
        {
            described.Schema = new OpenApiSchema
            {
                Type = JsonSchemaType.String,
                Enum = [.. Enum.GetNames(type.GetGenericArguments()[0]).Select(name => (JsonNode)JsonNamingPolicy.CamelCase.ConvertName(name))],
            };
        }
    }
    return Task.CompletedTask;
}).AddDocumentTransformer((document, _, _) =>
{
    document.Info = new() { Title = "Security Audit Toolkit", Version = "v1", Description = "The API of the user interface. Sign in for a session cookie, and send the header X-Requested-With: security-audit-toolkit with every request that changes something. Tools send reports to /api/v1/ingest with an import token." };
    document.Servers = [];
    return Task.CompletedTask;
}));
builder.Services.Configure<ForwardedHeadersOptions>(forwarded =>
{
    forwarded.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    forwarded.KnownProxies.Clear();
    forwarded.KnownIPNetworks.Clear();
    foreach (var proxy in settings.TrustedProxies)
    {
        forwarded.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(proxy.Contains('/', StringComparison.Ordinal) ? proxy : $"{proxy}/{(IPAddress.Parse(proxy).GetAddressBytes().Length == 4 ? 32 : 128)}"));
    }
});
builder.Services.AddHsts(hsts => hsts.MaxAge = TimeSpan.FromDays(365));

var app = builder.Build();

if (settings.TrustedProxies.Length > 0)
{
    app.UseForwardedHeaders();
}
app.Use(async (http, next) =>
{
    var headers = http.Response.Headers;
    headers.ContentSecurityPolicy = "default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; manifest-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
    headers.XContentTypeOptions = "nosniff";
    headers["Referrer-Policy"] = "no-referrer";
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Resource-Policy"] = "same-origin";
    headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
    if (http.Request.Path.StartsWithSegments("/api", StringComparison.Ordinal))
    {
        headers.CacheControl = "no-store";
    }
    if (settings.SummaryOrigin is { } origin)
    {
        SummaryEndpoints.AllowOrigin(http, origin);
    }
    await next(http);
});
app.UseExceptionHandler();
if (settings.RequireHttps)
{
    app.UseHsts();
    // The provider can tell about a sign-out inside the server's own network. The signature of its message is checked.
    app.Use((http, next) => http.Request.IsHttps || http.Request.Path == "/health" || http.Request.Path == BackchannelLogout.Path ? next(http)
        : throw new AppException(403, "https", "Use an encrypted connection (https)."));
}
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    // The build puts a hash of the content in the names of the assets.
    OnPrepareResponse = file => file.Context.Response.Headers.CacheControl =
        file.Context.Request.Path.StartsWithSegments("/assets", StringComparison.Ordinal) ? "public, max-age=31536000, immutable" : "no-cache",
});
app.UseRouting();
app.UseRateLimiter();
app.Use((http, next) =>
{
    // Another site cannot add this header without a permission that this server never gives, so it stops forged requests
    // together with the SameSite cookie. The ingest endpoint and the provider's message
    // about a sign-out have no cookie and need a token instead.
    var changes = !(HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method) || HttpMethods.IsOptions(http.Request.Method));
    return changes && http.Request.Headers["X-Requested-With"] != "security-audit-toolkit" && http.Request.Path != "/api/v1/ingest" && http.Request.Path != BackchannelLogout.Path
        ? throw new AppException(403, "header", "The header X-Requested-With is missing.") : next(http);
});
app.UseAuthentication();
app.UseAuthorization();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapOpenApi("/openapi/{documentName}.json").AllowAnonymous();
var api = app.MapGroup("/api/v1");
AuthEndpoints.Map(api);
PlatformEndpoints.Map(api);
SummaryEndpoints.Map(api);
var org = api.MapGroup("/organizations/{org}").AddEndpointFilter(Access.OrganizationGate);
OrgEndpoints.Map(org);
TemplateEndpoints.Map(org);
AssessmentEndpoints.Map(org);
EvidenceEndpoints.Map(org);
ImportEndpoints.Map(org, api);
RiskEndpoints.Map(org);
ActionExport.Map(org);
DashboardEndpoints.Map(org);
ReportEndpoints.Map(org);
WebhookEndpoints.Map(org);
SingleSignOn.Map(app);
api.MapFallback("{*path}", () => { throw AppException.NotFound(); }).AllowAnonymous().ExcludeFromDescription();
app.MapFallbackToFile("index.html").AllowAnonymous();

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AuditDb>();
    await db.Database.MigrateAsync();
    if (args is ["--recover", var email])
    {
        if (!settings.LocalLogin)
        {
            Console.WriteLine("Passwords are not in use. Give the person the role platform-admin at the single sign-on provider, or if the provider is lost, set AUTH_LOCAL_LOGIN=true, start the application again and repeat this command.");
            return 1;
        }
        var token = await PlatformEndpoints.RecoverAsync(db, scope.ServiceProvider.GetRequiredService<AuditLog>(), TimeProvider.System, email, CancellationToken.None);
        Console.WriteLine(token is null ? "This is not the address of an open platform administrator account."
            : $"Open this page of the application within 7 days and choose a new password: /set-password#{token}");
        return token is null ? 1 : 0;
    }
    if (settings.DemoData is { } language)
    {
        await scope.ServiceProvider.GetRequiredService<DemoData>().AddAsync(language, CancellationToken.None);
    }
    else if (settings.LocalLogin && settings.SetupCode is null && await AuthEndpoints.NeedsSetupAsync(db, CancellationToken.None))
    {
        app.Logger.LogWarning("No administrator yet. Open the application and use this setup code: {Code}", app.Services.GetRequiredService<SetupGate>().Code);
    }
    await SsoAccounts.CheckAsync(db, settings, CancellationToken.None);
}
await app.RunAsync();
return 0;

public partial class Program;
