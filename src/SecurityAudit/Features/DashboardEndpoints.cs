using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;

namespace SecurityAudit.Features;

public static class DashboardEndpoints
{
    public sealed record ScorePoint(Guid AssessmentId, string Title, DateTime CompletedAt, decimal Score);
    public sealed record RiskMonth(DateOnly Month, int Open, int Closed);
    public sealed record SeverityCount(Severity Severity, int Count);
    public sealed record CategoryResult(string Key, string Name, int Met, int Partial, int NotMet, int NotAssessed, int NotApplicable, decimal? Score);
    public sealed record Completeness(int Required, int Covered, int Expired);
    public sealed record LatestAssessment(Guid Id, string Title, AssessmentStatus Status, decimal? Score, decimal? Previous, DateTime CreatedAt, DateTime? CompletedAt);
    public sealed record DueItem(string Kind, Guid Id, string Title, DateOnly DueOn, string? Person);
    public sealed record Onboarding(bool Dismissed, bool Members, bool Assessment, bool Evidence, bool Risk, bool Report);
    public sealed record Dashboard(LatestAssessment? Latest, IReadOnlyList<ScorePoint> Scores, IReadOnlyList<SeverityCount> Risks, IReadOnlyList<RiskMonth> RiskMonths, IReadOnlyList<CategoryResult> Categories,
        Completeness Evidence, int OpenActions, int OverdueActions, int OverdueAssessments, int OpenAssessments, int ExpiredEvidence, int ExpiringEvidence, int PendingVerification, int AcceptedRisks, int NewFindings,
        IReadOnlyList<DueItem> Due, Onboarding Onboarding);

    public static void Map(RouteGroupBuilder org)
    {
        org.MapGet("/dashboard", ViewAsync).WithTags("Dashboard").Needs(Permission.View);
    }

    private static async Task<Dashboard> ViewAsync(AuditDb db, Tenant tenant, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var soon = today.AddDays(EvidenceEndpoints.ExpiringDays);
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        var completed = await db.Assessments.Where(a => a.Status == AssessmentStatus.Completed && a.Score != null).OrderByDescending(a => a.CompletedAt).Take(24)
            .Select(a => new { a.Id, a.Title, a.CompletedAt, a.Score, a.TemplateId }).ToListAsync(cancel);
        completed.Reverse();

        // The newest completed assessment gives the picture. Before the first one is completed, the one that is being made does.
        var latest = await db.Assessments.Where(a => a.Status == AssessmentStatus.Completed).OrderByDescending(a => a.CompletedAt).FirstOrDefaultAsync(cancel)
            ?? await db.Assessments.OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).FirstOrDefaultAsync(cancel);
        var items = latest is null ? [] : await db.Items.Where(i => i.AssessmentId == latest.Id).OrderBy(i => i.SortOrder)
            .Select(i => new { i.CategoryKey, i.CategoryName, i.Result, i.Weight, i.EvidenceRequired, Valid = i.EvidenceLinks.Any(l => l.Evidence!.ExpiresOn == null || l.Evidence.ExpiresOn >= today), Any = i.EvidenceLinks.Count > 0 }).ToListAsync(cancel);
        // A change is shown only between assessments made from the same template: other scores do not compare.
        var previous = latest is null ? null : completed.LastOrDefault(c => c.Id != latest.Id && c.TemplateId == latest.TemplateId && c.TemplateId != null)?.Score;
        var needed = items.Where(i => i.EvidenceRequired && i.Result != ControlResult.NotApplicable).ToList();

        var risks = await db.Risks.Select(r => new { r.Severity, r.Status, r.CreatedAt, r.ClosedAt, r.DecidedAt }).ToListAsync(cancel);
        var open = risks.Where(r => r.Status is not (RiskStatus.Closed or RiskStatus.Accepted)).ToList();
        var months = Enumerable.Range(0, 12).Select(i => new DateOnly(today.Year, today.Month, 1).AddMonths(i - 11)).Select(month =>
        {
            var end = month.AddMonths(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var start = month.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            DateTime? Ended(RiskStatus status, DateTime? closed, DateTime? decided) => status == RiskStatus.Closed ? closed : status == RiskStatus.Accepted ? decided : null;
            return new RiskMonth(month, risks.Count(r => r.CreatedAt < end && !(Ended(r.Status, r.ClosedAt, r.DecidedAt) < end)), risks.Count(r => r.ClosedAt >= start && r.ClosedAt < end));
        }).ToList();

        var openActions = db.Actions.Where(a => (a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && a.Risk!.Status != RiskStatus.Accepted);
        var openAssessments = db.Assessments.Where(a => a.Status != AssessmentStatus.Completed);
        var due = (await openAssessments.Where(a => a.DueOn <= soon).OrderBy(a => a.DueOn).Take(8).Select(a => new DueItem("assessment", a.Id, a.Title, a.DueOn!.Value, a.Lead!.Name)).ToListAsync(cancel))
            .Concat(await openActions.Where(a => a.DueOn <= soon).OrderBy(a => a.DueOn).Take(8).Select(a => new DueItem("action", a.RiskId, a.Title, a.DueOn!.Value, a.Assignee!.Name)).ToListAsync(cancel))
            .Concat(await db.Evidence.Where(e => e.ExpiresOn <= soon).OrderBy(e => e.ExpiresOn).Take(8).Select(e => new DueItem("evidence", e.Id, e.Title, e.ExpiresOn!.Value, e.Owner!.Name)).ToListAsync(cancel))
            .OrderBy(d => d.DueOn).Take(8).ToList();

        return new Dashboard(
            latest is null ? null : new LatestAssessment(latest.Id, latest.Title, latest.Status, latest.Score ?? Scoring.Score(items.Select(i => (i.Result, i.Weight))), previous, latest.CreatedAt, latest.CompletedAt),
            [.. completed.Select(c => new ScorePoint(c.Id, c.Title, c.CompletedAt!.Value, c.Score!.Value))],
            [.. Enum.GetValues<Severity>().Select(s => new SeverityCount(s, open.Count(r => r.Severity == s)))], months,
            [.. items.GroupBy(i => (i.CategoryKey, i.CategoryName)).Select(g => new CategoryResult(g.Key.CategoryKey, g.Key.CategoryName, g.Count(i => i.Result == ControlResult.Met), g.Count(i => i.Result == ControlResult.Partial),
                g.Count(i => i.Result == ControlResult.NotMet), g.Count(i => i.Result == ControlResult.NotAssessed), g.Count(i => i.Result == ControlResult.NotApplicable), Scoring.Score(g.Select(i => (i.Result, i.Weight)))))],
            new Completeness(needed.Count, needed.Count(i => i.Valid), needed.Count(i => i.Any && !i.Valid)),
            await openActions.CountAsync(cancel), await openActions.CountAsync(a => a.DueOn < today, cancel), await openAssessments.CountAsync(a => a.DueOn < today, cancel), await openAssessments.CountAsync(cancel),
            await db.Evidence.CountAsync(e => e.ExpiresOn < today, cancel), await db.Evidence.CountAsync(e => e.ExpiresOn >= today && e.ExpiresOn <= soon, cancel),
            risks.Count(r => r.Status == RiskStatus.PendingVerification), risks.Count(r => r.Status == RiskStatus.Accepted), await db.Findings.CountAsync(f => f.Status == FindingStatus.New, cancel), due,
            new Onboarding(organization.Settings.OnboardingDismissed, await db.Memberships.CountAsync(cancel) > 1, latest is not null, await db.Evidence.AnyAsync(cancel), risks.Count > 0,
                await db.AuditEvents.AnyAsync(a => a.OrganizationId == tenant.OrganizationId && a.Action == "report.exported", cancel)));
    }
}
