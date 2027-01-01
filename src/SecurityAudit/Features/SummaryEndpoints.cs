using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;

namespace SecurityAudit.Features;

/// <summary>
/// A few numbers for the start page of AI Security Workbench, which asks them from the browser with the person's own
/// session. The contract is the same in all of its applications: see docs/api.md.
/// </summary>
public static class SummaryEndpoints
{
    public const string Path = "/api/v1/summary";

    /// <param name="Unit">count or percent.</param>
    /// <param name="Attention">Whether somebody should look at it.</param>
    /// <param name="Path">The page of this application that shows the same things.</param>
    public sealed record SummaryItem(string Key, int Value, string Unit, bool Attention, string Path);
    /// <param name="Name">The name that an administrator gave. Never the credential itself.</param>
    public sealed record SummaryKey(string Key, string Name, DateOnly ExpiresOn, string Path);
    public sealed record Summary(int Version, IReadOnlyList<SummaryItem> Items)
    {
        /// <summary>Credentials that end some day, for those who can renew them. Others do not get the field at all.</summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public IReadOnlyList<SummaryKey>? Keys { get; init; }
    }

    /// <summary>One number of one organisation.</summary>
    private sealed record Part(string Key, int Value, bool Attention, string Page);

    public static void Map(RouteGroupBuilder api) =>
        // The start page asks again every minute, and that must not keep a forgotten session open.
        api.MapGet("/summary", ViewAsync).WithMetadata(new LeavesSessionIdle()).WithTags("Summary").WithSummary("Numbers for a start page: counts over the person's organisations, without names or titles");

    /// <summary>
    /// Lets the page at SUMMARY_ORIGIN read this one address. Added when the answer starts, so that an answer about a missing
    /// session has the headers too. The middleware of the framework would also answer preflights, which are not needed.
    /// </summary>
    public static void AllowOrigin(HttpContext http, string origin)
    {
        if (!HttpMethods.IsGet(http.Request.Method) || http.Request.Path != Path)
        {
            return;
        }
        http.Response.OnStarting(() =>
        {
            http.Response.Headers.Append("Vary", "Origin");
            if (http.Request.Headers.Origin == origin)
            {
                http.Response.Headers.AccessControlAllowOrigin = origin;
                http.Response.Headers.AccessControlAllowCredentials = "true";
            }
            return Task.CompletedTask;
        });
    }

    private static async Task<Summary> ViewAsync(AuditDb db, CurrentUser current, IServiceScopeFactory scopes, CancellationToken cancel)
    {
        var me = current.Required.Id;
        var memberships = await db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == me).OrderBy(m => m.Organization!.Name).Select(m => new { m.OrganizationId, m.Role }).ToListAsync(cancel);
        var parts = new List<Part>();
        var keys = new List<SummaryKey>();
        foreach (var membership in memberships)
        {
            // A scope of its own for each organisation: inside it the query filters show only that one.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Tenant>().Enter(membership.OrganizationId, membership.Role);
            var inside = scope.ServiceProvider.GetRequiredService<AuditDb>();
            var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
            var administrator = membership.Role >= Access.LowestRole(Permission.Manage);
            parts.AddRange(await CountAsync(inside, clock, $"/o/{membership.OrganizationId}", administrator, cancel));
            if (administrator)
            {
                var now = clock.UtcNow();
                keys.AddRange((await inside.ImportTokens.Where(t => t.ExpiresAt > now).OrderBy(t => t.ExpiresAt).Select(t => new { t.Name, t.ExpiresAt }).ToListAsync(cancel))
                    .Select(t => new SummaryKey("importToken", t.Name, DateOnly.FromDateTime(t.ExpiresAt), $"/o/{membership.OrganizationId}/settings/tokens")));
            }
        }
        // No page shows several organisations at once, so the address is of the one where there is most to see.
        var items = parts.GroupBy(p => p.Key).Select(g => new SummaryItem(g.Key, g.Sum(p => p.Value), "count", g.Any(p => p.Attention), g.MaxBy(p => p.Value)!.Page));
        return new Summary(1, [.. items]) { Keys = memberships.Any(m => m.Role >= Access.LowestRole(Permission.Manage)) ? keys : null };
    }

    /// <summary>The same conditions as in the lists that the addresses open.</summary>
    private static async Task<List<Part>> CountAsync(AuditDb db, TimeProvider clock, string page, bool administrator, CancellationToken cancel)
    {
        var today = clock.Today();
        var open = db.Risks.Where(r => r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted);
        var critical = await open.CountAsync(r => r.Severity == Severity.Critical, cancel);
        var overdue = await db.Actions.CountAsync(a => (a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && a.Risk!.Status != RiskStatus.Accepted && a.DueOn < today, cancel);
        List<Part> parts =
        [
            new("risks.critical", critical, critical > 0, $"{page}/risks?severity=critical&open=true"),
            new("risks.open", await open.CountAsync(cancel), false, $"{page}/risks?open=true"),
            new("actions.overdue", overdue, overdue > 0, $"{page}/actions?overdue=true"),
            new("findings.new", await db.Findings.CountAsync(f => f.Status == FindingStatus.New, cancel), false, $"{page}/imports"),
        ];
        if (administrator)
        {
            var failed = await db.WebhookDeliveries.FailedLately(clock).CountAsync(cancel);
            parts.Add(new("webhooks.failed", failed, failed > 0, $"{page}/settings/webhook"));
        }
        return parts;
    }
}
