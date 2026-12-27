using System.Text.Json;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Reports;

namespace SecurityAudit;

/// <summary>Adds lines to the audit log in the same transaction as the change they describe.</summary>
public sealed class AuditLog(AuditDb db, Tenant tenant, CurrentUser current, TimeProvider clock)
{
    /// <param name="action">A stable name such as risk.closed, which the user interface translates.</param>
    /// <param name="detail">
    /// A title or a short fact. Never a password, token or file content; secrets are removed anyway. A value that has a
    /// text in the user interface is in braces, such as {role.auditor}, so that everyone reads it in their own language.
    /// </param>
    public void Add(string action, string? entityType = null, Guid? entityId = null, string detail = "", User? user = null, string? actor = null, Guid? organizationId = null)
    {
        var person = user ?? current.User;
        var text = Redactor.Secrets(detail, "");
        db.AuditEvents.Add(new AuditEvent
        {
            OrganizationId = organizationId ?? tenant.OrganizationId,
            UserId = person?.Id,
            Actor = actor ?? person?.Name ?? "{actor.system}",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Detail = text.Length > 300 ? text[..300] : text,
            At = clock.GetUtcNow().UtcDateTime,
        });
    }

    /// <summary>The name of the value's text in the user interface: Role.Auditor is {role.auditor}.</summary>
    public static string Name<T>(T value)
        where T : struct, Enum => $"{{{JsonNamingPolicy.CamelCase.ConvertName(typeof(T).Name)}.{JsonNamingPolicy.CamelCase.ConvertName(value.ToString())}}}";
}
