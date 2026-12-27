using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Files;
using SecurityAudit.Imports;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

public static class ImportEndpoints
{
    public sealed record AdapterView(string Key, IReadOnlyList<string> Versions, string CategoryKey);
    public sealed record FindingView(Guid? Id, Severity Severity, string Code, string Title, string Detail, string CategoryKey, FindingStatus Status, Guid? RiskId);
    public sealed record Preview(string Adapter, string FormatVersion, string? ToolVersion, string Title, string Outcome, IReadOnlyDictionary<string, string> Facts, string CategoryKey, IReadOnlyList<FindingView> Findings, DateTime? ImportedBefore);
    public sealed record ImportRow(Guid Id, string Adapter, string FormatVersion, string FileName, string Outcome, int Findings, int NewFindings, string? ImportedBy, DateTime ImportedAt);
    public sealed record ImportView(Guid Id, string Adapter, string FormatVersion, string? ToolVersion, string FileName, string Sha256, string Outcome, IReadOnlyDictionary<string, string> Facts, Guid? EvidenceId, string? EvidenceTitle,
        string? ImportedBy, DateTime ImportedAt, IReadOnlyList<FindingView> Findings);
    public sealed record FindingRisk(string Title, string? Description, int Likelihood, int Impact, Guid? OwnerId, DateOnly? DueOn, string? Remediation);
    public sealed record FindingStatusRequest(FindingStatus Status);

    public static void Map(RouteGroupBuilder org, RouteGroupBuilder api)
    {
        var group = org.MapGroup("/imports").WithTags("Imports");
        group.MapGet("/adapters", (ImportReader reader) => reader.Adapters.Select(a => new AdapterView(a.Key, a.Versions, a.CategoryKey)).ToList()).Needs(Permission.View);
        group.MapGet("", async (string? adapter, int? page, int? pageSize, AuditDb db, CancellationToken cancel) => await db.Imports.Where(i => adapter == null || i.Adapter == adapter)
            .OrderByDescending(i => i.ImportedAt).ThenBy(i => i.Id).Select(i => new ImportRow(i.Id, i.Adapter, i.FormatVersion, i.FileName, i.Outcome, i.Findings.Count,
                i.Findings.Count(f => f.Status == FindingStatus.New), i.TokenName ?? i.ImportedBy!.Name, i.ImportedAt)).PageAsync(page, pageSize, cancel)).Needs(Permission.View);
        group.MapGet("/{id:guid}", async (Guid id, AuditDb db, CancellationToken cancel) =>
        {
            var i = await db.Imports.AsNoTracking().Include(x => x.Findings).Include(x => x.Evidence).Include(x => x.ImportedBy).SingleOrDefaultAsync(x => x.Id == id, cancel) ?? throw AppException.NotFound();
            return new ImportView(i.Id, i.Adapter, i.FormatVersion, i.ToolVersion, i.FileName, i.Sha256, i.Outcome, i.Facts, i.EvidenceId, i.Evidence?.Title, i.TokenName ?? i.ImportedBy?.Name, i.ImportedAt,
                [.. i.Findings.OrderBy(f => f.SortOrder).Select(f => new FindingView(f.Id, f.Severity, f.Code, f.Title, f.Detail, f.CategoryKey, f.Status, f.RiskId))]);
        }).Needs(Permission.View);
        // Reads the file and saves nothing.
        group.MapPost("/preview", async (IFormFile file, [FromForm] string? adapter, ImportReader reader, FileStore files, AuditDb db, Tenant tenant, TimeProvider clock, CancellationToken cancel) =>
        {
            var content = await files.ReadUploadAsync(file, cancel);
            var report = reader.Read(content, adapter, clock.Today(), (await db.CurrentOrganizationAsync(tenant, cancel)).Language);
            var hash = Convert.ToHexStringLower(SHA256.HashData(content));
            var before = await db.Imports.Where(i => i.Sha256 == hash).OrderByDescending(i => i.ImportedAt).Select(i => (DateTime?)i.ImportedAt).FirstOrDefaultAsync(cancel);
            return new Preview(report.Adapter, report.FormatVersion, report.ToolVersion, report.Title, report.Outcome, report.Facts, reader.Adapters.Single(a => a.Key == report.Adapter).CategoryKey,
                [.. report.Findings.Select(f => new FindingView(null, f.Severity, f.Code, f.Title, f.Detail, f.CategoryKey, FindingStatus.New, null))], before);
        }).DisableAntiforgery().Needs(Permission.Contribute);
        group.MapPost("", async (IFormFile file, [FromForm] string? adapter, [FromForm] DateOnly? expiresOn, [FromForm] Guid[]? itemIds, [FromForm] bool? again,
            ImportService imports, CurrentUser current, CancellationToken cancel) =>
            new Created((await imports.ImportAsync(file, adapter, expiresOn, itemIds ?? [], again == true, current.Required.Id, null, cancel)).Id)).DisableAntiforgery().Needs(Permission.Contribute);
        group.MapPut("/{id:guid}/findings/{finding:guid}", async (Guid id, Guid finding, FindingStatusRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var f = await db.Findings.SingleOrDefaultAsync(x => x.Id == finding && x.ImportId == id, cancel) ?? throw AppException.NotFound();
            if (f.Status == FindingStatus.RiskCreated || request.Status is not (FindingStatus.New or FindingStatus.Dismissed))
            {
                throw AppException.Conflict("status", "The finding already has a risk.");
            }
            f.Status = request.Status;
            audit.Add(request.Status == FindingStatus.Dismissed ? "finding.dismissed" : "finding.restored", "import", id, f.Title);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Contribute);
        group.MapPost("/{id:guid}/findings/{finding:guid}/risk", async (Guid id, Guid finding, FindingRisk request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, WebhookOutbox webhooks, TimeProvider clock, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            await db.LockOrganizationAsync(tenant, cancel);
            var f = await db.Findings.SingleOrDefaultAsync(x => x.Id == finding && x.ImportId == id, cancel) ?? throw AppException.NotFound();
            if (f.Status == FindingStatus.RiskCreated)
            {
                throw AppException.Conflict("status", "The finding already has a risk.");
            }
            var category = await db.Categories.Where(c => c.Key == f.CategoryKey).Select(c => (Guid?)c.Id).SingleOrDefaultAsync(cancel);
            var risk = await RiskEndpoints.NewRiskAsync(new RiskEndpoints.RiskRequest(request.Title, request.Description, category, request.Likelihood, request.Impact, request.OwnerId, request.DueOn, request.Remediation, null),
                db, tenant, current, audit, webhooks, clock, cancel);
            // The report itself becomes an attachment of the risk.
            if (await db.Imports.Where(i => i.Id == id).Select(i => i.EvidenceId).SingleAsync(cancel) is { } evidence)
            {
                risk.Attachments.Add(new RiskEvidence { EvidenceId = evidence });
            }
            f.Status = FindingStatus.RiskCreated;
            f.RiskId = risk.Id;
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
            return new Created(risk.Id);
        }).Needs(Permission.Contribute);
        group.MapDelete("/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var import = await db.Imports.SingleOrDefaultAsync(i => i.Id == id, cancel) ?? throw AppException.NotFound();
            db.Imports.Remove(import);
            audit.Add("import.deleted", "import", id, import.FileName);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);

        // For the organisation's own tools, such as a scheduled job. The token chooses the organisation and allows nothing else.
        api.MapPost("/ingest", async (IFormFile file, [FromForm] string? adapter, HttpContext http, AuditDb db, Tenant tenant, ImportService imports, TimeProvider clock, CancellationToken cancel) =>
        {
            var header = http.Request.Headers.Authorization.ToString();
            var hash = Secrets.Hash(header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : "");
            var now = clock.UtcNow();
            var token = await db.ImportTokens.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(t => t.TokenHash == hash && t.ExpiresAt > now, cancel)
                ?? throw new AppException(401, "token", "The import token is wrong or has expired.");
            tenant.Enter(token.OrganizationId, Role.Contributor);
            await db.ImportTokens.Where(t => t.Id == token.Id).ExecuteUpdateAsync(t => t.SetProperty(x => x.LastUsedAt, now), cancel);
            return new Created((await imports.ImportAsync(file, adapter, null, [], false, null, token.Name, cancel)).Id);
        }).DisableAntiforgery().AllowAnonymous().RequireRateLimiting("ingest").WithTags("Imports").WithSummary("Send a report with an import token (Authorization: Bearer)");
    }
}

public sealed class ImportService(ImportReader reader, FileStore files, AuditDb db, Tenant tenant, AuditLog audit, TimeProvider clock)
{
    /// <summary>Saves the original file as evidence, and its findings for review. No risk is created without a person's decision.</summary>
    public async Task<ImportRun> ImportAsync(IFormFile file, string? adapter, DateOnly? expiresOn, Guid[] items, bool again, Guid? user, string? token, CancellationToken cancel)
    {
        var content = await files.ReadUploadAsync(file, cancel);
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        var report = reader.Read(content, adapter, clock.Today(), organization.Language);
        var hash = Convert.ToHexStringLower(SHA256.HashData(content));
        if (!again && await db.Imports.AnyAsync(i => i.Sha256 == hash, cancel))
        {
            throw AppException.Conflict("imported_before", "The same file has been imported before.");
        }
        if (items.Length > 100 || await db.Items.CountAsync(i => items.Contains(i.Id) && i.Assessment!.Status != AssessmentStatus.Completed, cancel) != items.Distinct().Count())
        {
            throw AppException.Invalid("itemIds", "Unknown control, or the assessment is completed.");
        }
        var name = FileStore.CleanName(file.FileName);
        var today = clock.Today();
        // A date of the report is not trusted beyond reason: never in the future.
        var collected = report.DataFrom is { Year: >= 2000 } day && day <= today ? day : today;
        var evidence = new Evidence
        {
            Title = report.Title.Length > 0 ? report.Title : name,
            OwnerId = user,
            CollectedOn = collected,
            ExpiresOn = EvidenceEndpoints.CheckExpiry(collected, expiresOn),
            CreatedAt = clock.UtcNow(),
            Links = [.. items.Distinct().Select(i => new EvidenceLink { ItemId = i })],
        };
        db.Evidence.Add(evidence);
        await EvidenceEndpoints.AddVersionAsync(db, tenant, files, evidence, 1, name, content, "", user, clock.UtcNow(), cancel);
        var run = new ImportRun
        {
            Adapter = report.Adapter,
            FormatVersion = report.FormatVersion,
            ToolVersion = report.ToolVersion,
            FileName = name,
            Sha256 = hash,
            Outcome = report.Outcome,
            Facts = report.Facts.ToDictionary(),
            EvidenceId = evidence.Id,
            ImportedById = user,
            TokenName = token,
            ImportedAt = clock.UtcNow(),
            Findings = [.. report.Findings.Select((f, i) => new ImportFinding { Severity = f.Severity, Code = f.Code, Title = f.Title, Detail = f.Detail, CategoryKey = f.CategoryKey, SortOrder = i })],
        };
        db.Imports.Add(run);
        audit.Add("import.created", "import", run.Id, $"{{adapter.{report.Adapter}}}: {name}", actor: token);
        await db.SaveChangesAsync(cancel);
        return run;
    }
}
