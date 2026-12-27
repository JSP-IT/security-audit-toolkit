using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

public static class AssessmentEndpoints
{
    public sealed record AssessmentRow(Guid Id, string Title, string TemplateName, AssessmentStatus Status, Person? Lead, DateOnly? DueOn, bool Overdue, DateTime CreatedAt, DateTime? CompletedAt, decimal? Score, int Controls, int Assessed);
    public sealed record AssessmentRequest(string Title, string? Scope, Guid TemplateId, Guid? LeadId, DateOnly? DueOn, Guid? CopyFromId);
    public sealed record AssessmentChange(string Title, string? Scope, string? Summary, Guid? LeadId, DateOnly? DueOn, uint RowVersion);
    public sealed record EvidenceBrief(Guid Id, string Title, DateOnly? ExpiresOn, bool Expired);
    public sealed record ItemView(Guid Id, string CategoryKey, string CategoryName, string Code, string Title, string Guidance, int Weight, bool EvidenceRequired, IReadOnlyList<FrameworkRef> Frameworks,
        ControlResult Result, string Notes, string? AssessedBy, DateTime? AssessedAt, uint RowVersion, IReadOnlyList<EvidenceBrief> Evidence, IReadOnlyList<Guid> RiskIds);
    public sealed record AssessmentView(Guid Id, string Title, string Scope, string Summary, string TemplateName, int TemplateVersion, AssessmentStatus Status, Person? Lead, DateOnly? DueOn, bool Overdue,
        DateTime CreatedAt, DateTime? CompletedAt, string? CompletedBy, decimal? Score, uint RowVersion, IReadOnlyList<ItemView> Items);
    public sealed record ItemRequest(ControlResult Result, string? Notes, uint RowVersion);
    public sealed record StatusRequest(AssessmentStatus Status);
    public sealed record ItemChangeView(DateTime At, string By, ControlResult From, ControlResult To, string Notes);
    public sealed record EvidenceLinkRequest(Guid EvidenceId);

    public static void Map(RouteGroupBuilder org)
    {
        var group = org.MapGroup("/assessments").WithTags("Assessments");
        group.MapGet("", ListAsync).Needs(Permission.View);
        group.MapPost("", CreateAsync).Needs(Permission.Audit);
        group.MapGet("/{id:guid}", ViewAsync).Needs(Permission.View);
        group.MapPut("/{id:guid}", async (Guid id, AssessmentChange request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var a = await FindOpenAsync(db, id, cancel);
            db.Expect(a, request.RowVersion);
            a.Title = Check.Required(request.Title, "title", 200);
            a.Scope = Check.Optional(request.Scope, "scope", 2000);
            a.Summary = Check.Optional(request.Summary, "summary", 8000);
            a.LeadId = await db.MemberAsync(request.LeadId, "leadId", cancel);
            a.DueOn = Common.CheckDate(request.DueOn, "dueOn");
            audit.Add("assessment.changed", "assessment", a.Id, a.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
        group.MapDelete("/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var a = await db.Assessments.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
            db.Assessments.Remove(a);
            audit.Add("assessment.deleted", "assessment", a.Id, a.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage);
        group.MapPost("/{id:guid}/status", ChangeStatusAsync).Needs(Permission.Contribute);
        group.MapPut("/{id:guid}/items/{item:guid}", AnswerAsync).Needs(Permission.Contribute);
        group.MapGet("/{id:guid}/items/{item:guid}/history", async (Guid id, Guid item, AuditDb db, CancellationToken cancel) =>
            await db.ItemChanges.Where(c => c.ItemId == item && c.Item!.AssessmentId == id).OrderByDescending(c => c.At).ThenByDescending(c => c.Id)
                .Select(c => new ItemChangeView(c.At, c.User!.Name, c.From, c.To, c.Notes)).ToListAsync(cancel)).Needs(Permission.View);
        group.MapPost("/{id:guid}/items/{item:guid}/evidence", async (Guid id, Guid item, EvidenceLinkRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var row = await FindItemAsync(db, id, item, cancel);
            var evidence = await db.Evidence.SingleOrDefaultAsync(e => e.Id == request.EvidenceId, cancel) ?? throw AppException.Invalid("evidenceId", "Unknown evidence.");
            if (!await db.EvidenceLinks.AnyAsync(l => l.EvidenceId == evidence.Id && l.ItemId == item, cancel))
            {
                db.EvidenceLinks.Add(new EvidenceLink { EvidenceId = evidence.Id, ItemId = item });
                audit.Add("evidence.linked", "evidence", evidence.Id, $"{evidence.Title} → {row.Code}");
                await db.SaveChangesAsync(cancel);
            }
        }).Needs(Permission.Contribute);
        group.MapDelete("/{id:guid}/items/{item:guid}/evidence/{evidence:guid}", async (Guid id, Guid item, Guid evidence, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var row = await FindItemAsync(db, id, item, cancel);
            var link = await db.EvidenceLinks.Include(l => l.Evidence).SingleOrDefaultAsync(l => l.EvidenceId == evidence && l.ItemId == item, cancel) ?? throw AppException.NotFound();
            db.EvidenceLinks.Remove(link);
            audit.Add("evidence.unlinked", "evidence", evidence, $"{link.Evidence!.Title} → {row.Code}");
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
    }

    private static async Task<Paged<AssessmentRow>> ListAsync(string? search, Choice<AssessmentStatus>? status, bool? overdue, string? sort, bool? descending, int? page, int? pageSize, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var wanted = status?.Value;
        var pattern = Common.Pattern(search);
        var down = descending ?? false;
        var query = db.Assessments
            .Where(a => pattern == null || EF.Functions.ILike(a.Title, pattern, Common.EscapeCharacter) || EF.Functions.ILike(a.Scope, pattern, Common.EscapeCharacter) || EF.Functions.ILike(a.TemplateName, pattern, Common.EscapeCharacter))
            .Where(a => wanted == null || a.Status == wanted)
            .Where(a => overdue != true || (a.Status != AssessmentStatus.Completed && a.DueOn < today));
        var sorted = sort switch
        {
            "title" => query.Sort(a => a.Title, down),
            "dueOn" => query.Sort(a => a.DueOn, down),
            "score" => query.Sort(a => a.Score, down),
            null or "createdAt" => query.Sort(a => a.CreatedAt, descending ?? true),
            _ => throw AppException.Invalid("sort", "Unknown sort."),
        };
        return await sorted.ThenBy(a => a.Id).Select(a => new AssessmentRow(a.Id, a.Title, a.TemplateName, a.Status, a.Lead == null ? null : new Person(a.Lead.Id, a.Lead.Name), a.DueOn,
            a.Status != AssessmentStatus.Completed && a.DueOn < today, a.CreatedAt, a.CompletedAt, a.Score, a.Items.Count, a.Items.Count(i => i.Result != ControlResult.NotAssessed))).PageAsync(page, pageSize, cancel);
    }

    private static async Task<Created> CreateAsync(AssessmentRequest request, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        var template = await db.Templates.Include(t => t.Controls).ThenInclude(c => c.Category).SingleOrDefaultAsync(t => t.Id == request.TemplateId, cancel)
            ?? throw AppException.Invalid("templateId", "Unknown template.");
        var assessment = FromTemplate(template, Check.Required(request.Title, "title", 200), clock.UtcNow());
        assessment.Scope = Check.Optional(request.Scope, "scope", 2000);
        assessment.LeadId = await db.MemberAsync(request.LeadId, "leadId", cancel);
        assessment.DueOn = Common.CheckDate(request.DueOn, "dueOn");
        if (request.CopyFromId is { } source)
        {
            // The earlier notes help the assessor. The results stay open, because each assessment looks at the present.
            var notes = await db.Items.Where(i => i.AssessmentId == source && i.Notes != "").ToDictionaryAsync(i => i.Code, i => i.Notes, cancel);
            assessment.Items.ForEach(i => i.Notes = notes.GetValueOrDefault(i.Code, ""));
        }
        db.Assessments.Add(assessment);
        audit.Add("assessment.created", "assessment", assessment.Id, assessment.Title);
        await db.SaveChangesAsync(cancel);
        return new Created(assessment.Id);
    }

    public static Assessment FromTemplate(Template template, string title, DateTime now) => new()
    {
        Title = title,
        TemplateId = template.Id,
        TemplateName = template.Name,
        TemplateVersion = template.Version,
        CreatedAt = now,
        Items = [.. template.Controls.OrderBy(c => c.SortOrder).Select(c => new AssessmentItem
        {
            CategoryKey = c.Category!.Key,
            CategoryName = c.Category.Name,
            Code = c.Code,
            Title = c.Title,
            Guidance = c.Guidance,
            Weight = c.Weight,
            EvidenceRequired = c.EvidenceRequired,
            SortOrder = c.SortOrder,
            Frameworks = c.Frameworks,
        })],
    };

    private static async Task<AssessmentView> ViewAsync(Guid id, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var a = await db.Assessments.AsNoTracking().AsSplitQuery().Include(x => x.Lead).Include(x => x.Items).ThenInclude(i => i.AssessedBy)
            .Include(x => x.Items).ThenInclude(i => i.EvidenceLinks).ThenInclude(l => l.Evidence).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
        var risks = await db.Risks.Where(r => r.ItemId != null && db.Items.Any(i => i.Id == r.ItemId && i.AssessmentId == id)).Select(r => new { r.Id, r.ItemId }).ToListAsync(cancel);
        var completedBy = await db.Users.Where(u => u.Id == a.CompletedById).Select(u => u.Name).SingleOrDefaultAsync(cancel);
        return new AssessmentView(a.Id, a.Title, a.Scope, a.Summary, a.TemplateName, a.TemplateVersion, a.Status, a.Lead is null ? null : new Person(a.Lead.Id, a.Lead.Name), a.DueOn,
            a.Status != AssessmentStatus.Completed && a.DueOn < today, a.CreatedAt, a.CompletedAt, completedBy, a.Score ?? Scoring.Score(a.Items.Select(i => (i.Result, i.Weight))), a.RowVersion,
            [.. a.Items.OrderBy(i => i.SortOrder).Select(i => new ItemView(i.Id, i.CategoryKey, i.CategoryName, i.Code, i.Title, i.Guidance, i.Weight, i.EvidenceRequired, i.Frameworks, i.Result, i.Notes,
                i.AssessedBy?.Name, i.AssessedAt, i.RowVersion, [.. i.EvidenceLinks.Select(l => l.Evidence!).OrderBy(e => e.Title).Select(e => new EvidenceBrief(e.Id, e.Title, e.ExpiresOn, e.ExpiresOn < today))],
                [.. risks.Where(r => r.ItemId == i.Id).Select(r => r.Id)]))]);
    }

    private static async Task<Assessment> FindOpenAsync(AuditDb db, Guid id, CancellationToken cancel)
    {
        var a = await db.Assessments.SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
        return a.Status == AssessmentStatus.Completed ? throw AppException.Conflict("completed", "A completed assessment does not change.") : a;
    }

    private static async Task<AssessmentItem> FindItemAsync(AuditDb db, Guid id, Guid item, CancellationToken cancel)
    {
        await FindOpenAsync(db, id, cancel);
        return await db.Items.SingleOrDefaultAsync(i => i.Id == item && i.AssessmentId == id, cancel) ?? throw AppException.NotFound();
    }

    private static async Task<ItemView> AnswerAsync(Guid id, Guid item, ItemRequest request, AuditDb db, CurrentUser current, TimeProvider clock, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // Shares a lock with the completion, so that an answer cannot slip into an assessment that is being completed.
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Assessments\" WHERE \"Id\" = {id} FOR SHARE", cancel);
        var row = await FindItemAsync(db, id, item, cancel);
        db.Expect(row, request.RowVersion);
        var result = Check.Defined(request.Result, "result");
        var notes = Check.Optional(request.Notes, "notes", 8000);
        if (row.Result != result || row.Notes != notes)
        {
            db.ItemChanges.Add(new ItemChange { ItemId = item, From = row.Result, To = result, Notes = notes, UserId = current.Required.Id, At = clock.UtcNow() });
            row.Result = result;
            row.Notes = notes;
            row.AssessedById = current.Required.Id;
            row.AssessedAt = clock.UtcNow();
        }
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        db.ChangeTracker.Clear();
        return (await ViewAsync(id, db, clock, cancel)).Items.Single(i => i.Id == item);
    }

    /// <summary>In progress → in review by anyone who works on it. Completing and sending back need an auditor, and reopening an administrator.</summary>
    private static async Task ChangeStatusAsync(Guid id, StatusRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, TimeProvider clock, CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Assessments\" WHERE \"Id\" = {id} FOR UPDATE", cancel);
        var a = await db.Assessments.Include(x => x.Items).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
        var needed = (a.Status, request.Status) switch
        {
            (AssessmentStatus.InProgress, AssessmentStatus.InReview) => Role.Contributor,
            (AssessmentStatus.InReview, AssessmentStatus.InProgress) => Role.Auditor,
            (AssessmentStatus.InProgress or AssessmentStatus.InReview, AssessmentStatus.Completed) => Role.Auditor,
            (AssessmentStatus.Completed, AssessmentStatus.InProgress) => Role.OrgAdmin,
            _ => throw AppException.Conflict("status", "The assessment is not in a state where this can be done."),
        };
        if (tenant.Role < needed)
        {
            throw AppException.Forbidden();
        }
        if (request.Status is not AssessmentStatus.InProgress && a.Items.Count(i => i.Result == ControlResult.NotAssessed) is > 0 and var open)
        {
            throw AppException.Conflict("not_assessed", $"{open} controls have no result yet.");
        }
        a.Status = request.Status;
        var completed = request.Status == AssessmentStatus.Completed;
        a.CompletedAt = completed ? clock.UtcNow() : null;
        a.CompletedById = completed ? current.Required.Id : null;
        a.Score = completed ? Scoring.Score(a.Items.Select(i => (i.Result, i.Weight))) : null;
        audit.Add($"assessment.{request.Status switch { AssessmentStatus.Completed => "completed", AssessmentStatus.InReview => "submitted", _ => "reopened" }}", "assessment", a.Id, a.Title);
        await db.SaveChangesAsync(cancel);
        if (completed)
        {
            await webhooks.AssessmentCompletedAsync(a, cancel);
            await db.SaveChangesAsync(cancel);
        }
        await transaction.CommitAsync(cancel);
    }
}
