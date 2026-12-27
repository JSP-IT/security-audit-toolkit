using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace SecurityAudit.Data;

/// <summary>The organisation of the current request or job. Without one, no organisation's rows are visible.</summary>
public sealed class Tenant
{
    public Guid? OrganizationId { get; private set; }

    public Role Role { get; private set; }

    public void Enter(Guid organizationId, Role role)
    {
        if (OrganizationId is { } current && current != organizationId)
        {
            throw new InvalidOperationException("One unit of work handles one organisation.");
        }
        OrganizationId = organizationId;
        Role = role;
    }
}

/// <summary>
/// The database. Every organisation-owned entity has a query filter on the current organisation, and saving refuses a
/// row of any other, so a forgotten condition in an endpoint cannot leak or change another organisation's data.
/// </summary>
public sealed class AuditDb(DbContextOptions<AuditDb> options, Tenant tenant) : DbContext(options)
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<SetupLink> SetupLinks => Set<SetupLink>();
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Template> Templates => Set<Template>();
    public DbSet<TemplateControl> TemplateControls => Set<TemplateControl>();
    public DbSet<Assessment> Assessments => Set<Assessment>();
    public DbSet<AssessmentItem> Items => Set<AssessmentItem>();
    public DbSet<ItemChange> ItemChanges => Set<ItemChange>();
    public DbSet<Evidence> Evidence => Set<Evidence>();
    public DbSet<EvidenceVersion> EvidenceVersions => Set<EvidenceVersion>();
    public DbSet<EvidenceLink> EvidenceLinks => Set<EvidenceLink>();
    public DbSet<RiskEvidence> RiskEvidence => Set<RiskEvidence>();
    public DbSet<ImportRun> Imports => Set<ImportRun>();
    public DbSet<ImportFinding> Findings => Set<ImportFinding>();
    public DbSet<Risk> Risks => Set<Risk>();
    public DbSet<RemediationAction> Actions => Set<RemediationAction>();
    public DbSet<RiskComment> Comments => Set<RiskComment>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<ImportToken> ImportTokens => Set<ImportToken>();
    public DbSet<Webhook> Webhooks => Set<Webhook>();
    public DbSet<WebhookDelivery> WebhookDeliveries => Set<WebhookDelivery>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();

    // Query filters read this property for every query.
    private Guid? CurrentOrganization => tenant.OrganizationId;

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        foreach (var entry in ChangeTracker.Entries<IOrgOwned>())
        {
            if (entry.State is EntityState.Added && entry.Entity.OrganizationId == Guid.Empty && CurrentOrganization is { } current)
            {
                entry.Entity.OrganizationId = current;
            }
            if (entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && entry.Entity.OrganizationId != CurrentOrganization)
            {
                throw new InvalidOperationException($"{entry.Metadata.ClrType.Name} does not belong to the current organisation.");
            }
        }
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess) => throw new NotSupportedException("Use SaveChangesAsync.");

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(24);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(e =>
        {
            e.Property(u => u.Email).HasMaxLength(254);
            e.Property(u => u.Name).HasMaxLength(120);
            e.Property(u => u.Language).HasMaxLength(2);
            e.HasIndex(u => u.Email).IsUnique();
            e.Property(u => u.OidcSubject).HasMaxLength(255);
            e.HasIndex(u => u.OidcSubject).IsUnique();
        });
        modelBuilder.Entity<Session>(e =>
        {
            e.HasIndex(s => s.TokenHash).IsUnique();
            e.Property(s => s.UserAgent).HasMaxLength(200);
            e.Property(s => s.SsoSubject).HasMaxLength(255);
            e.Property(s => s.SsoSessionId).HasMaxLength(255);
            e.HasIndex(s => s.SsoSessionId);
            e.HasIndex(s => s.SsoSubject);
        });
        modelBuilder.Entity<SetupLink>().HasIndex(l => l.TokenHash).IsUnique();
        modelBuilder.Entity<Organization>(e =>
        {
            e.Property(o => o.Name).HasMaxLength(160);
            e.HasIndex(o => o.Name).IsUnique();
            JsonColumn(e.Property(o => o.Settings));
        });
        modelBuilder.Entity<Membership>().HasIndex(m => new { m.OrganizationId, m.UserId }).IsUnique();
        modelBuilder.Entity<Category>(e =>
        {
            e.Property(c => c.Key).HasMaxLength(60);
            e.Property(c => c.Name).HasMaxLength(120);
            e.HasIndex(c => new { c.OrganizationId, c.Key }).IsUnique();
        });
        modelBuilder.Entity<Template>().HasMany(t => t.Controls).WithOne().HasForeignKey(c => c.TemplateId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<TemplateControl>(e =>
        {
            e.HasOne(c => c.Category).WithMany().HasForeignKey(c => c.CategoryId).OnDelete(DeleteBehavior.NoAction);
            JsonColumn(e.Property(c => c.Frameworks));
        });
        modelBuilder.Entity<Assessment>(e =>
        {
            e.HasOne<Template>().WithMany().HasForeignKey(a => a.TemplateId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<Schedule>().WithMany().HasForeignKey(a => a.ScheduleId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(a => a.Lead).WithMany().HasForeignKey(a => a.LeadId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.CompletedById).OnDelete(DeleteBehavior.SetNull);
            e.Property(a => a.Score).HasPrecision(5, 1);
            e.HasIndex(a => new { a.OrganizationId, a.Status });
        });
        modelBuilder.Entity<AssessmentItem>(e =>
        {
            e.HasOne(i => i.Assessment).WithMany(a => a.Items).HasForeignKey(i => i.AssessmentId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(i => i.AssessedBy).WithMany().HasForeignKey(i => i.AssessedById).OnDelete(DeleteBehavior.SetNull);
            JsonColumn(e.Property(i => i.Frameworks));
        });
        modelBuilder.Entity<ItemChange>().HasOne(c => c.Item).WithMany().HasForeignKey(c => c.ItemId).OnDelete(DeleteBehavior.Cascade);
        modelBuilder.Entity<Evidence>().HasOne(v => v.Owner).WithMany().HasForeignKey(v => v.OwnerId).OnDelete(DeleteBehavior.SetNull);
        modelBuilder.Entity<EvidenceVersion>(e =>
        {
            e.HasOne(v => v.Evidence).WithMany(v => v.Versions).HasForeignKey(v => v.EvidenceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(v => v.UploadedBy).WithMany().HasForeignKey(v => v.UploadedById).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(v => new { v.EvidenceId, v.Number }).IsUnique();
        });
        modelBuilder.Entity<EvidenceLink>(e =>
        {
            e.HasOne(l => l.Evidence).WithMany(v => v.Links).HasForeignKey(l => l.EvidenceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Item).WithMany(i => i.EvidenceLinks).HasForeignKey(l => l.ItemId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => new { l.EvidenceId, l.ItemId }).IsUnique();
        });
        modelBuilder.Entity<RiskEvidence>(e =>
        {
            e.HasOne(l => l.Evidence).WithMany(v => v.RiskLinks).HasForeignKey(l => l.EvidenceId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(l => l.Risk).WithMany(r => r.Attachments).HasForeignKey(l => l.RiskId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(l => new { l.EvidenceId, l.RiskId }).IsUnique();
        });
        modelBuilder.Entity<ImportRun>(e =>
        {
            e.HasOne(i => i.Evidence).WithMany().HasForeignKey(i => i.EvidenceId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(i => i.ImportedBy).WithMany().HasForeignKey(i => i.ImportedById).OnDelete(DeleteBehavior.SetNull);
            JsonColumn(e.Property(i => i.Facts));
        });
        modelBuilder.Entity<ImportFinding>(e =>
        {
            e.HasOne(f => f.Import).WithMany(i => i.Findings).HasForeignKey(f => f.ImportId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Risk>().WithMany().HasForeignKey(f => f.RiskId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<Risk>(e =>
        {
            e.HasOne(r => r.Category).WithMany().HasForeignKey(r => r.CategoryId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(r => r.Owner).WithMany().HasForeignKey(r => r.OwnerId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne(r => r.DecidedBy).WithMany().HasForeignKey(r => r.DecidedById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(r => r.CreatedById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<AssessmentItem>().WithMany().HasForeignKey(r => r.ItemId).OnDelete(DeleteBehavior.SetNull);
            e.HasIndex(r => new { r.OrganizationId, r.Number }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_Risks_Scale", "\"Likelihood\" BETWEEN 1 AND 5 AND \"Impact\" BETWEEN 1 AND 5"));
        });
        modelBuilder.Entity<RemediationAction>(e =>
        {
            e.HasOne(a => a.Risk).WithMany(r => r.Actions).HasForeignKey(a => a.RiskId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(a => a.Assignee).WithMany().HasForeignKey(a => a.AssigneeId).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.DoneById).OnDelete(DeleteBehavior.SetNull);
            e.HasOne<User>().WithMany().HasForeignKey(a => a.VerifiedById).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<RiskComment>(e =>
        {
            e.HasOne<Risk>().WithMany(r => r.Comments).HasForeignKey(c => c.RiskId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(c => c.Author).WithMany().HasForeignKey(c => c.AuthorId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<Schedule>(e =>
        {
            e.HasOne(s => s.Template).WithMany().HasForeignKey(s => s.TemplateId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(s => s.Lead).WithMany().HasForeignKey(s => s.LeadId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<ImportToken>().HasIndex(t => t.TokenHash).IsUnique();
        modelBuilder.Entity<Webhook>(e =>
        {
            e.Property(w => w.Url).HasMaxLength(500);
            e.HasIndex(w => w.OrganizationId).IsUnique();
        });
        modelBuilder.Entity<WebhookDelivery>(e =>
        {
            e.Property(d => d.Event).HasMaxLength(40);
            e.Property(d => d.Subject).HasMaxLength(300);
            e.Property(d => d.Error).HasMaxLength(20);
            e.HasOne(d => d.Webhook).WithMany().HasForeignKey(d => d.WebhookId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(d => d.NextAttemptAt).HasFilter("\"Status\" = 'Pending'");
            e.HasIndex(d => new { d.OrganizationId, d.CreatedAt });
        });
        // No foreign keys: the log outlives the organisation and the people it names.
        modelBuilder.Entity<AuditEvent>().HasIndex(a => new { a.OrganizationId, a.At });

        foreach (var type in modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType).ToList())
        {
            if (typeof(IOrgOwned).IsAssignableFrom(type))
            {
                var entity = modelBuilder.Entity(type);
                entity.HasQueryFilter(Filter(type));
                entity.HasOne(typeof(Organization), type == typeof(Membership) ? nameof(Membership.Organization) : null)
                    .WithMany().HasForeignKey(nameof(IOrgOwned.OrganizationId)).OnDelete(DeleteBehavior.Cascade);
            }
            if (type.GetProperty("Id")?.PropertyType == typeof(Guid))
            {
                // The application makes the keys. Without this, a new row found through a relation would be taken for an old one.
                modelBuilder.Entity(type).Property("Id").ValueGeneratedNever();
            }
            if (type.GetProperty("RowVersion") is not null)
            {
                modelBuilder.Entity(type).Property<uint>("RowVersion").IsRowVersion();
            }
        }
    }

    /// <summary>row => (Guid?)row.OrganizationId == this.CurrentOrganization</summary>
    private LambdaExpression Filter(Type type)
    {
        var row = Expression.Parameter(type, "row");
        var organization = Expression.Convert(Expression.Property(row, nameof(IOrgOwned.OrganizationId)), typeof(Guid?));
        var current = Expression.Property(Expression.Constant(this), typeof(AuditDb).GetProperty(nameof(CurrentOrganization),
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!);
        return Expression.Lambda(Expression.Equal(organization, current), row);
    }

    private static void JsonColumn<T>(Microsoft.EntityFrameworkCore.Metadata.Builders.PropertyBuilder<T> property)
        where T : class, new()
    {
        property.HasColumnType("jsonb").HasConversion(
            value => JsonSerializer.Serialize(value, Json),
            text => JsonSerializer.Deserialize<T>(text, Json) ?? new T(),
            new ValueComparer<T>(
                (a, b) => JsonSerializer.Serialize(a, Json) == JsonSerializer.Serialize(b, Json),
                value => JsonSerializer.Serialize(value, Json).GetHashCode(StringComparison.Ordinal),
                value => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Json), Json)!));
    }
}
