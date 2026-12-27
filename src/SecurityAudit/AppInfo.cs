using System.Reflection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using SecurityAudit.Data;

namespace SecurityAudit;

public static class AppVersion
{
    public static string Value { get; } = typeof(AppVersion).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
}

public sealed class DatabaseCheck(AuditDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await db.Database.CanConnectAsync(cancellationToken) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
}
