using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

/// <summary>
/// The outgoing webhooks of an organisation. There is none until an administrator makes one. /webhooks handles them all, and
/// /webhook only the oldest: it is from the time when there was only one, and other applications still use it.
/// </summary>
public static class WebhookEndpoints
{
    public const int MaxWebhooks = 5;

    /// <param name="SecretCreatedAt">Null when there is no webhook yet. The secret itself is never told again.</param>
    public sealed record WebhookView(string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, DateTime? SecretCreatedAt);
    /// <param name="Secret">Only for a new webhook: the secret that the receiver gave. Without it the server makes one.</param>
    public sealed record WebhookRequest(string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, string? Secret);
    /// <param name="FailedLately">Events that could not be delivered in the last seven days, without the tests.</param>
    public sealed record WebhookRow(Guid Id, string Name, string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, DateTime SecretCreatedAt, int FailedLately);
    /// <param name="Secret">Only for a new webhook: the secret that the receiver gave. Without it the server makes one.</param>
    public sealed record NamedWebhookRequest(string Name, string Url, bool Enabled, bool AssessmentCompleted, bool RiskCritical, bool IncludeReport, string? Secret);
    public sealed record SecretRequest(string? Secret);
    /// <param name="Secret">The secret that the server made, shown this once. Null when it was given or did not change.</param>
    public sealed record NewSecret(string? Secret);
    /// <param name="Secret">The secret that the server made, shown this once. Null when it was given.</param>
    public sealed record NewWebhook(Guid Id, string? Secret);
    public sealed record DeliveryRow(Guid Id, string Event, string Subject, DeliveryStatus Status, int Attempts, int? HttpStatus, string? Error, bool ReportLeftOut, DateTime CreatedAt, DateTime? LastAttemptAt, DateTime? NextAttemptAt);

    /// <summary>What the handlers of both addresses need.</summary>
    public sealed record Work(AuditDb Db, Tenant Tenant, AuditLog Audit, OutboundGate Gate, IDataProtectionProvider Protection, TimeProvider Clock, CancellationToken Cancel)
    {
        public Task<Webhook?> OldestAsync() => Db.Webhooks.OrderBy(w => w.Id).FirstOrDefaultAsync(Cancel);
        public async Task<Webhook> FirstAsync() => await OldestAsync() ?? throw AppException.NotFound();
        public async Task<Webhook> FindAsync(Guid id) => await Db.Webhooks.SingleOrDefaultAsync(w => w.Id == id, Cancel) ?? throw AppException.NotFound();
    }

    public static void Map(RouteGroupBuilder org)
    {
        var all = org.MapGroup("/webhooks").WithTags("Webhooks");
        all.MapGet("", ListAsync).Needs(Permission.Manage).WithSummary("The webhooks, the oldest first");
        all.MapPost("", async (NamedWebhookRequest request, [AsParameters] Work work) =>
        {
            Validate(request, work);
            await using var transaction = await work.Db.Database.BeginTransactionAsync(work.Cancel);
            await work.Db.LockOrganizationAsync(work.Tenant, work.Cancel);
            var made = await AddAsync(request, work);
            await transaction.CommitAsync(work.Cancel);
            return made;
        }).Needs(Permission.Manage).WithSummary("Make a webhook. An organisation can have five");
        all.MapPut("/{id:guid}", async (Guid id, NamedWebhookRequest request, [AsParameters] Work work) =>
        {
            Validate(request, work);
            await ChangeAsync(await work.FindAsync(id), request, work);
        }).Needs(Permission.Manage);
        all.MapDelete("/{id:guid}", async (Guid id, [AsParameters] Work work) => await DeleteAsync(await work.FindAsync(id), work)).Needs(Permission.Manage).WithSummary("Delete a webhook, its waiting events and its history");
        all.MapPost("/{id:guid}/secret", async (Guid id, SecretRequest request, [AsParameters] Work work) => await SecretAsync(await work.FindAsync(id), request, work)).Needs(Permission.Manage).WithSummary("Change the secret");
        all.MapPost("/{id:guid}/test", async (Guid id, [AsParameters] Work work, WebhookOutbox outbox, WebhookSender sender) => await TestAsync(await work.FindAsync(id), work, outbox, sender))
            .RequireRateLimiting("ingest").Needs(Permission.Manage).WithSummary("Send a test event now, also when the webhook is off");
        all.MapGet("/{id:guid}/deliveries", async (Guid id, Choice<DeliveryStatus>? status, int? page, int? pageSize, [AsParameters] Work work) =>
            await DeliveriesAsync((await work.FindAsync(id)).Id, status, page, pageSize, work)).Needs(Permission.Manage);
        all.MapPost("/{id:guid}/deliveries/{delivery:guid}/retry", async (Guid id, Guid delivery, [AsParameters] Work work) => await RetryAsync(await work.FindAsync(id), delivery, work)).Needs(Permission.Manage).WithSummary("Send a failed event again");

        var first = org.MapGroup("/webhook").WithTags("The first webhook");
        first.MapGet("", async ([AsParameters] Work work) => await work.OldestAsync() is { } w
            ? new WebhookView(w.Url, w.Enabled, w.AssessmentCompleted, w.RiskCritical, w.IncludeReport, w.SecretCreatedAt)
            : new WebhookView("", false, false, false, false, null)).Needs(Permission.Manage);
        first.MapPut("", async (WebhookRequest request, [AsParameters] Work work) =>
        {
            var named = new NamedWebhookRequest("Webhook", request.Url, request.Enabled, request.AssessmentCompleted, request.RiskCritical, request.IncludeReport, request.Secret);
            Validate(named, work);
            await using var transaction = await work.Db.Database.BeginTransactionAsync(work.Cancel);
            await work.Db.LockOrganizationAsync(work.Tenant, work.Cancel);
            string? made = null;
            if (await work.OldestAsync() is { } webhook)
            {
                await ChangeAsync(webhook, named with { Name = webhook.Name }, work);
            }
            else
            {
                made = (await AddAsync(named, work)).Secret;
            }
            await transaction.CommitAsync(work.Cancel);
            return new NewSecret(made);
        }).Needs(Permission.Manage).WithSummary("Make or change the webhook");
        first.MapPost("/secret", async (SecretRequest request, [AsParameters] Work work) => await SecretAsync(await work.FirstAsync(), request, work)).Needs(Permission.Manage).WithSummary("Change the secret");
        first.MapDelete("", async ([AsParameters] Work work) => await DeleteAsync(await work.FirstAsync(), work)).Needs(Permission.Manage).WithSummary("Delete the webhook, its waiting events and its history");
        first.MapPost("/test", async ([AsParameters] Work work, WebhookOutbox outbox, WebhookSender sender) => await TestAsync(await work.FirstAsync(), work, outbox, sender))
            .RequireRateLimiting("ingest").Needs(Permission.Manage).WithSummary("Send a test event now, also when the webhook is off");
        first.MapGet("/deliveries", async (Choice<DeliveryStatus>? status, int? page, int? pageSize, [AsParameters] Work work) =>
            await DeliveriesAsync((await work.OldestAsync())?.Id, status, page, pageSize, work)).Needs(Permission.Manage);
        first.MapPost("/deliveries/{id:guid}/retry", async (Guid id, [AsParameters] Work work) => await RetryAsync(await work.FirstAsync(), id, work)).Needs(Permission.Manage).WithSummary("Send a failed event again");
    }

    /// <summary>Events that could not be delivered in the last seven days. A failed test does not count: the one who pressed the button saw it.</summary>
    public static IQueryable<WebhookDelivery> FailedLately(this IQueryable<WebhookDelivery> deliveries, TimeProvider clock)
    {
        var since = clock.UtcNow().AddDays(-7);
        return deliveries.Where(d => d.Status == DeliveryStatus.Failed && d.LastAttemptAt >= since && d.Event != WebhookOutbox.Test);
    }

    private static async Task<List<WebhookRow>> ListAsync([AsParameters] Work work)
    {
        var failed = await work.Db.WebhookDeliveries.FailedLately(work.Clock).GroupBy(d => d.WebhookId).ToDictionaryAsync(g => g.Key, g => g.Count(), work.Cancel);
        return [.. (await work.Db.Webhooks.AsNoTracking().OrderBy(w => w.Id).ToListAsync(work.Cancel))
            .Select(w => new WebhookRow(w.Id, w.Name, w.Url, w.Enabled, w.AssessmentCompleted, w.RiskCritical, w.IncludeReport, w.SecretCreatedAt, failed.GetValueOrDefault(w.Id)))];
    }

    private static void Validate(NamedWebhookRequest request, Work work)
    {
        Check.Required(request.Name, "name", 80);
        if (work.Gate.Problem(Check.Required(request.Url, "url", 500), out _) is { } problem)
        {
            throw problem;
        }
        if (request is { Enabled: true, AssessmentCompleted: false, RiskCritical: false })
        {
            throw AppException.Invalid("enabled", "Choose at least one event.");
        }
    }

    /// <summary>The caller holds the lock of the organisation, so that the limit holds too.</summary>
    private static async Task<NewWebhook> AddAsync(NamedWebhookRequest request, Work work)
    {
        if (await work.Db.Webhooks.CountAsync(work.Cancel) >= MaxWebhooks)
        {
            throw AppException.Conflict("webhook_limit", $"An organisation can have at most {MaxWebhooks} webhooks.");
        }
        var webhook = new Webhook { Name = "", Url = "", Secret = "" };
        var made = SetSecret(webhook, request.Secret, work);
        work.Db.Webhooks.Add(webhook);
        Fill(webhook, request);
        work.Audit.Add("webhook.created", "webhook", webhook.Id, $"{Label(webhook)}, {State(webhook)}");
        await work.Db.SaveChangesAsync(work.Cancel);
        return new NewWebhook(webhook.Id, made);
    }

    private static async Task ChangeAsync(Webhook webhook, NamedWebhookRequest request, Work work)
    {
        Fill(webhook, request);
        work.Audit.Add("webhook.changed", "webhook", webhook.Id, $"{Label(webhook)}, {State(webhook)}");
        await work.Db.SaveChangesAsync(work.Cancel);
    }

    private static void Fill(Webhook webhook, NamedWebhookRequest request) =>
        (webhook.Name, webhook.Url, webhook.Enabled, webhook.AssessmentCompleted, webhook.RiskCritical, webhook.IncludeReport) =
            (request.Name.Trim(), request.Url.Trim(), request.Enabled, request.AssessmentCompleted, request.RiskCritical, request.IncludeReport);

    private static async Task DeleteAsync(Webhook webhook, Work work)
    {
        work.Db.Webhooks.Remove(webhook);
        work.Audit.Add("webhook.deleted", "webhook", webhook.Id, Label(webhook));
        await work.Db.SaveChangesAsync(work.Cancel);
    }

    private static async Task<NewSecret> SecretAsync(Webhook webhook, SecretRequest request, Work work)
    {
        var made = SetSecret(webhook, request.Secret, work);
        work.Audit.Add("webhook.secret_changed", "webhook", webhook.Id, Label(webhook));
        await work.Db.SaveChangesAsync(work.Cancel);
        return new NewSecret(made);
    }

    private static async Task<DeliveryRow> TestAsync(Webhook webhook, Work work, WebhookOutbox outbox, WebhookSender sender)
    {
        var delivery = await outbox.TestAsync(webhook, work.Cancel);
        // Marked as being sent from the beginning, so that the background job does not take it too.
        (delivery.Attempts, delivery.LastAttemptAt, delivery.NextAttemptAt) = (1, delivery.CreatedAt, delivery.CreatedAt + WebhookSender.Lease);
        work.Audit.Add("webhook.tested", "webhook", webhook.Id, Label(webhook));
        await work.Db.SaveChangesAsync(work.Cancel);
        await sender.AttemptAsync(delivery, work.Cancel);
        return new DeliveryRow(delivery.Id, delivery.Event, delivery.Subject, delivery.Status, delivery.Attempts, delivery.HttpStatus, delivery.Error, delivery.ReportLeftOut, delivery.CreatedAt, delivery.LastAttemptAt, delivery.NextAttemptAt);
    }

    private static Task<Paged<DeliveryRow>> DeliveriesAsync(Guid? webhook, Choice<DeliveryStatus>? status, int? page, int? pageSize, Work work)
    {
        var wanted = status?.Value;
        return work.Db.WebhookDeliveries.Where(d => d.WebhookId == webhook && (wanted == null || d.Status == wanted)).OrderByDescending(d => d.CreatedAt).ThenByDescending(d => d.Id)
            .Select(d => new DeliveryRow(d.Id, d.Event, d.Subject, d.Status, d.Attempts, d.HttpStatus, d.Error, d.ReportLeftOut, d.CreatedAt, d.LastAttemptAt, d.NextAttemptAt)).PageAsync(page, pageSize, work.Cancel);
    }

    private static async Task RetryAsync(Webhook webhook, Guid id, Work work)
    {
        var delivery = await work.Db.WebhookDeliveries.SingleOrDefaultAsync(d => d.Id == id && d.WebhookId == webhook.Id, work.Cancel) ?? throw AppException.NotFound();
        if (delivery.Status != DeliveryStatus.Failed || delivery.Event == WebhookOutbox.Test)
        {
            throw AppException.Conflict("status", "Only an event that failed can be sent again.");
        }
        if (!webhook.Enabled)
        {
            throw AppException.Conflict("webhook_off", "The webhook is off.");
        }
        // The id stays, so a receiver that got it after all does not handle it twice.
        (delivery.Status, delivery.Attempts, delivery.NextAttemptAt, delivery.Error, delivery.HttpStatus) = (DeliveryStatus.Pending, 0, work.Clock.UtcNow(), null, null);
        work.Audit.Add("webhook.retried", "webhook", webhook.Id, delivery.Subject);
        await work.Db.SaveChangesAsync(work.Cancel);
    }

    /// <summary>For the audit log. The rest of an address can have a key in it.</summary>
    private static string Label(Webhook webhook) => $"{webhook.Name}: {new Uri(webhook.Url).Host}";

    private static string State(Webhook webhook) => $"{{webhookState.{(webhook.Enabled ? "on" : "off")}}}";

    /// <summary>Gives back the secret when the server made it, to be shown once.</summary>
    private static string? SetSecret(Webhook webhook, string? given, Work work)
    {
        var text = Check.Optional(given, "secret", 500);
        if (text.Length > 0 && !WebhookSignature.IsSecret(text))
        {
            throw AppException.Invalid("secret", "The secret must be at least 16 bytes in base64.");
        }
        var secret = text.Length > 0 ? text : WebhookSignature.NewSecret();
        webhook.Secret = WebhookSignature.Protector(work.Protection, work.Tenant.OrganizationId!.Value).Protect(secret);
        webhook.SecretCreatedAt = work.Clock.UtcNow();
        return text.Length > 0 ? null : secret;
    }
}
