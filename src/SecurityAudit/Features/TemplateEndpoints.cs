using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;

namespace SecurityAudit.Features;

public static class TemplateEndpoints
{
    private const int MaxControls = 500;

    public sealed record TemplateRow(Guid Id, string Name, string Description, int Version, bool Archived, int Controls, DateTime UpdatedAt);
    public sealed record ControlView(Guid Id, Guid CategoryId, string Code, string Title, string Guidance, int Weight, bool EvidenceRequired, IReadOnlyList<FrameworkRef> Frameworks);
    public sealed record TemplateView(Guid Id, string Name, string Description, int Version, bool Archived, uint RowVersion, IReadOnlyList<ControlView> Controls);
    public sealed record ControlRequest(Guid CategoryId, string Code, string Title, string? Guidance, int Weight, bool EvidenceRequired, List<FrameworkRef>? Frameworks);
    public sealed record TemplateRequest(string Name, string? Description, bool Archived, uint RowVersion, List<ControlRequest> Controls);
    public sealed record ScheduleView(Guid Id, string Title, Guid TemplateId, string TemplateName, Person? Lead, int IntervalMonths, DateOnly NextDueOn, int LeadDays, bool Enabled);
    public sealed record ScheduleRequest(string Title, Guid TemplateId, Guid? LeadId, int IntervalMonths, DateOnly NextDueOn, int LeadDays, bool Enabled);

    /// <summary>A template as a file. Categories go by key and name, so that a file works in another organisation.</summary>
    public sealed record TemplateFile(string Format, int Version, string Name, string? Description, List<FileControl> Controls);
    public sealed record FileControl(string CategoryKey, string CategoryName, string Code, string Title, string? Guidance, int Weight, bool EvidenceRequired, List<FrameworkRef>? Frameworks);

    public const string FileFormat = "security-audit-template";

    public static void Map(RouteGroupBuilder org)
    {
        var templates = org.MapGroup("/templates").WithTags("Templates");
        templates.MapGet("", async (bool? archived, AuditDb db, CancellationToken cancel) => await db.Templates.Where(t => archived == true || !t.Archived).OrderBy(t => t.Name)
            .Select(t => new TemplateRow(t.Id, t.Name, t.Description, t.Version, t.Archived, t.Controls.Count, t.UpdatedAt)).ToListAsync(cancel)).Needs(Permission.View);
        templates.MapGet("/{id:guid}", async (Guid id, AuditDb db, CancellationToken cancel) =>
        {
            var t = await FindAsync(db, id, cancel);
            return new TemplateView(t.Id, t.Name, t.Description, t.Version, t.Archived, t.RowVersion,
                [.. t.Controls.OrderBy(c => c.SortOrder).Select(c => new ControlView(c.Id, c.CategoryId, c.Code, c.Title, c.Guidance, c.Weight, c.EvidenceRequired, c.Frameworks))]);
        }).Needs(Permission.View);
        templates.MapPost("", async (TemplateRequest request, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var template = new Template { Name = Check.Required(request.Name, "name", 160), Description = Check.Optional(request.Description, "description", 1000), CreatedAt = clock.UtcNow(), UpdatedAt = clock.UtcNow() };
            template.Controls = await ControlsAsync(db, request.Controls, cancel);
            db.Templates.Add(template);
            audit.Add("template.created", "template", template.Id, template.Name);
            await db.SaveChangesAsync(cancel);
            return new Created(template.Id);
        }).Needs(Permission.Audit);
        templates.MapPut("/{id:guid}", async (Guid id, TemplateRequest request, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var template = await FindAsync(db, id, cancel);
            db.Expect(template, request.RowVersion);
            template.Name = Check.Required(request.Name, "name", 160);
            template.Description = Check.Optional(request.Description, "description", 1000);
            template.Archived = request.Archived;
            template.Version++;
            template.UpdatedAt = clock.UtcNow();
            var controls = await ControlsAsync(db, request.Controls, cancel);
            db.TemplateControls.RemoveRange(template.Controls);
            controls.ForEach(c => c.TemplateId = template.Id);
            db.TemplateControls.AddRange(controls);
            audit.Add("template.changed", "template", template.Id, $"{template.Name} (v{template.Version})");
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
        templates.MapDelete("/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var template = await db.Templates.SingleOrDefaultAsync(t => t.Id == id, cancel) ?? throw AppException.NotFound();
            if (await db.Schedules.AnyAsync(s => s.TemplateId == id, cancel))
            {
                throw AppException.Conflict("in_use", "A schedule uses this template.");
            }
            db.Templates.Remove(template);
            audit.Add("template.deleted", "template", template.Id, template.Name);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
        templates.MapGet("/{id:guid}/file", async (Guid id, AuditDb db, CancellationToken cancel) =>
        {
            var t = await FindAsync(db, id, cancel);
            return new TemplateFile(FileFormat, 1, t.Name, t.Description, [.. t.Controls.OrderBy(c => c.SortOrder)
                .Select(c => new FileControl(c.Category!.Key, c.Category.Name, c.Code, c.Title, c.Guidance, c.Weight, c.EvidenceRequired, c.Frameworks))]);
        }).Needs(Permission.View);
        templates.MapPost("/file", ImportFileAsync).Needs(Permission.Audit);

        var schedules = org.MapGroup("/schedules").WithTags("Schedules");
        schedules.MapGet("", async (AuditDb db, CancellationToken cancel) => await db.Schedules.OrderBy(s => s.NextDueOn)
            .Select(s => new ScheduleView(s.Id, s.Title, s.TemplateId, s.Template!.Name, s.Lead == null ? null : new Person(s.Lead.Id, s.Lead.Name), s.IntervalMonths, s.NextDueOn, s.LeadDays, s.Enabled)).ToListAsync(cancel)).Needs(Permission.View);
        schedules.MapPost("", async (ScheduleRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var schedule = new Schedule { Title = "" };
            await FillAsync(schedule, request, db, cancel);
            db.Schedules.Add(schedule);
            audit.Add("schedule.created", "schedule", schedule.Id, schedule.Title);
            await db.SaveChangesAsync(cancel);
            return new Created(schedule.Id);
        }).Needs(Permission.Audit);
        schedules.MapPut("/{id:guid}", async (Guid id, ScheduleRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var schedule = await db.Schedules.SingleOrDefaultAsync(s => s.Id == id, cancel) ?? throw AppException.NotFound();
            await FillAsync(schedule, request, db, cancel);
            audit.Add("schedule.changed", "schedule", schedule.Id, schedule.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
        schedules.MapDelete("/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var schedule = await db.Schedules.SingleOrDefaultAsync(s => s.Id == id, cancel) ?? throw AppException.NotFound();
            db.Schedules.Remove(schedule);
            audit.Add("schedule.deleted", "schedule", schedule.Id, schedule.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
    }

    private static async Task<Template> FindAsync(AuditDb db, Guid id, CancellationToken cancel) =>
        await db.Templates.Include(t => t.Controls).ThenInclude(c => c.Category).SingleOrDefaultAsync(t => t.Id == id, cancel) ?? throw AppException.NotFound();

    private static async Task<List<TemplateControl>> ControlsAsync(AuditDb db, List<ControlRequest>? requests, CancellationToken cancel)
    {
        if (requests is not { Count: > 0 and <= MaxControls })
        {
            throw AppException.Invalid("controls", $"A template has from 1 to {MaxControls} controls.");
        }
        var categories = await db.Categories.Select(c => c.Id).ToListAsync(cancel);
        var controls = requests.Select((c, i) => new TemplateControl
        {
            CategoryId = categories.Contains(c.CategoryId) ? c.CategoryId : throw AppException.Invalid("categoryId", "Unknown category."),
            Code = Check.Required(c.Code, "code", 30),
            Title = Check.Required(c.Title, "title", 300),
            Guidance = Check.Optional(c.Guidance, "guidance", 4000),
            Weight = Check.Range(c.Weight, "weight", 1, 5),
            EvidenceRequired = c.EvidenceRequired,
            SortOrder = i,
            Frameworks = [.. (c.Frameworks ?? []).Take(20).Select(f => new FrameworkRef { Framework = Check.Required(f.Framework, "framework", 80), Reference = Check.Required(f.Reference, "reference", 80) })],
        }).ToList();
        return controls.GroupBy(c => c.Code, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1) is { } twice
            ? throw AppException.Invalid("code", $"The code {twice.Key} is there twice.") : controls;
    }

    /// <summary>Categories that the organisation does not have are created.</summary>
    private static async Task<Created> ImportFileAsync(TemplateFile file, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        if (file.Format != FileFormat || file.Version != 1)
        {
            throw AppException.File("template_version", $"Only {FileFormat} files of version 1 are supported.", ("version", "1"));
        }
        if (file.Controls is not { Count: > 0 and <= MaxControls })
        {
            throw AppException.Invalid("controls", $"A template has from 1 to {MaxControls} controls.");
        }
        var categories = await db.Categories.ToListAsync(cancel);
        foreach (var control in file.Controls)
        {
            if (categories.All(c => c.Key != control.CategoryKey))
            {
                var category = new Category { Key = Check.Required(control.CategoryKey, "categoryKey", 60), Name = Check.Required(control.CategoryName, "categoryName", 120), SortOrder = categories.Count };
                categories.Add(category);
                db.Categories.Add(category);
            }
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.SaveChangesAsync(cancel);
        var template = new Template { Name = Check.Required(file.Name, "name", 160), Description = Check.Optional(file.Description, "description", 1000), CreatedAt = clock.UtcNow(), UpdatedAt = clock.UtcNow() };
        template.Controls = await ControlsAsync(db, [.. file.Controls.Select(c => new ControlRequest(categories.First(x => x.Key == c.CategoryKey).Id, c.Code, c.Title, c.Guidance, c.Weight, c.EvidenceRequired, c.Frameworks))], cancel);
        db.Templates.Add(template);
        audit.Add("template.imported", "template", template.Id, template.Name);
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return new Created(template.Id);
    }

    private static async Task FillAsync(Schedule schedule, ScheduleRequest request, AuditDb db, CancellationToken cancel)
    {
        schedule.Title = Check.Required(request.Title, "title", 200);
        schedule.TemplateId = await db.Templates.AnyAsync(t => t.Id == request.TemplateId, cancel) ? request.TemplateId : throw AppException.Invalid("templateId", "Unknown template.");
        schedule.LeadId = await db.MemberAsync(request.LeadId, "leadId", cancel);
        schedule.IntervalMonths = Check.Range(request.IntervalMonths, "intervalMonths", 1, 36);
        schedule.NextDueOn = Common.CheckDate(request.NextDueOn, "nextDueOn")!.Value;
        schedule.LeadDays = Check.Range(request.LeadDays, "leadDays", 0, 90);
        schedule.Enabled = request.Enabled;
    }
}
