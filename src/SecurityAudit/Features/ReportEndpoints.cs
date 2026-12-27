using System.Text.Json;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Reports;

namespace SecurityAudit.Features;

public static class ReportEndpoints
{
    public static void Map(RouteGroupBuilder org)
    {
        JsonSerializerOptions? indented = null;
        org.MapGet("/reports/{kind}", async (string kind, string? format, Guid? assessmentId, Guid? compareToId, string? language, bool? redact, string? categories, bool? frameworks,
            ReportBuilder builder, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, IOptions<JsonOptions> json, CancellationToken cancel) =>
        {
            if (!ReportBuilder.Kinds.Contains(kind))
            {
                throw AppException.NotFound();
            }
            format ??= "pdf";
            if (format is not ("pdf" or "csv" or "json"))
            {
                throw AppException.Invalid("format", "The format is pdf, csv or json.");
            }
            var user = current.Required;
            var request = new ReportRequest(kind, assessmentId, compareToId, Check.Language(language ?? user.Language), redact ?? true,
                (categories ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), frameworks ?? true);
            var report = await builder.BuildAsync(request, user.Name, cancel);
            var (content, type) = format switch
            {
                "pdf" => (PdfReport.Render(report), "application/pdf"),
                "csv" => (CsvReport.Render(report), "text/csv; charset=utf-8"),
                _ => (JsonSerializer.SerializeToUtf8Bytes(report, indented ??= new JsonSerializerOptions(json.Value.SerializerOptions) { WriteIndented = true }), "application/json"),
            };
            audit.Add("report.exported", "report", null, $"{{reportKind.{kind}}}, {format.ToUpperInvariant()}{(request.Redact ? "" : " ({report.notRedacted})")}");
            await db.SaveChangesAsync(cancel);
            return Results.File(content, type, $"{new ReportTexts(report.Language).FileName(kind)}-{report.GeneratedAt:yyyy-MM-dd}.{format}");
        }).WithTags("Reports").Needs(Permission.View).Produces(200, contentType: "application/octet-stream").WithSummary("Download a report as PDF, CSV or JSON");
    }
}
