using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Reports;

namespace SecurityAudit.Webhooks;

/// <summary>What a receiver gets: security-audit-event, version 1. See docs/webhooks.md.</summary>
public sealed record WebhookEvent(string Format, int Version, string Event, Guid Id, DateTime OccurredAt, WebhookOrganization Organization, WebhookAssessment? Assessment, WebhookRisk? Risk, ReportData? Report);
public sealed record WebhookOrganization(Guid Id, string Name);
public sealed record WebhookAssessment(Guid Id, string Title, AssessmentStatus Status);
public sealed record WebhookRisk(Guid Id, int Number, string Title, string? Category, int Likelihood, int Impact, int Score, Severity Severity, RiskStatus Status, DateOnly? DueOn);

/// <summary>
/// Puts an event to wait in the transaction of the change that it tells about: either both are saved or neither. Texts
/// that people have written go through the redaction of the reports, and there is no setting that turns it off.
/// </summary>
public sealed class WebhookOutbox(AuditDb db, Tenant tenant, CurrentUser current, ReportBuilder reports, IOptions<JsonOptions> json, TimeProvider clock)
{
    public const string AssessmentCompleted = "assessment.completed";
    public const string RiskCritical = "risk.critical";
    public const string Test = "webhook.test";
    /// <summary>AI Workflow Toolkit takes at most 1 MiB. A larger report is left out, and the event goes without it.</summary>
    public const int MaxBytes = 1_000_000;

    /// <summary>Call this after the completed assessment has been saved and before its transaction ends: the report is read from the database.</summary>
    public async Task AssessmentCompletedAsync(Assessment assessment, CancellationToken cancel)
    {
        var webhooks = await db.Webhooks.Where(w => w.Enabled && w.AssessmentCompleted).ToListAsync(cancel);
        if (webhooks.Count == 0)
        {
            return;
        }
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        var report = webhooks.Any(w => w.IncludeReport)
            ? await reports.BuildAsync(new ReportRequest("technical", assessment.Id, null, organization.Language, Redact: true, [], Frameworks: true), current.User?.Name ?? "", cancel) : null;
        foreach (var webhook in webhooks)
        {
            Add(webhook, organization, AssessmentCompleted, assessment.Title, new WebhookAssessment(assessment.Id, Clean(assessment.Title, organization), assessment.Status), null, webhook.IncludeReport ? report : null);
        }
    }

    /// <param name="before">The severity before the change, or null for a risk that was not open: a new, closed or accepted one.</param>
    public async Task RiskChangedAsync(Risk risk, Severity? before, CancellationToken cancel)
    {
        if (risk.Severity != Severity.Critical || before == Severity.Critical || risk.Status is RiskStatus.Closed or RiskStatus.Accepted
            || await db.Webhooks.Where(w => w.Enabled && w.RiskCritical).ToListAsync(cancel) is not { Count: > 0 } webhooks)
        {
            return;
        }
        var organization = await db.CurrentOrganizationAsync(tenant, cancel);
        var category = await db.Categories.Where(c => c.Id == risk.CategoryId).Select(c => c.Name).SingleOrDefaultAsync(cancel);
        var body = new WebhookRisk(risk.Id, risk.Number, Clean(risk.Title, organization), category, risk.Likelihood, risk.Impact, risk.Score, risk.Severity, risk.Status, risk.DueOn);
        foreach (var webhook in webhooks)
        {
            Add(webhook, organization, RiskCritical, $"R-{risk.Number} {risk.Title}", null, body, null);
        }
    }

    public async Task<WebhookDelivery> TestAsync(Webhook webhook, CancellationToken cancel) =>
        Add(webhook, await db.CurrentOrganizationAsync(tenant, cancel), Test, "", null, null, null);

    private WebhookDelivery Add(Webhook webhook, Organization organization, string name, string subject, WebhookAssessment? assessment, WebhookRisk? risk, ReportData? report)
    {
        var id = Guid.CreateVersion7();
        var now = clock.UtcNow();
        string Body(ReportData? content) => JsonSerializer.Serialize(new WebhookEvent("security-audit-event", 1, name, id, now, new WebhookOrganization(organization.Id, organization.Name), assessment, risk, content), json.Value.SerializerOptions);
        var body = Body(report);
        var tooLarge = report is not null && Encoding.UTF8.GetByteCount(body) > MaxBytes;
        var delivery = new WebhookDelivery { Id = id, WebhookId = webhook.Id, Event = name, Subject = subject, Body = tooLarge ? Body(null) : body, ReportLeftOut = tooLarge, CreatedAt = now, NextAttemptAt = now };
        db.WebhookDeliveries.Add(delivery);
        return delivery;
    }

    private static string Clean(string text, Organization organization) => Redactor.All(text, organization.Settings.RedactionTerms, organization.Language);
}

/// <summary>The signature TimestampedHmacSha256V1 of webhook-delivery-kit, and the secret behind it.</summary>
public static class WebhookSignature
{
    public const int MinSecretBytes = 16;

    public static string NewSecret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>The secret of the receiver is base64 of at least 16 bytes.</summary>
    public static bool IsSecret(string text) => Convert.TryFromBase64String(text, new byte[text.Length], out var length) && length >= MinSecretBytes;

    public static string Sign(string secret, string timestamp, string key, string name, string body) =>
        "v1=" + Convert.ToHexStringLower(HMACSHA256.HashData(Convert.FromBase64String(secret), Encoding.UTF8.GetBytes($"v1\n{timestamp}\n{key}\n{name}\n{body}")));

    /// <summary>Bound to the organisation: a value copied to the row of another one does not open.</summary>
    public static IDataProtector Protector(IDataProtectionProvider protection, Guid organization) => protection.CreateProtector("webhook", organization.ToString("N"));
}
