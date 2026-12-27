using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Reports;

/// <summary>What a report contains, before any layout. The JSON export is exactly this: see docs/reports.md.</summary>
public sealed record ReportData(string Format, int Version, string Kind, string Language, string Organization, DateTime GeneratedAt, string GeneratedBy, bool Redacted, string Notice,
    ReportAssessment? Assessment, ReportFigures Figures, IReadOnlyList<ReportCategory> Categories, IReadOnlyList<ReportRisk> Risks, ReportComparison? Comparison)
{
    public const string FormatName = "security-audit-report";
}

public sealed record ReportAssessment(Guid Id, string Title, string Scope, string Summary, string Template, int TemplateVersion, AssessmentStatus Status, string? Lead, DateTime? CompletedAt, decimal? Score, IReadOnlyList<ReportControl> Controls);
public sealed record ReportControl(string CategoryKey, string Category, string Code, string Title, int Weight, ControlResult Result, string Notes, bool EvidenceRequired, IReadOnlyList<string> Evidence, IReadOnlyList<FrameworkRef>? Frameworks);
public sealed record ReportCategory(string Key, string Name, decimal? Score, int Met, int Partial, int NotMet, int NotAssessed, int NotApplicable);
public sealed record ReportFigures(int OpenRisks, int CriticalRisks, int HighRisks, int MediumRisks, int LowRisks, int AcceptedRisks, int ClosedRisks, int OpenActions, int OverdueActions, int EvidenceRequired, int EvidenceCovered);
public sealed record ReportAction(string Title, string Instructions, string? Assignee, DateOnly? DueOn, bool Overdue, ActionStatus Status);
public sealed record ReportRisk(int Number, string Title, string Description, string? Category, int Likelihood, int Impact, int Score, Severity Severity, RiskStatus Status, string? Owner, DateOnly? DueOn, string Remediation, string? AcceptanceReason, DateOnly? AcceptedUntil, IReadOnlyList<ReportAction> Actions);
public sealed record ReportComparison(string EarlierTitle, DateTime? EarlierCompletedAt, decimal? EarlierScore, decimal? LaterScore, int Improved, int Worsened, int Unchanged, IReadOnlyList<ComparedControl> Controls);
/// <param name="Change">improved, worsened, unchanged, new_control or removed_control.</param>
public sealed record ComparedControl(string Category, string Code, string Title, ControlResult? Earlier, ControlResult? Later, string Change);

public sealed record ReportRequest(string Kind, Guid? AssessmentId, Guid? CompareToId, string Language, bool Redact, IReadOnlyList<string> Categories, bool Frameworks);

public sealed class ReportBuilder(AuditDb db, Tenant tenant, TimeProvider clock)
{
    public static readonly string[] Kinds = ["executive", "technical", "remediation", "comparison"];

    public async Task<ReportData> BuildAsync(ReportRequest request, string person, CancellationToken cancel)
    {
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        var today = clock.Today();
        var terms = organization.Settings.RedactionTerms;
        string Clean(string text) => request.Redact ? Redactor.All(text, terms, request.Language) : text;
        bool Wanted(string? key) => request.Categories.Count == 0 || (key is not null && request.Categories.Contains(key));

        var assessment = request.AssessmentId is { } id ? await LoadAsync(id, cancel) ?? throw AppException.Invalid("assessmentId", "Unknown assessment.")
            : request.Kind == "remediation" ? null : throw AppException.Invalid("assessmentId", "Choose the assessment.");
        var controls = assessment?.Items.Where(i => Wanted(i.CategoryKey)).OrderBy(i => i.SortOrder).ToList() ?? [];

        var risks = (await db.Risks.AsNoTracking().AsSplitQuery().Include(r => r.Category).Include(r => r.Owner).Include(r => r.Actions).ThenInclude(a => a.Assignee).ToListAsync(cancel))
            .Where(r => Wanted(r.Category?.Key)).OrderByDescending(r => r.Score).ThenBy(r => r.Number)
            .Select(r => new ReportRisk(r.Number, Clean(r.Title), Clean(r.Description), r.Category?.Name, r.Likelihood, r.Impact, r.Score, r.Severity, r.Status, r.Owner?.Name, r.DueOn, Clean(r.Remediation),
                r.AcceptanceReason is null ? null : Clean(r.AcceptanceReason), r.AcceptedUntil,
                [.. r.Actions.OrderBy(a => a.DueOn ?? DateOnly.MaxValue).ThenBy(a => a.CreatedAt).Select(a => new ReportAction(Clean(a.Title), Clean(a.Instructions), a.Assignee?.Name, a.DueOn,
                    a.Status is ActionStatus.Open or ActionStatus.InProgress && a.DueOn < today, a.Status))])).ToList();
        var open = risks.Where(IsOpen).ToList();
        var openActions = open.SelectMany(r => r.Actions).Where(a => a.Status is ActionStatus.Open or ActionStatus.InProgress).ToList();
        var needed = controls.Where(c => c.EvidenceRequired && c.Result != ControlResult.NotApplicable).ToList();
        // With a completed assessment, the evidence counts as it was valid at its completion.
        var evidenceDay = assessment?.CompletedAt is { } completed ? DateOnly.FromDateTime(completed) : today;

        ReportComparison? comparison = null;
        if (request.CompareToId is { } earlierId && assessment is not null)
        {
            var earlier = await LoadAsync(earlierId, cancel) ?? throw AppException.Invalid("compareToId", "Unknown assessment.");
            comparison = Compare(earlier, [.. earlier.Items.Where(i => Wanted(i.CategoryKey))], controls, Clean);
        }
        else if (request.Kind == "comparison")
        {
            throw AppException.Invalid("compareToId", "Choose the assessment to compare with.");
        }

        return new ReportData(ReportData.FormatName, 1, request.Kind, request.Language, organization.Name, clock.UtcNow(), person, request.Redact, new ReportTexts(request.Language)["notice"],
            assessment is null ? null : new ReportAssessment(assessment.Id, Clean(assessment.Title), Clean(assessment.Scope), Clean(assessment.Summary), assessment.TemplateName, assessment.TemplateVersion, assessment.Status, assessment.Lead?.Name,
                assessment.CompletedAt, Scoring.Score(controls.Select(c => (c.Result, c.Weight))),
                [.. controls.Select(c => new ReportControl(c.CategoryKey, c.CategoryName, c.Code, c.Title, c.Weight, c.Result, Clean(c.Notes), c.EvidenceRequired, [.. c.EvidenceLinks.Select(l => Clean(l.Evidence!.Title)).Order()], request.Frameworks ? c.Frameworks : null))]),
            new ReportFigures(open.Count, open.Count(r => r.Severity == Severity.Critical), open.Count(r => r.Severity == Severity.High), open.Count(r => r.Severity == Severity.Medium), open.Count(r => r.Severity == Severity.Low),
                risks.Count(r => r.Status == RiskStatus.Accepted), risks.Count(r => r.Status == RiskStatus.Closed), openActions.Count, openActions.Count(a => a.Overdue), needed.Count,
                needed.Count(c => c.EvidenceLinks.Any(l => l.Evidence!.ExpiresOn is null || l.Evidence.ExpiresOn >= evidenceDay))),
            [.. controls.GroupBy(c => (c.CategoryKey, c.CategoryName)).Select(g => new ReportCategory(g.Key.CategoryKey, g.Key.CategoryName, Scoring.Score(g.Select(c => (c.Result, c.Weight))), g.Count(c => c.Result == ControlResult.Met),
                g.Count(c => c.Result == ControlResult.Partial), g.Count(c => c.Result == ControlResult.NotMet), g.Count(c => c.Result == ControlResult.NotAssessed), g.Count(c => c.Result == ControlResult.NotApplicable)))],
            risks, comparison);
    }

    public static bool IsOpen(ReportRisk risk) => risk.Status is not (RiskStatus.Closed or RiskStatus.Accepted);

    private Task<Assessment?> LoadAsync(Guid id, CancellationToken cancel) =>
        db.Assessments.AsNoTracking().AsSplitQuery().Include(a => a.Lead).Include(a => a.Items).ThenInclude(i => i.EvidenceLinks).ThenInclude(l => l.Evidence).SingleOrDefaultAsync(a => a.Id == id, cancel);

    /// <summary>Matches the controls by their code. Results other than met, partly met and not met do not count as better or worse.</summary>
    public static ReportComparison Compare(Assessment earlier, IReadOnlyList<AssessmentItem> before, IReadOnlyList<AssessmentItem> after, Func<string, string> clean)
    {
        static int? Rank(ControlResult result) => result switch { ControlResult.Met => 2, ControlResult.Partial => 1, ControlResult.NotMet => 0, _ => null };
        var old = before.ToDictionary(i => i.Code);
        var compared = after.Select(now => !old.TryGetValue(now.Code, out var then)
            ? new ComparedControl(now.CategoryName, now.Code, clean(now.Title), null, now.Result, "new_control")
            : new ComparedControl(now.CategoryName, now.Code, clean(now.Title), then.Result, now.Result,
                Rank(now.Result) > Rank(then.Result) ? "improved" : Rank(now.Result) < Rank(then.Result) ? "worsened" : "unchanged")).ToList();
        var codes = after.Select(i => i.Code).ToHashSet();
        compared.AddRange(before.Where(i => !codes.Contains(i.Code)).OrderBy(i => i.SortOrder).Select(i => new ComparedControl(i.CategoryName, i.Code, clean(i.Title), i.Result, null, "removed_control")));
        return new ReportComparison(clean(earlier.Title), earlier.CompletedAt, Scoring.Score(before.Select(c => (c.Result, c.Weight))), Scoring.Score(after.Select(c => (c.Result, c.Weight))),
            compared.Count(c => c.Change == "improved"), compared.Count(c => c.Change == "worsened"), compared.Count(c => c.Change == "unchanged"), compared);
    }
}
