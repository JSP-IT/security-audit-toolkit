using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

public static class RiskEndpoints
{
    public sealed record RiskRow(Guid Id, int Number, string Title, string? Category, int Likelihood, int Impact, int Score, Severity Severity, RiskStatus Status, Person? Owner, DateOnly? DueOn, bool Overdue, int Actions, int OpenActions, DateTime CreatedAt);
    public sealed record RiskRequest(string Title, string? Description, Guid? CategoryId, int Likelihood, int Impact, Guid? OwnerId, DateOnly? DueOn, string? Remediation, Guid? ItemId);
    public sealed record RiskChange(string Title, string? Description, Guid? CategoryId, int Likelihood, int Impact, Guid? OwnerId, DateOnly? DueOn, string? Remediation, uint RowVersion);
    public sealed record ActionView(Guid Id, Guid RiskId, int RiskNumber, string RiskTitle, Severity Severity, string Title, string Instructions, Person? Assignee, DateOnly? DueOn, bool Overdue, ActionStatus Status, DateTime? DoneAt, uint RowVersion);
    public sealed record ActionRequest(string Title, string? Instructions, Guid? AssigneeId, DateOnly? DueOn, uint RowVersion);
    public sealed record ActionStatusRequest(ActionStatus Status, uint RowVersion);
    public sealed record CommentView(Guid Id, string? Author, string Body, DateTime At, bool Own);
    public sealed record CommentRequest(string Body);
    public sealed record AttachmentView(Guid EvidenceId, string Title, DateOnly? ExpiresOn);
    public sealed record AttachmentRequest(Guid EvidenceId);
    public sealed record SourceItem(Guid AssessmentId, string AssessmentTitle, string Code, string Title);
    public sealed record RiskView(Guid Id, int Number, string Title, string Description, Guid? CategoryId, string? Category, int Likelihood, int Impact, int Score, Severity Severity, RiskStatus Status, Person? Owner, DateOnly? DueOn, bool Overdue,
        string Remediation, string? AcceptanceReason, DateOnly? AcceptedUntil, string? DecidedBy, DateTime? DecidedAt, string? ClosingNote, SourceItem? Source, DateTime CreatedAt, DateTime? ClosedAt, uint RowVersion, bool CanEdit,
        IReadOnlyList<ActionView> Actions, IReadOnlyList<CommentView> Comments, IReadOnlyList<AttachmentView> Attachments, IReadOnlyList<OrgEndpoints.AuditRow> History);

    public sealed record MatrixCell(int Likelihood, int Impact, int Count);

    /// <param name="Decision">submit, verify, reject, accept or reopen.</param>
    public sealed record DecisionRequest(string Decision, string? Note, DateOnly? Until, uint RowVersion);

    public static void Map(RouteGroupBuilder org)
    {
        var risks = org.MapGroup("/risks").WithTags("Risks");
        risks.MapGet("", ListAsync).Needs(Permission.View);
        risks.MapPost("", async (RiskRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, TimeProvider clock, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            await db.LockOrganizationAsync(tenant, cancel);
            var risk = await NewRiskAsync(request, db, tenant, current, audit, webhooks, clock, cancel);
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return new Created(risk.Id);
        }).Needs(Permission.Contribute);
        risks.MapGet("/matrix", async (AuditDb db, CancellationToken cancel) => await db.Risks.Where(r => r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted)
            .GroupBy(r => new { r.Likelihood, r.Impact }).Select(g => new MatrixCell(g.Key.Likelihood, g.Key.Impact, g.Count())).ToListAsync(cancel)).Needs(Permission.View).WithSummary("Open risks by likelihood and impact");
        risks.MapGet("/{id:guid}", ViewAsync).Needs(Permission.View);
        risks.MapPut("/{id:guid}", ChangeAsync).Needs(Permission.Contribute);
        risks.MapDelete("/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var risk = await FindAsync(db, id, cancel);
            db.Risks.Remove(risk);
            foreach (var finding in await db.Findings.Where(f => f.RiskId == id).ToListAsync(cancel))
            {
                (finding.RiskId, finding.Status) = (null, FindingStatus.New);
            }
            audit.Add("risk.deleted", "risk", id, Label(risk));
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage);
        risks.MapPost("/{id:guid}/decision", DecideAsync).Needs(Permission.Contribute);
        risks.MapPost("/{id:guid}/comments", async (Guid id, CommentRequest request, AuditDb db, CurrentUser current, TimeProvider clock, CancellationToken cancel) =>
        {
            await FindAsync(db, id, cancel);
            db.Comments.Add(new RiskComment { RiskId = id, AuthorId = current.Required.Id, Body = Check.Required(request.Body, "body", 4000), At = clock.UtcNow() });
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
        risks.MapDelete("/{id:guid}/comments/{comment:guid}", async (Guid id, Guid comment, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, CancellationToken cancel) =>
        {
            var row = await db.Comments.SingleOrDefaultAsync(c => c.Id == comment && c.RiskId == id, cancel) ?? throw AppException.NotFound();
            if (row.AuthorId != current.Required.Id && tenant.Role < Role.OrgAdmin)
            {
                throw AppException.Forbidden("Only the writer or an administrator can delete a comment.");
            }
            db.Comments.Remove(row);
            audit.Add("risk.comment_deleted", "risk", id);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
        risks.MapPost("/{id:guid}/attachments", async (Guid id, AttachmentRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var risk = await FindAsync(db, id, cancel);
            var evidence = await db.Evidence.SingleOrDefaultAsync(e => e.Id == request.EvidenceId, cancel) ?? throw AppException.Invalid("evidenceId", "Unknown evidence.");
            if (!await db.RiskEvidence.AnyAsync(l => l.RiskId == id && l.EvidenceId == evidence.Id, cancel))
            {
                db.RiskEvidence.Add(new RiskEvidence { RiskId = id, EvidenceId = evidence.Id });
                audit.Add("risk.attachment_added", "risk", id, $"{Label(risk)}: {evidence.Title}");
                await db.SaveChangesAsync(cancel);
            }
        }).Needs(Permission.Contribute);
        risks.MapDelete("/{id:guid}/attachments/{evidence:guid}", async (Guid id, Guid evidence, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var link = await db.RiskEvidence.Include(l => l.Evidence).SingleOrDefaultAsync(l => l.RiskId == id && l.EvidenceId == evidence, cancel) ?? throw AppException.NotFound();
            db.RiskEvidence.Remove(link);
            audit.Add("risk.attachment_removed", "risk", id, link.Evidence!.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);

        risks.MapPost("/{id:guid}/actions", async (Guid id, ActionRequest request, AuditDb db, CurrentUser current, Tenant tenant, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var risk = await FindAsync(db, id, cancel);
            EnsureEditor(risk, tenant, current);
            EnsureOpen(risk);
            var action = new RemediationAction { RiskId = id, Title = "", CreatedAt = clock.UtcNow() };
            await FillAsync(action, request, db, cancel);
            db.Actions.Add(action);
            risk.Status = RiskStatus.InTreatment;
            audit.Add("action.created", "risk", id, $"{Label(risk)}: {action.Title}");
            await db.SaveChangesAsync(cancel);
            return new Created(action.Id);
        }).Needs(Permission.Contribute);

        var actions = org.MapGroup("/actions").WithTags("Remediation actions");
        actions.MapGet("", ActionsAsync).Needs(Permission.View);
        actions.MapPut("/{id:guid}", async (Guid id, ActionRequest request, AuditDb db, CurrentUser current, Tenant tenant, AuditLog audit, CancellationToken cancel) =>
        {
            var action = await FindActionAsync(db, id, cancel);
            EnsureEditor(action.Risk!, tenant, current);
            EnsureOpen(action.Risk!);
            db.Expect(action, request.RowVersion);
            await FillAsync(action, request, db, cancel);
            audit.Add("action.changed", "risk", action.RiskId, $"{Label(action.Risk!)}: {action.Title}");
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
        actions.MapPost("/{id:guid}/status", ActionStatusAsync).Needs(Permission.Contribute);
        actions.MapDelete("/{id:guid}", async (Guid id, AuditDb db, CurrentUser current, Tenant tenant, AuditLog audit, CancellationToken cancel) =>
        {
            var action = await FindActionAsync(db, id, cancel);
            EnsureEditor(action.Risk!, tenant, current);
            EnsureOpen(action.Risk!);
            db.Actions.Remove(action);
            audit.Add("action.deleted", "risk", action.RiskId, $"{Label(action.Risk!)}: {action.Title}");
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
    }

    public static string Label(Risk risk) => $"R-{risk.Number} {risk.Title}";

    private static async Task<Risk> FindAsync(AuditDb db, Guid id, CancellationToken cancel) =>
        await db.Risks.SingleOrDefaultAsync(r => r.Id == id, cancel) ?? throw AppException.NotFound();

    private static async Task<RemediationAction> FindActionAsync(AuditDb db, Guid id, CancellationToken cancel) =>
        await db.Actions.Include(a => a.Risk).SingleOrDefaultAsync(a => a.Id == id, cancel) ?? throw AppException.NotFound();

    /// <summary>A contributor changes the risks that they own or reported. Auditors and administrators change all.</summary>
    private static bool IsEditor(Risk risk, Tenant tenant, CurrentUser current) =>
        tenant.Role >= Role.Auditor || (tenant.Role == Role.Contributor && (risk.OwnerId == current.Required.Id || risk.CreatedById == current.Required.Id));

    public static void EnsureEditor(Risk risk, Tenant tenant, CurrentUser current)
    {
        if (!IsEditor(risk, tenant, current))
        {
            throw AppException.Forbidden("Only the owner of the risk or an auditor can change it.");
        }
    }

    public static void EnsureOpen(Risk risk)
    {
        if (risk.Status is not (RiskStatus.Open or RiskStatus.InTreatment))
        {
            throw AppException.Conflict("status", "The risk is waiting for verification, closed or accepted. Reopen it first.");
        }
    }

    /// <summary>The caller holds the lock of the organisation, so numbers are not given twice.</summary>
    public static async Task<Risk> NewRiskAsync(RiskRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, TimeProvider clock, CancellationToken cancel)
    {
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        await db.Entry(organization).ReloadAsync(cancel);
        if (request.ItemId is { } item && !await db.Items.AnyAsync(i => i.Id == item, cancel))
        {
            throw AppException.Invalid("itemId", "Unknown control.");
        }
        var risk = new Risk { Title = "", Number = organization.NextRiskNumber++, ItemId = request.ItemId, CreatedById = current.Required.Id, CreatedAt = clock.UtcNow() };
        await FillAsync(risk, new RiskChange(request.Title, request.Description, request.CategoryId, request.Likelihood, request.Impact, request.OwnerId, request.DueOn, request.Remediation, 0), organization.Settings, db, cancel);
        db.Risks.Add(risk);
        audit.Add("risk.created", "risk", risk.Id, Label(risk));
        await webhooks.RiskChangedAsync(risk, null, cancel);
        return risk;
    }

    private static async Task FillAsync(Risk risk, RiskChange request, OrgSettings settings, AuditDb db, CancellationToken cancel)
    {
        risk.Title = Check.Required(request.Title, "title", 200);
        risk.Description = Check.Optional(request.Description, "description", 8000);
        risk.CategoryId = request.CategoryId is null || await db.Categories.AnyAsync(c => c.Id == request.CategoryId, cancel) ? request.CategoryId : throw AppException.Invalid("categoryId", "Unknown category.");
        risk.Likelihood = Check.Range(request.Likelihood, "likelihood", 1, 5);
        risk.Impact = Check.Range(request.Impact, "impact", 1, 5);
        risk.Score = risk.Likelihood * risk.Impact;
        risk.Severity = settings.Classify(risk.Score);
        risk.OwnerId = await db.MemberAsync(request.OwnerId, "ownerId", cancel);
        risk.DueOn = Common.CheckDate(request.DueOn, "dueOn");
        risk.Remediation = Check.Optional(request.Remediation, "remediation", 8000);
    }

    private static async Task FillAsync(RemediationAction action, ActionRequest request, AuditDb db, CancellationToken cancel)
    {
        action.Title = Check.Required(request.Title, "title", 200);
        action.Instructions = Check.Optional(request.Instructions, "instructions", 8000);
        action.AssigneeId = await db.MemberAsync(request.AssigneeId, "assigneeId", cancel);
        action.DueOn = Common.CheckDate(request.DueOn, "dueOn");
    }

    private static async Task<Paged<RiskRow>> ListAsync(string? search, Choice<RiskStatus>? status, bool? open, Choice<Severity>? severity, int? likelihood, int? impact, Guid? categoryId, Guid? ownerId, bool? overdue,
        string? sort, bool? descending, int? page, int? pageSize, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var wanted = status?.Value;
        var level = severity?.Value;
        var pattern = Common.Pattern(search);
        var number = int.TryParse((search ?? "").Trim().TrimStart('R', 'r', '-'), out var parsed) ? parsed : 0;
        var down = descending ?? false;
        var query = db.Risks
            .Where(r => pattern == null || r.Number == number || EF.Functions.ILike(r.Title, pattern, Common.EscapeCharacter) || EF.Functions.ILike(r.Description, pattern, Common.EscapeCharacter))
            .Where(r => (wanted == null || r.Status == wanted) && (level == null || r.Severity == level) && (categoryId == null || r.CategoryId == categoryId) && (ownerId == null || r.OwnerId == ownerId))
            .Where(r => (likelihood == null || r.Likelihood == likelihood) && (impact == null || r.Impact == impact))
            .Where(r => open != true || (r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted))
            .Where(r => overdue != true || (r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted && r.DueOn < today));
        var sorted = sort switch
        {
            null or "score" => query.Sort(r => r.Score, descending ?? true),
            "number" => query.Sort(r => r.Number, down),
            "title" => query.Sort(r => r.Title, down),
            "dueOn" => query.Sort(r => r.DueOn, down),
            "createdAt" => query.Sort(r => r.CreatedAt, down),
            _ => throw AppException.Invalid("sort", "Unknown sort."),
        };
        return await sorted.ThenBy(r => r.Number).Select(r => new RiskRow(r.Id, r.Number, r.Title, r.Category!.Name, r.Likelihood, r.Impact, r.Score, r.Severity, r.Status, r.Owner == null ? null : new Person(r.Owner.Id, r.Owner.Name),
            r.DueOn, r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted && r.DueOn < today, r.Actions.Count, r.Actions.Count(a => a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress), r.CreatedAt)).PageAsync(page, pageSize, cancel);
    }

    private static async Task<RiskView> ViewAsync(Guid id, AuditDb db, Tenant tenant, CurrentUser current, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var r = await db.Risks.AsNoTracking().AsSplitQuery().Include(x => x.Category).Include(x => x.Owner).Include(x => x.DecidedBy).Include(x => x.Actions).ThenInclude(a => a.Assignee)
            .Include(x => x.Comments).ThenInclude(c => c.Author).Include(x => x.Attachments).ThenInclude(l => l.Evidence).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
        var source = await db.Items.Where(i => i.Id == r.ItemId).Select(i => new SourceItem(i.AssessmentId, i.Assessment!.Title, i.Code, i.Title)).SingleOrDefaultAsync(cancel);
        var history = await db.AuditEvents.Where(a => a.OrganizationId == tenant.OrganizationId && a.EntityType == "risk" && a.EntityId == id).OrderByDescending(a => a.Id).Take(200)
            .Select(a => new OrgEndpoints.AuditRow(a.Id, a.At, a.Actor, a.Action, a.EntityType, a.EntityId, a.Detail)).ToListAsync(cancel);
        var me = current.Required.Id;
        return new RiskView(r.Id, r.Number, r.Title, r.Description, r.CategoryId, r.Category?.Name, r.Likelihood, r.Impact, r.Score, r.Severity, r.Status, r.Owner is null ? null : new Person(r.Owner.Id, r.Owner.Name), r.DueOn,
            r.Status is not (RiskStatus.Closed or RiskStatus.Accepted) && r.DueOn < today, r.Remediation, r.AcceptanceReason, r.AcceptedUntil, r.DecidedBy?.Name, r.DecidedAt, r.ClosingNote, source, r.CreatedAt, r.ClosedAt, r.RowVersion,
            IsEditor(r, tenant, current),
            [.. r.Actions.OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).Select(a => new ActionView(a.Id, r.Id, r.Number, r.Title, r.Severity, a.Title, a.Instructions, a.Assignee is null ? null : new Person(a.Assignee.Id, a.Assignee.Name), a.DueOn,
                a.Status is ActionStatus.Open or ActionStatus.InProgress && a.DueOn < today, a.Status, a.DoneAt, a.RowVersion))],
            [.. r.Comments.OrderBy(c => c.At).ThenBy(c => c.Id).Select(c => new CommentView(c.Id, c.Author?.Name, c.Body, c.At, c.AuthorId == me))],
            [.. r.Attachments.Select(l => new AttachmentView(l.EvidenceId, l.Evidence!.Title, l.Evidence.ExpiresOn)).OrderBy(a => a.Title)], history);
    }

    private static async Task ChangeAsync(Guid id, RiskChange request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, CancellationToken cancel)
    {
        var risk = await FindAsync(db, id, cancel);
        EnsureEditor(risk, tenant, current);
        EnsureOpen(risk);
        db.Expect(risk, request.RowVersion);
        var before = risk.Severity;
        await FillAsync(risk, request, (await db.CurrentOrganizationAsync(tenant, cancel)).Settings, db, cancel);
        audit.Add("risk.changed", "risk", id, Label(risk) + (before == risk.Severity ? "" : $" ({AuditLog.Name(before)} → {AuditLog.Name(risk.Severity)})"));
        await webhooks.RiskChangedAsync(risk, before, cancel);
        await db.SaveChangesAsync(cancel);
    }

    private static async Task DecideAsync(Guid id, DecisionRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, TimeProvider clock, CancellationToken cancel)
    {
        var risk = await db.Risks.Include(r => r.Actions).SingleOrDefaultAsync(r => r.Id == id, cancel) ?? throw AppException.NotFound();
        db.Expect(risk, request.RowVersion);
        var me = current.Required.Id;
        var note = Check.Optional(request.Note, "note", 4000);
        void AuditorOnly()
        {
            if (tenant.Role < Role.Auditor)
            {
                throw AppException.Forbidden("An auditor makes this decision.");
            }
        }
        void From(params RiskStatus[] allowed)
        {
            if (!allowed.Contains(risk.Status))
            {
                throw AppException.Conflict("status", "The risk is not in a state where this can be done.");
            }
        }
        void NoteRequired()
        {
            if (note.Length < 5)
            {
                throw AppException.Invalid("note", "Write the reason.");
            }
        }

        switch (request.Decision)
        {
            case "submit":
                EnsureEditor(risk, tenant, current);
                From(RiskStatus.Open, RiskStatus.InTreatment);
                if (risk.Actions.Any(a => a.Status is ActionStatus.Open or ActionStatus.InProgress))
                {
                    throw AppException.Conflict("actions_open", "Finish every action first.");
                }
                risk.Status = RiskStatus.PendingVerification;
                audit.Add("risk.submitted", "risk", id, Label(risk));
                break;
            case "verify":
                AuditorOnly();
                From(RiskStatus.PendingVerification);
                NoteRequired();
                if ((await db.CurrentOrganizationAsync(tenant, cancel)).Settings.SeparateVerifier && (risk.OwnerId == me || risk.Actions.Any(a => a.DoneById == me)))
                {
                    throw AppException.Conflict("separate_verifier", "Another person than the owner or the one who did the work must verify this.");
                }
                foreach (var action in risk.Actions)
                {
                    (action.Status, action.VerifiedById, action.VerifiedAt) = (ActionStatus.Verified, me, clock.UtcNow());
                }
                (risk.Status, risk.ClosingNote, risk.ClosedAt) = (RiskStatus.Closed, note, clock.UtcNow());
                audit.Add("risk.closed", "risk", id, $"{Label(risk)}: {note}");
                break;
            case "reject":
                AuditorOnly();
                From(RiskStatus.PendingVerification);
                NoteRequired();
                risk.Status = RiskStatus.InTreatment;
                db.Comments.Add(new RiskComment { RiskId = id, AuthorId = me, Body = note, At = clock.UtcNow() });
                audit.Add("risk.rejected", "risk", id, $"{Label(risk)}: {note}");
                break;
            case "accept":
                AuditorOnly();
                From(RiskStatus.Open, RiskStatus.InTreatment);
                NoteRequired();
                if (Common.CheckDate(request.Until, "until") <= clock.Today())
                {
                    throw AppException.Invalid("until", "The date must be in the future.");
                }
                (risk.Status, risk.AcceptanceReason, risk.AcceptedUntil) = (RiskStatus.Accepted, note, request.Until);
                audit.Add("risk.accepted", "risk", id, $"{Label(risk)}: {note}");
                break;
            case "reopen":
                AuditorOnly();
                From(RiskStatus.Closed, RiskStatus.Accepted);
                NoteRequired();
                (risk.Status, risk.ClosedAt, risk.ClosingNote, risk.AcceptanceReason, risk.AcceptedUntil) = (risk.Actions.Count > 0 ? RiskStatus.InTreatment : RiskStatus.Open, null, null, null, null);
                audit.Add("risk.reopened", "risk", id, $"{Label(risk)}: {note}");
                await webhooks.RiskChangedAsync(risk, null, cancel);
                break;
            default:
                throw AppException.Invalid("decision", "Unknown decision.");
        }
        risk.DecidedById = me;
        risk.DecidedAt = clock.UtcNow();
        await db.SaveChangesAsync(cancel);
    }

    /// <summary>The filters of the list of actions.</summary>
    public static IQueryable<RemediationAction> Filter(AuditDb db, DateOnly today, string? search, ActionStatus? status, bool? open, Guid? assigneeId, bool? overdue)
    {
        var pattern = Common.Pattern(search);
        return db.Actions.Where(a => pattern == null || EF.Functions.ILike(a.Title, pattern, Common.EscapeCharacter) || EF.Functions.ILike(a.Risk!.Title, pattern, Common.EscapeCharacter))
            .Where(a => (status == null || a.Status == status) && (assigneeId == null || a.AssigneeId == assigneeId))
            // The actions of an accepted risk need no work.
            .Where(a => open != true || ((a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && a.Risk!.Status != RiskStatus.Accepted))
            .Where(a => overdue != true || ((a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && a.Risk!.Status != RiskStatus.Accepted && a.DueOn < today));
    }

    private static async Task<Paged<ActionView>> ActionsAsync(string? search, Choice<ActionStatus>? status, bool? open, Guid? assigneeId, bool? overdue, string? sort, bool? descending, int? page, int? pageSize, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var down = descending ?? false;
        var query = Filter(db, today, search, status?.Value, open, assigneeId, overdue);
        var sorted = sort switch
        {
            null or "dueOn" => query.Sort(a => a.DueOn, down),
            "title" => query.Sort(a => a.Title, down),
            "score" => query.Sort(a => a.Risk!.Score, down),
            _ => throw AppException.Invalid("sort", "Unknown sort."),
        };
        return await sorted.ThenBy(a => a.Id).Select(a => new ActionView(a.Id, a.RiskId, a.Risk!.Number, a.Risk.Title, a.Risk.Severity, a.Title, a.Instructions, a.Assignee == null ? null : new Person(a.Assignee.Id, a.Assignee.Name),
            a.DueOn, (a.Status == ActionStatus.Open || a.Status == ActionStatus.InProgress) && a.Risk.Status != RiskStatus.Accepted && a.DueOn < today, a.Status, a.DoneAt, a.RowVersion)).PageAsync(page, pageSize, cancel);
    }

    /// <summary>The assignee, the owner of the risk or an auditor moves an action between open, in progress and done. Verifying the risk verifies its actions.</summary>
    private static async Task ActionStatusAsync(Guid id, ActionStatusRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        var action = await FindActionAsync(db, id, cancel);
        if (action.AssigneeId != current.Required.Id && !IsEditor(action.Risk!, tenant, current))
        {
            throw AppException.Forbidden("Only the assignee, the owner of the risk or an auditor can do this.");
        }
        EnsureOpen(action.Risk!);
        if (request.Status is not (ActionStatus.Open or ActionStatus.InProgress or ActionStatus.Done))
        {
            throw AppException.Invalid("status", "Actions are verified together with their risk.");
        }
        db.Expect(action, request.RowVersion);
        action.Status = request.Status;
        var done = request.Status == ActionStatus.Done;
        (action.DoneById, action.DoneAt) = done ? (current.Required.Id, clock.UtcNow()) : ((Guid?)null, (DateTime?)null);
        audit.Add(done ? "action.done" : "action.status_changed", "risk", action.RiskId, $"{Label(action.Risk!)}: {action.Title}");
        await db.SaveChangesAsync(cancel);
    }
}
