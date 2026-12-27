using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

/// <summary>The outgoing webhook of an organisation. There is none until an administrator makes it.</summary>
public static class WebhookEndpoints
{
    /// <param name="SecretCreatedAt">Null when there is no webhook yet. The secret itself is never told again.</param>
    public sealed record WebhookView(string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, DateTime? SecretCreatedAt);
    /// <param name="Secret">Only for a new webhook: the secret that the receiver gave. Without it the server makes one.</param>
    public sealed record WebhookRequest(string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, string? Secret);
    public sealed record SecretRequest(string? Secret);
    /// <param name="Secret">The secret that the server made, shown this once. Null when it was given or did not change.</param>
    public sealed record NewSecret(string? Secret);
    public sealed record DeliveryRow(Guid Id, string Event, string Subject, DeliveryStatus Status, int Attempts, int? HttpStatus, string? Error, bool ReportLeftOut, DateTime CreatedAt, DateTime? LastAttemptAt, DateTime? NextAttemptAt);

    public static void Map(RouteGroupBuilder org)
    {
        var group = org.MapGroup("/webhook").WithTags("Webhook");
        group.MapGet("", async (AuditDb db, CancellationToken cancel) => await db.Webhooks
            .Select(w => new WebhookView(w.Url, w.Enabled, w.AssessmentCompleted, w.RiskCritical, w.IncludeReport, w.SecretCreatedAt)).SingleOrDefaultAsync(cancel)
            ?? new WebhookView("", false, false, false, false, null)).Needs(Permission.Manage);
        group.MapPut("", SaveAsync).Needs(Permission.Manage).WithSummary("Make or change the webhook");
        group.MapPost("/secret", async (SecretRequest request, AuditDb db, Tenant tenant, AuditLog audit, IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancel) =>
        {
            var webhook = await FindAsync(db, cancel);
            var made = SetSecret(webhook, request.Secret, tenant, protection, clock);
            audit.Add("webhook.secret_changed", "webhook", webhook.Id, Host(webhook));
            await db.SaveChangesAsync(cancel);
            return new NewSecret(made);
        }).Needs(Permission.Manage).WithSummary("Change the secret");
        group.MapDelete("", async (AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var webhook = await FindAsync(db, cancel);
            db.Webhooks.Remove(webhook);
            audit.Add("webhook.deleted", "webhook", webhook.Id, Host(webhook));
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage).WithSummary("Delete the webhook, its waiting events and its history");
        group.MapPost("/test", async (AuditDb db, WebhookOutbox outbox, WebhookSender sender, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var webhook = await FindAsync(db, cancel);
            var delivery = await outbox.TestAsync(webhook, cancel);
            // Marked as being sent from the beginning, so that the background job does not take it too.
            (delivery.Attempts, delivery.LastAttemptAt, delivery.NextAttemptAt) = (1, delivery.CreatedAt, delivery.CreatedAt + WebhookSender.Lease);
            audit.Add("webhook.tested", "webhook", webhook.Id, Host(webhook));
            await db.SaveChangesAsync(cancel);
            await sender.AttemptAsync(delivery, cancel);
            return Row(delivery);
        }).RequireRateLimiting("ingest").Needs(Permission.Manage).WithSummary("Send a test event now, also when the webhook is off");
        group.MapGet("/deliveries", async (int? page, int? pageSize, AuditDb db, CancellationToken cancel) => await db.WebhookDeliveries.OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .Select(d => new DeliveryRow(d.Id, d.Event, d.Subject, d.Status, d.Attempts, d.HttpStatus, d.Error, d.ReportLeftOut, d.CreatedAt, d.LastAttemptAt, d.NextAttemptAt)).PageAsync(page, pageSize, cancel)).Needs(Permission.Manage);
        group.MapPost("/deliveries/{id:guid}/retry", async (Guid id, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var delivery = await db.WebhookDeliveries.Include(d => d.Webhook).SingleOrDefaultAsync(d => d.Id == id, cancel) ?? throw AppException.NotFound();
            if (delivery.Status != DeliveryStatus.Failed || delivery.Event == WebhookOutbox.Test)
            {
                throw AppException.Conflict("status", "Only an event that failed can be sent again.");
            }
            if (!delivery.Webhook!.Enabled)
            {
                throw AppException.Conflict("webhook_off", "The webhook is off.");
            }
            // The id stays, so a receiver that got it after all does not handle it twice.
            (delivery.Status, delivery.Attempts, delivery.NextAttemptAt, delivery.Error, delivery.HttpStatus) = (DeliveryStatus.Pending, 0, clock.UtcNow(), null, null);
            audit.Add("webhook.retried", "webhook", delivery.WebhookId, delivery.Subject);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage).WithSummary("Send a failed event again");
    }

    private static DeliveryRow Row(WebhookDelivery d) => new(d.Id, d.Event, d.Subject, d.Status, d.Attempts, d.HttpStatus, d.Error, d.ReportLeftOut, d.CreatedAt, d.LastAttemptAt, d.NextAttemptAt);

    private static async Task<Webhook> FindAsync(AuditDb db, CancellationToken cancel) => await db.Webhooks.SingleOrDefaultAsync(cancel) ?? throw AppException.NotFound();

    /// <summary>For the audit log. The rest of an address can have a key in it.</summary>
    private static string Host(Webhook webhook) => new Uri(webhook.Url).Host;

    private static async Task<NewSecret> SaveAsync(WebhookRequest request, AuditDb db, Tenant tenant, AuditLog audit, OutboundGate gate, IDataProtectionProvider protection, TimeProvider clock, CancellationToken cancel)
    {
        var url = Check.Required(request.Url, "url", 500);
        if (gate.Problem(url, out _) is { } problem)
        {
            throw problem;
        }
        if (request is { Enabled: true, AssessmentCompleted: false, RiskCritical: false })
        {
            throw AppException.Invalid("enabled", "Choose at least one event.");
        }
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.LockOrganizationAsync(tenant, cancel);
        var webhook = await db.Webhooks.SingleOrDefaultAsync(cancel);
        var isNew = webhook is null;
        string? made = null;
        if (webhook is null)
        {
            webhook = new Webhook { Url = url, Secret = "" };
            made = SetSecret(webhook, request.Secret, tenant, protection, clock);
            db.Webhooks.Add(webhook);
        }
        (webhook.Url, webhook.Enabled, webhook.AssessmentCompleted, webhook.RiskCritical, webhook.IncludeReport) = (url, request.Enabled, request.AssessmentCompleted, request.RiskCritical, request.IncludeReport);
        audit.Add(isNew ? "webhook.created" : "webhook.changed", "webhook", webhook.Id, $"{Host(webhook)}, {{webhookState.{(webhook.Enabled ? "on" : "off")}}}");
        await db.SaveChangesAsync(cancel);
        await transaction.CommitAsync(cancel);
        return new NewSecret(made);
    }

    /// <summary>Gives back the secret when the server made it, to be shown once.</summary>
    private static string? SetSecret(Webhook webhook, string? given, Tenant tenant, IDataProtectionProvider protection, TimeProvider clock)
    {
        var text = Check.Optional(given, "secret", 500);
        if (text.Length > 0 && !WebhookSignature.IsSecret(text))
        {
            throw AppException.Invalid("secret", "The secret must be at least 16 bytes in base64.");
        }
        var secret = text.Length > 0 ? text : WebhookSignature.NewSecret();
        webhook.Secret = WebhookSignature.Protector(protection, tenant.OrganizationId!.Value).Protect(secret);
        webhook.SecretCreatedAt = clock.UtcNow();
        return text.Length > 0 ? null : secret;
    }
}
