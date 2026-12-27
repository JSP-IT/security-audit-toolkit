using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Features;

/// <summary>The organisation itself: settings, categories, members, import tokens and the audit log.</summary>
public static class OrgEndpoints
{
    public sealed record OrganizationView(Guid Id, string Name, string? BusinessId, string? Industry, string Language, Role Role, OrgSettings Settings);
    public sealed record OrganizationChange(string Name, string? BusinessId, string? Industry, OrgSettings Settings);
    public sealed record CategoryView(Guid Id, string Key, string Name, int Controls);
    public sealed record CategoryRequest(string Name);
    /// <param name="RoleFromProvider">The next single sign-on decides the role again.</param>
    public sealed record MemberView(Guid UserId, string Name, string Email, Role Role, bool Pending, bool Disabled, bool TotpEnabled, bool SingleSignOn, bool RoleFromProvider, DateTime? LastSignInAt);
    public sealed record MemberRequest(string Name, string Email, Role Role);
    public sealed record RoleRequest(Role Role);
    public sealed record TokenView(Guid Id, string Name, DateTime CreatedAt, DateTime ExpiresAt, DateTime? LastUsedAt);
    public sealed record TokenRequest(string Name, int Days);
    public sealed record NewToken(Guid Id, string Token);
    public sealed record AuditRow(long Id, DateTime At, string Actor, string Action, string? EntityType, Guid? EntityId, string Detail);

    public static void Map(RouteGroupBuilder org)
    {
        var group = org.MapGroup("").WithTags("Organisation");
        group.MapGet("", async (AuditDb db, Tenant tenant, CancellationToken cancel) =>
        {
            var o = await db.CurrentOrganizationAsync(tenant, cancel);
            return new OrganizationView(o.Id, o.Name, o.BusinessId, o.Industry, o.Language, tenant.Role, o.Settings);
        }).Needs(Permission.View);
        group.MapPut("", ChangeOrganizationAsync).Needs(Permission.Manage);
        group.MapPost("/onboarding/dismiss", async (AuditDb db, Tenant tenant, CancellationToken cancel) =>
        {
            var o = await db.CurrentOrganizationAsync(tenant, cancel);
            o.Settings.OnboardingDismissed = true;
            db.Entry(o).Property(x => x.Settings).IsModified = true;
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage);
        // Names only, for choosing an owner or an assignee. The email addresses are for the administrator.
        group.MapGet("/people", async (AuditDb db, CancellationToken cancel) =>
            await db.Memberships.Where(m => !m.User!.Disabled).OrderBy(m => m.User!.Name).Select(m => new Person(m.UserId, m.User!.Name)).ToListAsync(cancel)).Needs(Permission.View);

        group.MapGet("/categories", async (AuditDb db, CancellationToken cancel) => await db.Categories.OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryView(c.Id, c.Key, c.Name, db.TemplateControls.Count(t => t.CategoryId == c.Id))).ToListAsync(cancel)).Needs(Permission.View);
        group.MapPost("/categories", async (CategoryRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var category = new Category
            {
                Key = $"custom-{Guid.CreateVersion7():N}",
                Name = Check.Required(request.Name, "name", 120),
                SortOrder = (await db.Categories.MaxAsync(c => (int?)c.SortOrder, cancel) ?? -1) + 1,
            };
            db.Categories.Add(category);
            audit.Add("category.created", "category", category.Id, category.Name);
            await db.SaveChangesAsync(cancel);
            return new Created(category.Id);
        }).Needs(Permission.Audit);
        group.MapPut("/categories/{id:guid}", async (Guid id, CategoryRequest request, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancel) ?? throw AppException.NotFound();
            category.Name = Check.Required(request.Name, "name", 120);
            audit.Add("category.changed", "category", category.Id, category.Name);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);
        group.MapDelete("/categories/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var category = await db.Categories.SingleOrDefaultAsync(c => c.Id == id, cancel) ?? throw AppException.NotFound();
            if (await db.TemplateControls.AnyAsync(c => c.CategoryId == id, cancel))
            {
                throw AppException.Conflict("in_use", "Templates have controls in this category.");
            }
            db.Categories.Remove(category);
            audit.Add("category.deleted", "category", category.Id, category.Name);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Audit);

        group.MapGet("/members", async (AuditDb db, Tenant tenant, AppSettings settings, CancellationToken cancel) =>
        {
            var provided = await SsoAccounts.OrganizationAsync(db, settings, cancel) == tenant.OrganizationId;
            return await db.Memberships.OrderBy(m => m.User!.Name).Select(m => new MemberView(m.UserId, m.User!.Name, m.User.Email, m.Role, m.User.PasswordHash == null && m.User.OidcSubject == null,
                m.User.Disabled, m.User.TotpEnabled, m.User.OidcSubject != null, provided && m.User.OidcSubject != null, m.User.LastSignInAt)).ToListAsync(cancel);
        }).Needs(Permission.Manage);
        group.MapPost("/members", AddMemberAsync).NeedsLocalLogin().Needs(Permission.Manage);
        group.MapPut("/members/{user:guid}", async (Guid user, RoleRequest request, AuditDb db, Tenant tenant, AuditLog audit, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            var member = await LockMemberAsync(db, tenant, user, request.Role, cancel);
            member.Role = Check.Defined(request.Role, "role");
            audit.Add("member.role_changed", "user", user, $"{member.User!.Name}: {AuditLog.Name(request.Role)}");
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
        }).Needs(Permission.Manage);
        group.MapDelete("/members/{user:guid}", async (Guid user, AuditDb db, Tenant tenant, AuditLog audit, CancellationToken cancel) =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancel);
            var member = await LockMemberAsync(db, tenant, user, null, cancel);
            db.Memberships.Remove(member);
            audit.Add("member.removed", "user", user, member.User!.Name);
            await db.SaveChangesAsync(cancel);
            await transaction.CommitAsync(cancel);
        }).Needs(Permission.Manage);
        group.MapPost("/members/{user:guid}/setup-link", async (Guid user, AuditDb db, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var member = await db.Memberships.Include(m => m.User).SingleOrDefaultAsync(m => m.UserId == user, cancel) ?? throw AppException.NotFound();
            // The link gives the whole account, so an organisation may make one only for a person who is in no other organisation.
            if (member.User!.IsPlatformAdmin || await db.Memberships.IgnoreQueryFilters().CountAsync(m => m.UserId == user, cancel) > 1)
            {
                throw AppException.Conflict("shared_account", "This account is used elsewhere too. Ask the platform administrator for the link.");
            }
            if (member.User.OidcSubject is not null)
            {
                throw AppException.Conflict("sso_account", "This person signs in with single sign-on and needs no password here.");
            }
            var token = await AuthEndpoints.NewLinkAsync(db, user, clock.UtcNow(), cancel);
            audit.Add("member.link_created", "user", user, member.User.Name);
            await db.SaveChangesAsync(cancel);
            return new PlatformEndpoints.LinkToken(user, token);
        }).NeedsLocalLogin().Needs(Permission.Manage);

        group.MapGet("/import-tokens", async (AuditDb db, CancellationToken cancel) => await db.ImportTokens.OrderBy(t => t.Name)
            .Select(t => new TokenView(t.Id, t.Name, t.CreatedAt, t.ExpiresAt, t.LastUsedAt)).ToListAsync(cancel)).Needs(Permission.Manage);
        group.MapPost("/import-tokens", async (TokenRequest request, AuditDb db, CurrentUser current, AuditLog audit, TimeProvider clock, CancellationToken cancel) =>
        {
            var text = "sati_" + Secrets.Token();
            var token = new ImportToken
            {
                Name = Check.Required(request.Name, "name", 80),
                TokenHash = Secrets.Hash(text),
                CreatedById = current.Required.Id,
                CreatedAt = clock.UtcNow(),
                ExpiresAt = clock.UtcNow().AddDays(Check.Range(request.Days, "days", 1, 366)),
            };
            db.ImportTokens.Add(token);
            audit.Add("token.created", "token", token.Id, token.Name);
            await db.SaveChangesAsync(cancel);
            return new NewToken(token.Id, text);
        }).Needs(Permission.Manage);
        group.MapDelete("/import-tokens/{id:guid}", async (Guid id, AuditDb db, AuditLog audit, CancellationToken cancel) =>
        {
            var token = await db.ImportTokens.SingleOrDefaultAsync(t => t.Id == id, cancel) ?? throw AppException.NotFound();
            db.ImportTokens.Remove(token);
            audit.Add("token.deleted", "token", token.Id, token.Name);
            await db.SaveChangesAsync(cancel);
        }).Needs(Permission.Manage);

        group.MapGet("/audit", async (string? search, DateOnly? from, DateOnly? to, int? page, int? pageSize, AuditDb db, Tenant tenant, CancellationToken cancel) =>
        {
            var pattern = Common.Pattern(search);
            var start = from?.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            var end = to?.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
            // The audit log has no query filter, because platform events belong to no organisation: the condition is here.
            return await db.AuditEvents.Where(a => a.OrganizationId == tenant.OrganizationId)
                .Where(a => pattern == null || EF.Functions.ILike(a.Actor, pattern, Common.EscapeCharacter) || EF.Functions.ILike(a.Action, pattern, Common.EscapeCharacter) || EF.Functions.ILike(a.Detail, pattern, Common.EscapeCharacter))
                .Where(a => (start == null || a.At >= start) && (end == null || a.At < end)).OrderByDescending(a => a.Id)
                .Select(a => new AuditRow(a.Id, a.At, a.Actor, a.Action, a.EntityType, a.EntityId, a.Detail)).PageAsync(page, pageSize, cancel);
        }).Needs(Permission.Audit);
    }

    public static Task<Organization> CurrentOrganizationAsync(this AuditDb db, Tenant tenant, CancellationToken cancel) =>
        db.Organizations.SingleAsync(o => o.Id == tenant.OrganizationId, cancel);

    private static async Task ChangeOrganizationAsync(OrganizationChange request, AuditDb db, Tenant tenant, AuditLog audit, WebhookOutbox webhooks, AppSettings settings, CancellationToken cancel)
    {
        var o = await db.CurrentOrganizationAsync(tenant, cancel);
        var s = request.Settings ?? throw AppException.Invalid("settings", "This is required.");
        Check.Range(s.MediumFrom, "mediumFrom", 2, 23);
        Check.Range(s.HighFrom, "highFrom", s.MediumFrom + 1, 24);
        Check.Range(s.CriticalFrom, "criticalFrom", s.HighFrom + 1, 25);
        s.LikelihoodNames = Names(s.LikelihoodNames, "likelihoodNames");
        s.ImpactNames = Names(s.ImpactNames, "impactNames");
        if (s.AssessmentRetentionMonths is { } months)
        {
            Check.Range(months, "assessmentRetentionMonths", 12, 240);
        }
        if (s.EvidenceRetentionDays is { } days)
        {
            Check.Range(days, "evidenceRetentionDays", 0, 3650);
        }
        if (s.AuditRetentionDays is { } auditDays)
        {
            Check.Range(auditDays, "auditRetentionDays", 90, 3650);
        }
        s.RedactionTerms = [.. (s.RedactionTerms ?? []).Select(t => Check.Optional(t, "redactionTerms", 100)).Where(t => t.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).Take(200)];
        var name = Check.Required(request.Name, "name", 160);
        // Neither away from the name in the setting nor to it: the roles of single sign-on follow the name.
        if (settings.Sso is { Organization: not null } sso && sso.Names(o.Name) != sso.Names(name))
        {
            throw AppException.Conflict("sso_organization_name", "The roles of single sign-on follow this name. Change OIDC_ORGANIZATION on the server first.");
        }
        o.Name = name;
        o.BusinessId = Check.Optional(request.BusinessId, "businessId", 40);
        o.Industry = Check.Optional(request.Industry, "industry", 80);
        var reclassify = (o.Settings.MediumFrom, o.Settings.HighFrom, o.Settings.CriticalFrom) != (s.MediumFrom, s.HighFrom, s.CriticalFrom);
        o.Settings = s;
        if (reclassify)
        {
            foreach (var risk in await db.Risks.ToListAsync(cancel))
            {
                var before = risk.Severity;
                risk.Severity = s.Classify(risk.Score);
                await webhooks.RiskChangedAsync(risk, before, cancel);
            }
        }
        audit.Add("organization.changed", "organization", o.Id, o.Name);
        await db.SaveChangesAsync(cancel);
    }

    private static List<string> Names(List<string>? names, string field)
    {
        var list = (names ?? []).Select(n => Check.Optional(n, field, 40)).ToList();
        return list.All(n => n.Length == 0) ? []
            : list.Count == 5 && list.All(n => n.Length > 0) ? list : throw AppException.Invalid(field, "Give all five names or none.");
    }

    private static async Task<PlatformEndpoints.LinkToken> AddMemberAsync(MemberRequest request, AuditDb db, CurrentUser current, AuditLog audit, TimeProvider clock, CancellationToken cancel)
    {
        var email = Check.Email(request.Email);
        var role = Check.Defined(request.Role, "role");
        // An account that already exists belongs to someone in another organisation, and only the platform administrator may join it here.
        // Otherwise an organisation could prepare an account for an address and get into the organisations that add it later.
        if (await db.Users.AnyAsync(u => u.Email == email, cancel))
        {
            throw AppException.Conflict("account_exists", "This address already has an account. The platform administrator can add it to this organisation.");
        }
        var user = new User { Name = Check.Required(request.Name, "name", 120), Email = email, Language = current.Required.Language, CreatedAt = clock.UtcNow() };
        db.Users.Add(user);
        db.Memberships.Add(new Membership { UserId = user.Id, Role = role, CreatedAt = clock.UtcNow() });
        var token = await AuthEndpoints.NewLinkAsync(db, user.Id, clock.UtcNow(), cancel);
        audit.Add("member.added", "user", user.Id, $"{user.Name}: {AuditLog.Name(role)}");
        await db.SaveChangesAsync(cancel);
        return new PlatformEndpoints.LinkToken(user.Id, token);
    }

    /// <summary>Makes changes of one kind in an organisation wait for each other until the transaction ends.</summary>
    public static Task LockOrganizationAsync(this AuditDb db, Tenant tenant, CancellationToken cancel) =>
        db.Database.ExecuteSqlAsync($"SELECT 1 FROM \"Organizations\" WHERE \"Id\" = {tenant.OrganizationId} FOR UPDATE", cancel);

    /// <summary>Locks the organisation, so that two changes at the same moment cannot remove the last one.</summary>
    private static async Task<Membership> LockMemberAsync(AuditDb db, Tenant tenant, Guid user, Role? newRole, CancellationToken cancel)
    {
        await db.LockOrganizationAsync(tenant, cancel);
        var member = await db.Memberships.Include(m => m.User).SingleOrDefaultAsync(m => m.UserId == user, cancel) ?? throw AppException.NotFound();
        return member.Role == Role.OrgAdmin && newRole != Role.OrgAdmin && !await db.Memberships.AnyAsync(m => m.Role == Role.OrgAdmin && m.UserId != user && !m.User!.Disabled, cancel)
            ? throw AppException.Conflict("last_admin", "The organisation needs at least one administrator.") : member;
    }
}
