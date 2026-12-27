using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Files;
using SecurityAudit.Reports;

namespace SecurityAudit.Features;

public static class EvidenceEndpoints
{
    public sealed record EvidenceRow(Guid Id, string Title, Person? Owner, DateOnly CollectedOn, DateOnly? ExpiresOn, string State, int Versions, string FileName, long Size, int Controls, int Risks);
    public sealed record VersionView(Guid Id, int Number, string FileName, long Size, string Sha256, bool Encrypted, string Note, string? UploadedBy, DateTime UploadedAt, bool Redactable);
    public sealed record ControlLink(Guid AssessmentId, string AssessmentTitle, Guid ItemId, string Code, string Title);
    public sealed record RiskLink(Guid Id, int Number, string Title);
    public sealed record EvidenceView(Guid Id, string Title, string Description, Person? Owner, DateOnly CollectedOn, DateOnly? ExpiresOn, string State, uint RowVersion,
        IReadOnlyList<VersionView> Versions, IReadOnlyList<ControlLink> Controls, IReadOnlyList<RiskLink> Risks);
    public sealed record EvidenceChange(string Title, string? Description, Guid? OwnerId, DateOnly CollectedOn, DateOnly? ExpiresOn, uint RowVersion);

    /// <summary>Evidence that expires within this many days is shown as expiring.</summary>
    public const int ExpiringDays = 30;

    public static void Map(RouteGroupBuilder org)
    {
        var group = org.MapGroup("/evidence").WithTags("Evidence");
        group.MapGet("", ListAsync).Needs(Permission.View);
        group.MapGet("/{id:guid}", ViewAsync).Needs(Permission.View);
        // Uploads need the anti-forgery header like every change, so the form token of ASP.NET Core is not used.
        group.MapPost("", CreateAsync).DisableAntiforgery().Needs(Permission.Contribute);
        group.MapPost("/{id:guid}/versions", async (Guid id, IFormFile file, [FromForm] string? note, [FromForm] DateOnly? collectedOn, [FromForm] DateOnly? expiresOn,
            AuditDb db, Tenant tenant, FileStore files, CurrentUser current, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var evidence = await db.Evidence.SingleOrDefaultAsync(e => e.Id == id, cancel) ?? throw AppException.NotFound();
            var content = await files.ReadUploadAsync(file, cancel);
            evidence.CollectedOn = Common.CheckDate(collectedOn, "collectedOn") ?? clock.Today();
            evidence.ExpiresOn = CheckExpiry(evidence.CollectedOn, expiresOn);
            // Marks the row changed even when the dates are the same, so that two uploads at the same moment do not take the same number.
            db.Entry(evidence).Property(e => e.CollectedOn).IsModified = true;
            var number = await db.EvidenceVersions.Where(v => v.EvidenceId == id).MaxAsync(v => (int?)v.Number, cancel) ?? 0;
            await AddVersionAsync(db, tenant, files, evidence, number + 1, file.FileName, content, Check.Optional(note, "note", 500), current.User?.Id, clock.UtcNow(), cancel);
            audit.Add("evidence.version_added", "evidence", id, $"{evidence.Title} (v{number + 1})");
            await db.SaveChangesAsync(cancel);
        }).DisableAntiforgery().Needs(Permission.Contribute);
        group.MapPut("/{id:guid}", async (Guid id, EvidenceChange request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var evidence = await db.Evidence.SingleOrDefaultAsync(e => e.Id == id, cancel) ?? throw AppException.NotFound();
            db.Expect(evidence, request.RowVersion);
            evidence.Title = Check.Required(request.Title, "title", 200);
            evidence.Description = Check.Optional(request.Description, "description", 4000);
            evidence.OwnerId = await db.MemberAsync(request.OwnerId, "ownerId", cancel);
            evidence.CollectedOn = Common.CheckDate(request.CollectedOn, "collectedOn")!.Value;
            evidence.ExpiresOn = CheckExpiry(evidence.CollectedOn, request.ExpiresOn);
            audit.Add("evidence.changed", "evidence", id, evidence.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
        group.MapDelete("/{id:guid}", async (Guid id, AuditDb db, Tenant tenant, FileStore files, AuditLog audit, CancellationToken cancel) =>
        {
            var evidence = await db.Evidence.Include(e => e.Versions).SingleOrDefaultAsync(e => e.Id == id, cancel) ?? throw AppException.NotFound();
            var versions = evidence.Versions.Select(v => v.Id).ToList();
            db.Evidence.Remove(evidence);
            audit.Add("evidence.deleted", "evidence", id, evidence.Title);
            await db.SaveChangesAsync(cancel);
            files.Delete(tenant.OrganizationId!.Value, versions);
        }).Needs(Permission.Audit);
        group.MapGet("/{id:guid}/versions/{version:guid}/file", DownloadAsync).Needs(Permission.View).Produces(200, contentType: "application/octet-stream");
    }

    private static async Task<Paged<EvidenceRow>> ListAsync(string? search, string? state, Guid? ownerId, string? sort, bool? descending, int? page, int? pageSize, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var soon = today.AddDays(ExpiringDays);
        var pattern = Common.Pattern(search);
        var down = descending ?? false;
        var query = db.Evidence
            .Where(e => pattern == null || EF.Functions.ILike(e.Title, pattern, Common.EscapeCharacter) || EF.Functions.ILike(e.Description, pattern, Common.EscapeCharacter) || e.Versions.Any(v => EF.Functions.ILike(v.FileName, pattern, Common.EscapeCharacter)))
            .Where(e => ownerId == null || e.OwnerId == ownerId);
        query = state switch
        {
            null or "" => query,
            "expired" => query.Where(e => e.ExpiresOn < today),
            "expiring" => query.Where(e => e.ExpiresOn >= today && e.ExpiresOn <= soon),
            "valid" => query.Where(e => e.ExpiresOn == null || e.ExpiresOn > soon),
            "unlinked" => query.Where(e => e.Links.Count == 0 && e.RiskLinks.Count == 0),
            _ => throw AppException.Invalid("state", "Unknown state."),
        };
        var sorted = sort switch
        {
            "title" => query.Sort(e => e.Title, down),
            "collectedOn" => query.Sort(e => e.CollectedOn, down),
            "expiresOn" => query.Sort(e => e.ExpiresOn, down),
            null or "createdAt" => query.Sort(e => e.CreatedAt, descending ?? true),
            _ => throw AppException.Invalid("sort", "Unknown sort."),
        };
        var rows = await sorted.ThenBy(e => e.Id).Select(e => new
        {
            e.Id,
            e.Title,
            Owner = e.Owner == null ? null : new Person(e.Owner.Id, e.Owner.Name),
            e.CollectedOn,
            e.ExpiresOn,
            Versions = e.Versions.Count,
            Latest = e.Versions.OrderByDescending(v => v.Number).Select(v => new { v.FileName, v.Size }).First(),
            Controls = e.Links.Count,
            Risks = e.RiskLinks.Count,
        }).PageAsync(page, pageSize, cancel);
        return new Paged<EvidenceRow>([.. rows.Items.Select(e => new EvidenceRow(e.Id, e.Title, e.Owner, e.CollectedOn, e.ExpiresOn, State(e.ExpiresOn, today), e.Versions, e.Latest.FileName, e.Latest.Size, e.Controls, e.Risks))],
            rows.Total, rows.Page, rows.PageSize);
    }

    public static string State(DateOnly? expires, DateOnly today) => expires < today ? "expired" : expires <= today.AddDays(ExpiringDays) ? "expiring" : "valid";

    private static async Task<EvidenceView> ViewAsync(Guid id, AuditDb db, TimeProvider clock, CancellationToken cancel)
    {
        var e = await db.Evidence.AsNoTracking().AsSplitQuery().Include(x => x.Owner).Include(x => x.Versions).ThenInclude(v => v.UploadedBy).Include(x => x.Links).ThenInclude(l => l.Item!.Assessment)
            .Include(x => x.RiskLinks).ThenInclude(l => l.Risk).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
        return new EvidenceView(e.Id, e.Title, e.Description, e.Owner is null ? null : new Person(e.Owner.Id, e.Owner.Name), e.CollectedOn, e.ExpiresOn, State(e.ExpiresOn, clock.Today()), e.RowVersion,
            [.. e.Versions.OrderByDescending(v => v.Number).Select(v => new VersionView(v.Id, v.Number, v.FileName, v.Size, v.Sha256, v.Encrypted, v.Note, v.UploadedBy?.Name, v.UploadedAt, FileStore.IsText(v.FileName)))],
            [.. e.Links.Select(l => new ControlLink(l.Item!.AssessmentId, l.Item.Assessment!.Title, l.ItemId, l.Item.Code, l.Item.Title)).OrderBy(l => l.AssessmentTitle).ThenBy(l => l.Code)],
            [.. e.RiskLinks.Select(l => new RiskLink(l.RiskId, l.Risk!.Number, l.Risk.Title)).OrderBy(r => r.Number)]);
    }

    /// <summary>An upload can attach the evidence to a control or a risk at once.</summary>
    private static async Task<Created> CreateAsync(IFormFile file, [FromForm] string? title, [FromForm] string? description, [FromForm] Guid? ownerId, [FromForm] DateOnly? collectedOn, [FromForm] DateOnly? expiresOn,
        [FromForm] Guid? itemId, [FromForm] Guid? riskId, AuditDb db, Tenant tenant, FileStore files, CurrentUser current, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        var content = await files.ReadUploadAsync(file, cancel);
        var collected = Common.CheckDate(collectedOn, "collectedOn") ?? clock.Today();
        var evidence = new Evidence
        {
            Title = Check.Optional(title, "title", 200) is { Length: > 0 } text ? text : FileStore.CleanName(file.FileName),
            Description = Check.Optional(description, "description", 4000),
            OwnerId = await db.MemberAsync(ownerId ?? current.Required.Id, "ownerId", cancel),
            CollectedOn = collected,
            ExpiresOn = CheckExpiry(collected, expiresOn),
            CreatedAt = clock.UtcNow(),
        };
        if (itemId is { } item)
        {
            if (!await db.Items.AnyAsync(i => i.Id == item && i.Assessment!.Status != AssessmentStatus.Completed, cancel))
            {
                throw AppException.Invalid("itemId", "Unknown control, or the assessment is completed.");
            }
            evidence.Links.Add(new EvidenceLink { ItemId = item });
        }
        if (riskId is { } risk)
        {
            if (!await db.Risks.AnyAsync(r => r.Id == risk, cancel))
            {
                throw AppException.Invalid("riskId", "Unknown risk.");
            }
            evidence.RiskLinks.Add(new RiskEvidence { RiskId = risk });
        }
        db.Evidence.Add(evidence);
        await AddVersionAsync(db, tenant, files, evidence, 1, file.FileName, content, "", current.Required.Id, clock.UtcNow(), cancel);
        audit.Add("evidence.created", "evidence", evidence.Id, evidence.Title);
        await db.SaveChangesAsync(cancel);
        return new Created(evidence.Id);
    }

    public static DateOnly? CheckExpiry(DateOnly collected, DateOnly? expires) =>
        Common.CheckDate(expires, "expiresOn") < collected ? throw AppException.Invalid("expiresOn", "The expiry date is before the collection date.") : expires;

    public static async Task AddVersionAsync(AuditDb db, Tenant tenant, FileStore files, Evidence evidence, int number, string fileName, byte[] content, string note, Guid? user, DateTime now, CancellationToken cancel)
    {
        var id = Guid.CreateVersion7();
        var stored = await files.SaveAsync(tenant.OrganizationId!.Value, id, fileName, content, cancel);
        db.EvidenceVersions.Add(new EvidenceVersion
        {
            Id = id,
            EvidenceId = evidence.Id,
            Number = number,
            FileName = stored.FileName,
            ContentType = stored.ContentType,
            Size = stored.Size,
            Sha256 = stored.Sha256,
            Encrypted = stored.Encrypted,
            Note = note,
            UploadedById = user,
            UploadedAt = now,
        });
    }

    /// <summary>The file as a download. With redacted=true a text file comes with its sensitive information replaced.</summary>
    private static async Task<IResult> DownloadAsync(Guid id, Guid version, bool? redacted, HttpContext http, AuditDb db, Tenant tenant, CurrentUser current, FileStore files, AuditLog audit, CancellationToken cancel)
    {
        var v = await db.EvidenceVersions.Include(x => x.Evidence).SingleOrDefaultAsync(x => x.Id == version && x.EvidenceId == id, cancel) ?? throw AppException.NotFound();
        var content = await files.ReadAsync(tenant.OrganizationId!.Value, v.Id, v.Sha256, v.Encrypted, cancel);
        var name = v.FileName;
        if (redacted == true)
        {
            if (!FileStore.IsText(v.FileName))
            {
                throw AppException.Conflict("not_text", "Only text files can be redacted.");
            }
            var language = current.Required.Language;
            var settings = (await db.CurrentOrganizationAsync(tenant, cancel)).Settings;
            content = Encoding.UTF8.GetBytes(Redactor.All(Encoding.UTF8.GetString(content), settings.RedactionTerms, language));
            name = $"{Path.GetFileNameWithoutExtension(name)}-{(language == "fi" ? "peitetty" : "redacted")}{Path.GetExtension(name)}";
        }
        audit.Add(redacted == true ? "evidence.downloaded_redacted" : "evidence.downloaded", "evidence", id, $"{v.Evidence!.Title} (v{v.Number})");
        await db.SaveChangesAsync(cancel);
        // Never shown in the browser, whatever the file claims to be.
        http.Response.Headers.ContentSecurityPolicy = "sandbox; default-src 'none'";
        return Results.File(content, "application/octet-stream", name);
    }
}
