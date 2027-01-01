using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Webhooks;

/// <summary>Looks for waiting events every few seconds. The queue is in the database, so nothing is lost in a restart.</summary>
public sealed class WebhookService(IServiceScopeFactory scopes, TimeProvider clock, ILogger<WebhookService> log) : BackgroundService
{
    /// <summary>For one webhook in one round, so that a long queue does not hold up the others.</summary>
    private const int PerRound = 5;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5), clock);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The next round tries again. A message could carry an address or data, so only the type is logged.
                log.LogError("Sending webhooks failed: {Type}{NewLine}{Trace}", error.GetType().Name, Environment.NewLine, error.StackTrace);
            }
        }
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        List<(Guid Organization, Guid Webhook)> waiting;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var now = clock.UtcNow();
            // Only the ids: the events themselves are read inside their own organisation.
            waiting = [.. (await scope.ServiceProvider.GetRequiredService<AuditDb>().WebhookDeliveries.IgnoreQueryFilters()
                .Where(d => d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now).Select(d => new { d.OrganizationId, d.WebhookId }).Distinct().ToListAsync(cancel)).Select(d => (d.OrganizationId, d.WebhookId))];
        }
        await Parallel.ForEachAsync(waiting, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = cancel }, async (next, stop) =>
        {
            for (var i = 0; i < PerRound; i++)
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<Tenant>().Enter(next.Organization, Role.OrgAdmin);
                // After a failure the rest wait for the next round: a server that does not answer would only be asked in vain.
                if (!await scope.ServiceProvider.GetRequiredService<WebhookSender>().SendNextAsync(next.Webhook, stop))
                {
                    return;
                }
            }
        });
    }
}

/// <summary>Sends the events of the current organisation, at least once each. The receiver recognises a repeated one from its Idempotency-Key.</summary>
public sealed class WebhookSender(AuditDb db, Tenant tenant, OutboundGate gate, IDataProtectionProvider protection, AuditLog audit, TimeProvider clock)
{
    /// <summary>The waits between the attempts: seven attempts in about 21 hours.</summary>
    private static readonly TimeSpan[] Waits = [TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12)];
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);
    /// <summary>An attempt that a crash interrupted is taken again after this.</summary>
    public static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    public static int MaxAttempts(string name) => name == WebhookOutbox.Test ? 1 : Waits.Length + 1;

    /// <summary>Takes the oldest waiting event of the webhook. False when there is none or the attempt failed.</summary>
    public async Task<bool> SendNextAsync(Guid webhook, CancellationToken cancel)
    {
        var now = clock.UtcNow();
        var due = db.WebhookDeliveries.Where(d => d.WebhookId == webhook && d.Status == DeliveryStatus.Pending && d.NextAttemptAt <= now);
        if (await due.OrderBy(d => d.NextAttemptAt).ThenBy(d => d.Id).Select(d => (Guid?)d.Id).FirstOrDefaultAsync(cancel) is not { } id
            // With several servers, only one of them gets to change the row.
            || await due.Where(d => d.Id == id).ExecuteUpdateAsync(d => d.SetProperty(x => x.Attempts, x => x.Attempts + 1).SetProperty(x => x.LastAttemptAt, now).SetProperty(x => x.NextAttemptAt, now + Lease), cancel) == 0)
        {
            return false;
        }
        return await AttemptAsync(await db.WebhookDeliveries.Include(d => d.Webhook).SingleAsync(d => d.Id == id, cancel), cancel);
    }

    /// <summary>One attempt of an event that is already marked as being sent.</summary>
    public async Task<bool> AttemptAsync(WebhookDelivery delivery, CancellationToken cancel)
    {
        var last = MaxAttempts(delivery.Event);
        var (error, again, after) = delivery.Attempts > last ? ("interrupted", false, null)
            : !delivery.Webhook!.Enabled && delivery.Event != WebhookOutbox.Test ? ("off", false, null)
            : await PostAsync(delivery, cancel);
        delivery.Error = error;
        if (error is null)
        {
            // What was sent is not needed any more, and it tells about the weak points of the organisation.
            (delivery.Status, delivery.NextAttemptAt, delivery.Body) = (DeliveryStatus.Delivered, null, "");
        }
        else if (again && delivery.Attempts < last)
        {
            var wait = Waits[delivery.Attempts - 1];
            delivery.NextAttemptAt = clock.UtcNow() + (after > wait ? after.Value < Waits[^1] ? after.Value : Waits[^1] : wait);
        }
        else
        {
            (delivery.Status, delivery.NextAttemptAt) = (DeliveryStatus.Failed, null);
            if (delivery.Event != WebhookOutbox.Test)
            {
                audit.Add("webhook.delivery_failed", "webhook", delivery.WebhookId, $"{delivery.Subject}: {{webhookError.{error}}}");
            }
        }
        try
        {
            await db.SaveChangesAsync(cancel);
        }
        catch (DbUpdateConcurrencyException)
        {
            // The webhook was removed or changed while the event was on its way.
            return false;
        }
        return error is null;
    }

    private async Task<(string? Error, bool Again, TimeSpan? After)> PostAsync(WebhookDelivery delivery, CancellationToken cancel)
    {
        // The setting of the server can have changed since the address was saved.
        if (gate.Problem(delivery.Webhook!.Url, out var address) is not null)
        {
            return ("blocked", false, null);
        }
        string secret;
        try
        {
            secret = WebhookSignature.Protector(protection, tenant.OrganizationId!.Value).Unprotect(delivery.Webhook.Secret);
        }
        catch (CryptographicException)
        {
            return ("secret", false, null);
        }
        var key = delivery.Id.ToString();
        // A fresh time and signature for each attempt, because receivers refuse old ones.
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, address) { Content = new StringContent(delivery.Body, new MediaTypeHeaderValue("application/json")) };
        request.Headers.Add("Idempotency-Key", key);
        request.Headers.Add("Webhook-Event", delivery.Event);
        request.Headers.Add("Webhook-Attempt", delivery.Attempts.ToString(CultureInfo.InvariantCulture));
        request.Headers.Add("Webhook-Timestamp", timestamp);
        request.Headers.Add("Webhook-Signature", WebhookSignature.Sign(secret, timestamp, key, delivery.Event, delivery.Body));
        delivery.HttpStatus = null;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Timeout);
        try
        {
            using var response = await gate.SendAsync(request, limit.Token);
            var status = (int)response.StatusCode;
            delivery.HttpStatus = status;
            return status switch
            {
                >= 200 and < 300 => (null, false, null),
                >= 300 and < 400 => ("redirect", false, null),
                408 or 425 or 429 or >= 500 => ("status", true, After(response)),
                _ => ("status", false, null),
            };
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
        {
            return ("timeout", true, null);
        }
        catch (Exception error) when (error is HttpRequestException or IOException)
        {
            for (var cause = error; cause is not null; cause = cause.InnerException)
            {
                if (cause is BlockedAddressException)
                {
                    return ("blocked", false, null);
                }
                if (cause is AuthenticationException)
                {
                    return ("tls", true, null);
                }
            }
            return ("connection", true, null);
        }
    }

    private TimeSpan? After(HttpResponseMessage response) => response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable) ? null
        : response.Headers.RetryAfter switch
        {
            { Delta: { } wait } => wait,
            { Date: { } date } => date - clock.GetUtcNow(),
            _ => null,
        };
}
