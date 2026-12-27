using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Files;
using SecurityAudit.Jobs;
using SecurityAudit.Seed;

namespace SecurityAudit.Features;

/// <summary>
/// The pages of the platform administrator: organisations and people. They show counts of an organisation, never its content.
/// To see the content, the administrator joins as a member, which the organisation's audit log shows.
/// </summary>
public static class PlatformEndpoints
{
    public sealed record OrganizationRow(Guid Id, string Name, string? Industry, DateTime CreatedAt, int Members, int Assessments, int OverdueAssessments, int OpenRisks, int CriticalRisks, decimal? LatestScore, bool IsMember);
    public sealed record OrganizationRequest(string Name, string? BusinessId, string? Industry, string Language);
    public sealed record UserRow(Guid Id, string Name, string Email, bool IsPlatformAdmin, bool Disabled, bool Pending, bool TotpEnabled, bool SingleSignOn, DateTime? LastSignInAt, IReadOnlyList<string> Organizations);
    public sealed record UserRequest(string Name, string Email, string Language, bool IsPlatformAdmin);
    public sealed record UserChange(bool Disabled, bool IsPlatformAdmin);
    public sealed record LinkToken(Guid UserId, string? Token);
    public sealed record JoinRequest(Guid UserId, Role Role);

    public static void Map(RouteGroupBuilder api)
    {
        var platform = api.MapGroup("/platform").WithTags("Platform").AddEndpointFilter(Access.PlatformGate);
        platform.MapGet("/organizations", OrganizationsAsync);
        platform.MapPost("/organizations", CreateOrganizationAsync);
        platform.MapDelete("/organizations/{id:guid}", DeleteOrganizationAsync);
        platform.MapPost("/organizations/{id:guid}/members", JoinAsync);
        platform.MapGet("/users", async (string? search, int? page, int? pageSize, AuditDb db, CancellationToken cancel) =>
        {
            var pattern = Common.Pattern(search);
            return await db.Users.Where(u => pattern == null || EF.Functions.ILike(u.Name, pattern, Common.EscapeCharacter) || EF.Functions.ILike(u.Email, pattern, Common.EscapeCharacter)).OrderBy(u => u.Name).ThenBy(u => u.Id)
                .Select(u => new UserRow(u.Id, u.Name, u.Email, u.IsPlatformAdmin, u.Disabled, u.PasswordHash == null && u.OidcSubject == null, u.TotpEnabled, u.OidcSubject != null, u.LastSignInAt,
                    db.Memberships.IgnoreQueryFilters().Where(m => m.UserId == u.Id).Select(m => m.Organization!.Name).OrderBy(n => n).ToList())).PageAsync(page, pageSize, cancel);
        });
        platform.MapPost("/users", async (UserRequest request, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var user = new User { Name = Check.Required(request.Name, "name", 120), Email = Check.Email(request.Email), Language = Check.Language(request.Language), IsPlatformAdmin = request.IsPlatformAdmin, CreatedAt = clock.UtcNow() };
            db.Users.Add(user);
            var token = await AuthEndpoints.NewLinkAsync(db, user.Id, clock.UtcNow(), cancel);
            audit.Add("platform.user_created", "user", user.Id, user.Name);
            await db.SaveChangesAsync(cancel);
            return new LinkToken(user.Id, token);
        }).NeedsLocalLogin();
        platform.MapPut("/users/{id:guid}", ChangeUserAsync);
        platform.MapPost("/users/{id:guid}/setup-link", async (Guid id, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, cancel) ?? throw AppException.NotFound();
            var token = await AuthEndpoints.NewLinkAsync(db, user.Id, clock.UtcNow(), cancel);
            audit.Add("platform.link_created", "user", user.Id, user.Name);
            await db.SaveChangesAsync(cancel);
            return new LinkToken(user.Id, token);
        }).NeedsLocalLogin();
        platform.MapPost("/users/{id:guid}/reset-totp", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, cancel) ?? throw AppException.NotFound();
            (user.TotpEnabled, user.TotpSecret, user.RecoveryCodeHashes) = (false, null, []);
            audit.Add("platform.totp_reset", "user", user.Id, user.Name);
            await db.SaveChangesAsync(cancel);
        }).NeedsLocalLogin();
        platform.MapGet("/audit", async (int? page, int? pageSize, AuditDb db, CancellationToken cancel) =>
            await db.AuditEvents.Where(a => a.OrganizationId == null).OrderByDescending(a => a.Id)
                .Select(a => new OrgEndpoints.AuditRow(a.Id, a.At, a.Actor, a.Action, a.EntityType, a.EntityId, a.Detail)).PageAsync(page, pageSize, cancel));
    }

    /// <summary>
    /// For the keeper of the server, when no platform administrator can sign in any more (--recover): a new password link,
    /// without the second step. Null when the address is not a platform administrator's.
    /// </summary>
    public static async Task<string?> RecoverAsync(AuditDb db, AuditLog audit, TimeProvider clock, string email, CancellationToken cancel)
    {
        var address = email.Trim().ToLowerInvariant();
        if (await db.Users.SingleOrDefaultAsync(u => u.Email == address && u.IsPlatformAdmin && !u.Disabled, cancel) is not { } user)
        {
            return null;
        }
        var token = await AuthEndpoints.NewLinkAsync(db, user.Id, clock.UtcNow(), cancel);
        (user.TotpEnabled, user.TotpSecret, user.RecoveryCodeHashes) = (false, null, []);
        audit.Add("platform.link_created", "user", user.Id, user.Name, actor: "{actor.server}");
        await db.SaveChangesAsync(cancel);
        return token;
    }

    private static async Task<List<OrganizationRow>> OrganizationsAsync(AuditDb db, CurrentUser current, TimeProvider clock, CancellationToken cancel)
    {
        var today = clock.Today();
        var me = current.Required.Id;
        return await db.Organizations.OrderBy(o => o.Name).Select(o => new OrganizationRow(o.Id, o.Name, o.Industry, o.CreatedAt,
            db.Memberships.IgnoreQueryFilters().Count(m => m.OrganizationId == o.Id),
            db.Assessments.IgnoreQueryFilters().Count(a => a.OrganizationId == o.Id),
            db.Assessments.IgnoreQueryFilters().Count(a => a.OrganizationId == o.Id && a.Status != AssessmentStatus.Completed && a.DueOn < today),
            db.Risks.IgnoreQueryFilters().Count(r => r.OrganizationId == o.Id && r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted),
            db.Risks.IgnoreQueryFilters().Count(r => r.OrganizationId == o.Id && r.Status != RiskStatus.Closed && r.Status != RiskStatus.Accepted && r.Severity == Severity.Critical),
            db.Assessments.IgnoreQueryFilters().Where(a => a.OrganizationId == o.Id && a.Status == AssessmentStatus.Completed).OrderByDescending(a => a.CompletedAt).Select(a => a.Score).FirstOrDefault(),
            db.Memberships.IgnoreQueryFilters().Any(m => m.OrganizationId == o.Id && m.UserId == me))).ToListAsync(cancel);
    }

    /// <summary>The creator becomes the first administrator of the organisation, so that it can be used at once.</summary>
    private static async Task<Created> CreateOrganizationAsync(OrganizationRequest request, AuditDb db, Tenant tenant, CurrentUser current, AuditLog audit, AppSettings settings, TimeProvider clock, CancellationToken cancel)
    {
        if (settings.Sso is { Organization: null } && await db.Organizations.AnyAsync(cancel))
        {
            throw AppException.Conflict("sso_organization", "The roles of single sign-on are for the only organisation. Set OIDC_ORGANIZATION on the server before making another one.");
        }
        var organization = new Organization
        {
            Name = Check.Required(request.Name, "name", 160),
            BusinessId = Check.Optional(request.BusinessId, "businessId", 40),
            Industry = Check.Optional(request.Industry, "industry", 80),
            Language = Check.Language(request.Language),
            CreatedAt = clock.UtcNow(),
        };
        AddOrganization(db, tenant, organization, current.Required);
        audit.Add("organization.created", "organization", organization.Id, organization.Name);
        await db.SaveChangesAsync(cancel);
        return new Created(organization.Id);
    }

    /// <summary>Adds an organisation with its first administrator and the ready-made categories and templates. The caller saves.</summary>
    public static void AddOrganization(AuditDb db, Tenant tenant, Organization organization, User admin)
    {
        tenant.Enter(organization.Id, Role.OrgAdmin);
        db.Organizations.Add(organization);
        db.Memberships.Add(new Membership { OrganizationId = organization.Id, UserId = admin.Id, Role = Role.OrgAdmin, CreatedAt = organization.CreatedAt });
        var (categories, templates) = Catalogue.For(organization.Id, organization.Language, organization.CreatedAt);
        db.Categories.AddRange(categories);
        db.Templates.AddRange(templates);
    }

    /// <summary>Deletes everything of the organisation. The name is asked again, so that a slip does not do it.</summary>
    private static async Task DeleteOrganizationAsync(Guid id, string confirm, AuditDb db, AuditLog audit, FileStore files, CancellationToken cancel)
    {
        var organization = await db.Organizations.SingleOrDefaultAsync(o => o.Id == id, cancel) ?? throw AppException.NotFound();
        if (confirm != organization.Name)
        {
            throw AppException.Invalid("confirm", "Write the exact name of the organisation.");
        }
        audit.Add("platform.organization_deleted", "organization", id, organization.Name);
        db.Organizations.Remove(organization);
        await using var transaction = await db.Database.BeginTransactionAsync(cancel);
        await db.SaveChangesAsync(cancel);
        // The log of the organisation names its people, so it goes too. This deletion stays in the platform's own log.
        await Housekeeping.AllowAuditDeletionAsync(db, cancel);
        await db.AuditEvents.Where(a => a.OrganizationId == id).ExecuteDeleteAsync(cancel);
        await transaction.CommitAsync(cancel);
        files.DeleteOrganization(id);
    }

    private static async Task JoinAsync(Guid id, JoinRequest request, AuditDb db, Tenant tenant, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == request.UserId && !u.Disabled, cancel) ?? throw AppException.Invalid("userId", "Unknown person.");
        if (!await db.Organizations.AnyAsync(o => o.Id == id, cancel))
        {
            throw AppException.NotFound();
        }
        tenant.Enter(id, Role.OrgAdmin);
        db.Memberships.Add(new Membership { OrganizationId = id, UserId = user.Id, Role = Check.Defined(request.Role, "role"), CreatedAt = clock.UtcNow() });
        audit.Add("member.added", "user", user.Id, $"{user.Name}: {AuditLog.Name(request.Role)}");
        await db.SaveChangesAsync(cancel);
    }

    private static async Task ChangeUserAsync(Guid id, UserChange request, AuditDb db, CurrentUser current, AuditLog audit, CancellationToken cancel)
    {
        if (id == current.Required.Id)
        {
            throw AppException.Conflict("own_account", "You cannot change your own rights.");
        }
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, cancel) ?? throw AppException.NotFound();
        (user.Disabled, user.IsPlatformAdmin) = (request.Disabled, request.IsPlatformAdmin);
        audit.Add("platform.user_changed", "user", id, $"{user.Name}: {{user.{(request.Disabled ? "disabled" : "active")}}}{(request.IsPlatformAdmin ? ", {user.platformAdmin}" : "")}");
        await db.SaveChangesAsync(cancel);
        if (request.Disabled)
        {
            await db.Sessions.Where(s => s.UserId == id).ExecuteDeleteAsync(cancel);
            await db.SetupLinks.Where(l => l.UserId == id).ExecuteDeleteAsync(cancel);
        }
    }
}
