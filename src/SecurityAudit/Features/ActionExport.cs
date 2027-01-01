using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Reports;

namespace SecurityAudit.Features;

/// <summary>
/// Corrective actions as a file that a person takes to another application, such as Business Checklists. Nothing is sent
/// anywhere. The format is described in docs/corrective-actions.md, and other applications read it: a change that they
/// would not understand needs a new version.
/// </summary>
public static class ActionExport
{
    public const int Most = 200;

    public sealed record ExportedRisk(int Number, string Title);
    /// <param name="Url">The page of the risk. Null when the server does not know its own address (PUBLIC_URL).</param>
    public sealed record ExportedAction(Guid Id, string Title, string Instructions, DateOnly? DueOn, Severity Severity, ExportedRisk Risk, string? Url);
    public sealed record ActionsFile(string Format, int Version, string Source, DateTime ExportedAt, IReadOnlyList<ExportedAction> Actions);
    /// <param name="Total">How many there are. The list has the first 200 of them.</param>
    public sealed record ExportChoices(IReadOnlyList<ExportedAction> Actions, int Total);
    public sealed record ExportRequest(IReadOnlyList<Guid> Ids);

    public static void Map(RouteGroupBuilder org)
    {
        JsonSerializerOptions? indented = null;
        var export = org.MapGroup("/actions/export").WithTags("Remediation actions");
        export.MapGet("", async (string? search, Choice<ActionStatus>? status, Guid? assigneeId, bool? overdue, Guid? riskId, AuditDb db, Tenant tenant, CurrentUser current, AppSettings settings, TimeProvider clock, CancellationToken cancel) =>
        {
            var wanted = Exportable(RiskEndpoints.Filter(db, clock.Today(), search, status?.Value, open: true, assigneeId, overdue), tenant, current).Where(a => riskId == null || a.RiskId == riskId);
            return new ExportChoices(await ReadAsync(wanted.Take(Most), db, tenant, settings, cancel), await wanted.CountAsync(cancel));
        }).Needs(Permission.Contribute).WithSummary("The actions that this person can take to another application, as they would be in the file");
        export.MapPost("", async (ExportRequest request, AuditDb db, Tenant tenant, CurrentUser current, AppSettings settings, AuditLog audit, TimeProvider clock, IOptions<JsonOptions> json, CancellationToken cancel) =>
        {
            var ids = (request.Ids ?? []).Distinct().ToList();
            if (ids.Count is 0 or > Most)
            {
                throw AppException.Invalid("ids", "Choose from 1 to 200 actions.");
            }
            var chosen = await db.Actions.Include(a => a.Risk).Where(a => ids.Contains(a.Id)).ToListAsync(cancel);
            if (chosen.Count != ids.Count)
            {
                throw AppException.NotFound();
            }
            foreach (var action in chosen)
            {
                RiskEndpoints.EnsureEditor(action.Risk!, tenant, current);
                RiskEndpoints.EnsureOpen(action.Risk!);
                if (action.Status is not (ActionStatus.Open or ActionStatus.InProgress))
                {
                    throw AppException.Conflict("action_finished", "A chosen action is already done. Choose again.");
                }
            }
            foreach (var risk in chosen.GroupBy(a => a.Risk!).OrderBy(g => g.Key.Number))
            {
                audit.Add("action.exported", "risk", risk.Key.Id, $"{RiskEndpoints.Label(risk.Key)} ({risk.Count()})");
            }
            var file = new ActionsFile("business-suite/corrective-actions", 1, "security-audit-toolkit", clock.UtcNow(),
                await ReadAsync(db.Actions.Where(a => ids.Contains(a.Id)), db, tenant, settings, cancel));
            await db.SaveChangesAsync(cancel);
            var content = JsonSerializer.SerializeToUtf8Bytes(file, indented ??= new JsonSerializerOptions(json.Value.SerializerOptions) { WriteIndented = true });
            return Results.File(content, "application/json", $"corrective-actions-{clock.Today():yyyy-MM-dd}.json");
        }).Needs(Permission.Contribute).Produces<ActionsFile>().WithSummary("The chosen actions as a file for another application, such as Business Checklists");
    }

    /// <summary>The same rule as in changing an action: its risk is open, and the person can edit it.</summary>
    private static IQueryable<RemediationAction> Exportable(IQueryable<RemediationAction> actions, Tenant tenant, CurrentUser current)
    {
        var (all, me) = (tenant.Role >= Role.Auditor, current.Required.Id);
        return actions.Where(a => (a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && (a.Risk!.Status == RiskStatus.Open || a.Risk.Status == RiskStatus.InTreatment))
            .Where(a => all || a.Risk!.OwnerId == me || a.Risk.CreatedById == me).OrderBy(a => a.DueOn).ThenBy(a => a.Id);
    }

    /// <summary>
    /// What the file has. The assignee and the owner are left out on purpose, and what people have written is redacted like
    /// the events of webhooks, because the file leaves this application.
    /// </summary>
    private static async Task<List<ExportedAction>> ReadAsync(IQueryable<RemediationAction> actions, AuditDb db, Tenant tenant, AppSettings settings, CancellationToken cancel)
    {
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        string Clean(string text) => Redactor.All(text, organization.Settings.RedactionTerms, organization.Language);
        var rows = await actions.OrderBy(a => a.DueOn).ThenBy(a => a.Id).Select(a => new { a.Id, a.Title, a.Instructions, a.DueOn, a.Risk!.Severity, a.RiskId, a.Risk.Number, RiskTitle = a.Risk.Title }).ToListAsync(cancel);
        return [.. rows.Select(a => new ExportedAction(a.Id, Clean(a.Title), Clean(a.Instructions), a.DueOn, a.Severity, new ExportedRisk(a.Number, Clean(a.RiskTitle)),
            settings.PublicUrl is { } own ? $"{own}/o/{organization.Id}/risks/{a.RiskId}" : null))];
    }
}
