using Microsoft.EntityFrameworkCore;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Files;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Jobs;

/// <summary>Once an hour: scheduled assessments, risk acceptances that have ended, and the retention rules of each organisation.</summary>
public sealed class HousekeepingService(IServiceScopeFactory scopes, TimeProvider clock, ILogger<HousekeepingService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1), clock);
        do
        {
            try
            {
                await RunAsync(stoppingToken);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The next round tries again. The message can carry data, so only the type is logged.
                log.LogError("Housekeeping failed: {Type}{NewLine}{Trace}", error.GetType().Name, Environment.NewLine, error.StackTrace);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task RunAsync(CancellationToken cancel)
    {
        List<Guid> organizations;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuditDb>();
            var now = clock.UtcNow();
            await db.Sessions.Where(s => s.ExpiresAt < now).ExecuteDeleteAsync(cancel);
            await db.SetupLinks.Where(l => l.ExpiresAt < now).ExecuteDeleteAsync(cancel);
            organizations = await db.Organizations.Select(o => o.Id).ToListAsync(cancel);
        }
        foreach (var organization in organizations)
        {
            // A scope of its own for each organisation, because a unit of work handles only one.
            await using var scope = scopes.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<Tenant>().Enter(organization, Role.OrgAdmin);
            await scope.ServiceProvider.GetRequiredService<Housekeeping>().RunAsync(cancel);
        }
    }
}

public sealed class Housekeeping(AuditDb db, Tenant tenant, AuditLog audit, FileStore files, WebhookOutbox webhooks, TimeProvider clock)
{
    /// <summary>The database refuses to delete audit events, except in a transaction that says it applies retention.</summary>
    public static Task AllowAuditDeletionAsync(AuditDb db, CancellationToken cancel) =>
        db.Database.ExecuteSqlAsync($"SELECT set_config('sat.retention', 'on', true)", cancel);

    public async Task RunAsync(CancellationToken cancel)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        // With several servers, the others wait here and then find the work done.
        await db.LockOrganizationAsync(tenant, cancel);
        if (await db.Organizations.SingleOrDefaultAsync(o => o.Id == tenant.OrganizationId, cancel) is not { } organization)
        {
            return;
        }
        var today = clock.Today();
        var now = clock.UtcNow();

        foreach (var schedule in await db.Schedules.Include(s => s.Template!.Controls).ThenInclude(c => c.Category).Where(s => s.Enabled).ToListAsync(cancel))
        {
            if (schedule.NextDueOn.AddDays(-schedule.LeadDays) > today)
            {
                continue;
            }
            var assessment = AssessmentEndpoints.FromTemplate(schedule.Template!, $"{schedule.Title} {schedule.NextDueOn:yyyy-MM}", now);
            (assessment.DueOn, assessment.LeadId, assessment.ScheduleId) = (schedule.NextDueOn, schedule.LeadId, schedule.Id);
            db.Assessments.Add(assessment);
            audit.Add("assessment.scheduled", "assessment", assessment.Id, assessment.Title);
            // After a long break only one assessment is made, not one for every missed date.
            do
            {
                schedule.NextDueOn = schedule.NextDueOn.AddMonths(schedule.IntervalMonths);
            }
            while (schedule.NextDueOn <= today);
        }

        foreach (var risk in await db.Risks.Where(r => r.Status == RiskStatus.Accepted && r.AcceptedUntil < today).ToListAsync(cancel))
        {
            (risk.Status, risk.AcceptanceReason, risk.AcceptedUntil) = (RiskStatus.Open, null, null);
            audit.Add("risk.acceptance_ended", "risk", risk.Id, $"R-{risk.Number} {risk.Title}");
            await webhooks.RiskChangedAsync(risk, null, cancel);
        }

        var removedFiles = new List<Guid>();
        if (organization.Settings.EvidenceRetentionDays is { } evidenceDays)
        {
            var limit = today.AddDays(-evidenceDays);
            foreach (var evidence in await db.Evidence.Include(e => e.Versions).Where(e => e.ExpiresOn < limit).ToListAsync(cancel))
            {
                removedFiles.AddRange(evidence.Versions.Select(v => v.Id));
                db.Evidence.Remove(evidence);
                audit.Add("evidence.retention_deleted", "evidence", evidence.Id, evidence.Title);
            }
        }
        if (organization.Settings.AssessmentRetentionMonths is { } months)
        {
            var limit = now.AddMonths(-months);
            foreach (var assessment in await db.Assessments.Where(a => a.Status == AssessmentStatus.Completed && a.CompletedAt < limit).ToListAsync(cancel))
            {
                db.Assessments.Remove(assessment);
                audit.Add("assessment.retention_deleted", "assessment", assessment.Id, assessment.Title);
            }
        }
        await db.SaveChangesAsync(cancel);
        // An event that failed still has its content, so the history of webhooks is short.
        var old = now.AddDays(-30);
        await db.WebhookDeliveries.Where(d => d.Status != DeliveryStatus.Pending && d.CreatedAt < old).ExecuteDeleteAsync(cancel);
        if (organization.Settings.AuditRetentionDays is { } auditDays)
        {
            var limit = now.AddDays(-auditDays);
            await AllowAuditDeletionAsync(db, cancel);
            await db.AuditEvents.Where(a => a.OrganizationId == tenant.OrganizationId && a.At < limit).ExecuteDeleteAsync(cancel);
        }
        await transaction.CommitAsync(cancel);
        files.Delete(organization.Id, removedFiles);
    }
}
