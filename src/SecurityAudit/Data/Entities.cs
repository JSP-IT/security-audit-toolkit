namespace SecurityAudit.Data;

/// <summary>A row that belongs to one organisation. The database context filters these by the current organisation.</summary>
public interface IOrgOwned
{
    Guid OrganizationId { get; set; }
}

public enum Role
{
    Viewer = 0,
    Contributor = 1,
    Auditor = 2,
    OrgAdmin = 3,
}

public enum Severity
{
    Low = 0,
    Medium = 1,
    High = 2,
    Critical = 3,
}

public enum ControlResult
{
    NotAssessed = 0,
    Met = 1,
    Partial = 2,
    NotMet = 3,
    NotApplicable = 4,
}

public enum AssessmentStatus
{
    InProgress = 0,
    InReview = 1,
    Completed = 2,
}

public enum RiskStatus
{
    Open = 0,
    InTreatment = 1,
    PendingVerification = 2,
    Closed = 3,
    Accepted = 4,
}

public enum ActionStatus
{
    Open = 0,
    InProgress = 1,
    Done = 2,
    Verified = 3,
}

public enum FindingStatus
{
    New = 0,
    RiskCreated = 1,
    Dismissed = 2,
}

public enum DeliveryStatus
{
    Pending = 0,
    Delivered = 1,
    Failed = 2,
}

public sealed class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Email { get; set; }
    public required string Name { get; set; }
    /// <summary>Null until the person has opened the setup link and chosen a password.</summary>
    public string? PasswordHash { get; set; }
    /// <summary>The person at the single sign-on provider ("sub"). Null for a person who signs in only here.</summary>
    public string? OidcSubject { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public bool Disabled { get; set; }
    public string Language { get; set; } = "en";
    public int FailedSignIns { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>The TOTP secret, encrypted with the application's data protection keys.</summary>
    public string? TotpSecret { get; set; }
    public bool TotpEnabled { get; set; }
    /// <summary>The last accepted time step, so that a code works once.</summary>
    public long TotpLastStep { get; set; }
    public List<string> RecoveryCodeHashes { get; set; } = [];
    public DateTime CreatedAt { get; set; }
    public DateTime? LastSignInAt { get; set; }
}

public sealed class Session
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public required string TokenHash { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime LastSeenAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public string? UserAgent { get; set; }
    /// <summary>The person and the session at the single sign-on provider that this session came from. Null after a password.</summary>
    public string? SsoSubject { get; set; }
    public string? SsoSessionId { get; set; }
    /// <summary>For signing out at the provider too, encrypted with the application's data protection keys.</summary>
    public string? IdToken { get; set; }
}

/// <summary>A single-use link with which a person chooses a password. The application sends no email: an administrator passes it on.</summary>
public sealed class SetupLink
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public required string TokenHash { get; set; }
    public DateTime ExpiresAt { get; set; }
}

public sealed class Organization
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string? BusinessId { get; set; }
    public string? Industry { get; set; }
    /// <summary>The language of the built-in templates and categories copied to this organisation: en or fi.</summary>
    public string Language { get; set; } = "en";
    public DateTime CreatedAt { get; set; }
    public OrgSettings Settings { get; set; } = new();
    public int NextRiskNumber { get; set; } = 1;
}

/// <summary>Settings of an organisation, stored as JSON in its row.</summary>
public sealed class OrgSettings
{
    /// <summary>The lowest likelihood × impact score of Medium, High and Critical. Everything below Medium is Low.</summary>
    public int MediumFrom { get; set; } = 5;
    public int HighFrom { get; set; } = 10;
    public int CriticalFrom { get; set; } = 17;
    /// <summary>Names for likelihood and impact 1 to 5. Empty means the built-in names.</summary>
    public List<string> LikelihoodNames { get; set; } = [];
    public List<string> ImpactNames { get; set; } = [];
    /// <summary>The person who verifies a remediation must be another person than the one who did it.</summary>
    public bool SeparateVerifier { get; set; }
    /// <summary>Months after which completed assessments are deleted. Null keeps them.</summary>
    public int? AssessmentRetentionMonths { get; set; }
    /// <summary>Days after the expiry date when evidence is deleted. Null keeps it.</summary>
    public int? EvidenceRetentionDays { get; set; }
    /// <summary>Days after which audit log entries are deleted. Null keeps them.</summary>
    public int? AuditRetentionDays { get; set; }
    /// <summary>Words that reports replace with [redacted], besides the built-in patterns.</summary>
    public List<string> RedactionTerms { get; set; } = [];
    public bool OnboardingDismissed { get; set; }

    public Severity Classify(int score) =>
        score >= CriticalFrom ? Severity.Critical : score >= HighFrom ? Severity.High : score >= MediumFrom ? Severity.Medium : Severity.Low;
}

public sealed class Membership : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public Role Role { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Category : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    /// <summary>A stable key that the built-in templates and the import adapters refer to.</summary>
    public required string Key { get; set; }
    public required string Name { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>A reference to a recognised framework. It helps in comparison and is not a statement of conformity.</summary>
public sealed class FrameworkRef
{
    public required string Framework { get; set; }
    public required string Reference { get; set; }
}

public sealed class Template : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Name { get; set; }
    public string Description { get; set; } = "";
    /// <summary>Grows with every saved change. An assessment records the number it was made from.</summary>
    public int Version { get; set; } = 1;
    public bool Archived { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public List<TemplateControl> Controls { get; set; } = [];
    public uint RowVersion { get; set; }
}

public sealed class TemplateControl : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid TemplateId { get; set; }
    public Guid CategoryId { get; set; }
    public Category? Category { get; set; }
    public required string Code { get; set; }
    public required string Title { get; set; }
    public string Guidance { get; set; } = "";
    public int Weight { get; set; } = 1;
    public bool EvidenceRequired { get; set; }
    public int SortOrder { get; set; }
    public List<FrameworkRef> Frameworks { get; set; } = [];
}

public sealed class Assessment : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Title { get; set; }
    public string Scope { get; set; } = "";
    public string Summary { get; set; } = "";
    public Guid? TemplateId { get; set; }
    public required string TemplateName { get; set; }
    public int TemplateVersion { get; set; }
    public AssessmentStatus Status { get; set; }
    public Guid? LeadId { get; set; }
    public User? Lead { get; set; }
    public DateOnly? DueOn { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public Guid? CompletedById { get; set; }
    /// <summary>Per cent of the weighted controls, saved when the assessment is completed.</summary>
    public decimal? Score { get; set; }
    public Guid? ScheduleId { get; set; }
    public List<AssessmentItem> Items { get; set; } = [];
    public uint RowVersion { get; set; }
}

/// <summary>One control of an assessment: a copy of the template's control, so later template changes do not alter it.</summary>
public sealed class AssessmentItem : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid AssessmentId { get; set; }
    public Assessment? Assessment { get; set; }
    public required string CategoryKey { get; set; }
    public required string CategoryName { get; set; }
    public required string Code { get; set; }
    public required string Title { get; set; }
    public string Guidance { get; set; } = "";
    public int Weight { get; set; }
    public bool EvidenceRequired { get; set; }
    public int SortOrder { get; set; }
    public List<FrameworkRef> Frameworks { get; set; } = [];
    public ControlResult Result { get; set; }
    public string Notes { get; set; } = "";
    public Guid? AssessedById { get; set; }
    public User? AssessedBy { get; set; }
    public DateTime? AssessedAt { get; set; }
    public List<EvidenceLink> EvidenceLinks { get; set; } = [];
    public uint RowVersion { get; set; }
}

/// <summary>One change of an assessment item: who, when, from what to what.</summary>
public sealed class ItemChange : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid ItemId { get; set; }
    public AssessmentItem? Item { get; set; }
    public ControlResult From { get; set; }
    public ControlResult To { get; set; }
    public string Notes { get; set; } = "";
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public DateTime At { get; set; }
}

public sealed class Evidence : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }
    public DateOnly CollectedOn { get; set; }
    public DateOnly? ExpiresOn { get; set; }
    public DateTime CreatedAt { get; set; }
    public List<EvidenceVersion> Versions { get; set; } = [];
    public List<EvidenceLink> Links { get; set; } = [];
    public List<RiskEvidence> RiskLinks { get; set; } = [];
    public uint RowVersion { get; set; }
}

public sealed class EvidenceVersion : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid EvidenceId { get; set; }
    public Evidence? Evidence { get; set; }
    public int Number { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public long Size { get; set; }
    public required string Sha256 { get; set; }
    public bool Encrypted { get; set; }
    public string Note { get; set; } = "";
    public Guid? UploadedById { get; set; }
    public User? UploadedBy { get; set; }
    public DateTime UploadedAt { get; set; }
}

public sealed class EvidenceLink : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid EvidenceId { get; set; }
    public Evidence? Evidence { get; set; }
    public Guid ItemId { get; set; }
    public AssessmentItem? Item { get; set; }
}

public sealed class RiskEvidence : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid EvidenceId { get; set; }
    public Evidence? Evidence { get; set; }
    public Guid RiskId { get; set; }
    public Risk? Risk { get; set; }
}

public sealed class ImportRun : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Adapter { get; set; }
    public required string FormatVersion { get; set; }
    public string? ToolVersion { get; set; }
    public required string FileName { get; set; }
    public required string Sha256 { get; set; }
    public required string Outcome { get; set; }
    /// <summary>Counts and facts from the report, by name.</summary>
    public Dictionary<string, string> Facts { get; set; } = [];
    public Guid? EvidenceId { get; set; }
    public Evidence? Evidence { get; set; }
    public Guid? ImportedById { get; set; }
    public User? ImportedBy { get; set; }
    /// <summary>The name of the access token, when a tool sent the report instead of a person.</summary>
    public string? TokenName { get; set; }
    public DateTime ImportedAt { get; set; }
    public List<ImportFinding> Findings { get; set; } = [];
}

public sealed class ImportFinding : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid ImportId { get; set; }
    public ImportRun? Import { get; set; }
    public Severity Severity { get; set; }
    public required string Code { get; set; }
    public required string Title { get; set; }
    public string Detail { get; set; } = "";
    public required string CategoryKey { get; set; }
    public FindingStatus Status { get; set; }
    public Guid? RiskId { get; set; }
    public int SortOrder { get; set; }
}

public sealed class Risk : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public int Number { get; set; }
    public required string Title { get; set; }
    public string Description { get; set; } = "";
    public Guid? CategoryId { get; set; }
    public Category? Category { get; set; }
    public int Likelihood { get; set; }
    public int Impact { get; set; }
    public int Score { get; set; }
    public Severity Severity { get; set; }
    public RiskStatus Status { get; set; }
    public Guid? OwnerId { get; set; }
    public User? Owner { get; set; }
    public DateOnly? DueOn { get; set; }
    public string Remediation { get; set; } = "";
    public string? AcceptanceReason { get; set; }
    public DateOnly? AcceptedUntil { get; set; }
    public Guid? DecidedById { get; set; }
    public User? DecidedBy { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? ClosingNote { get; set; }
    public Guid? ItemId { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }
    public List<RemediationAction> Actions { get; set; } = [];
    public List<RiskComment> Comments { get; set; } = [];
    public List<RiskEvidence> Attachments { get; set; } = [];
    public uint RowVersion { get; set; }
}

public sealed class RemediationAction : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid RiskId { get; set; }
    public Risk? Risk { get; set; }
    public required string Title { get; set; }
    public string Instructions { get; set; } = "";
    public Guid? AssigneeId { get; set; }
    public User? Assignee { get; set; }
    public DateOnly? DueOn { get; set; }
    public ActionStatus Status { get; set; }
    public DateTime CreatedAt { get; set; }
    public Guid? DoneById { get; set; }
    public DateTime? DoneAt { get; set; }
    public Guid? VerifiedById { get; set; }
    public DateTime? VerifiedAt { get; set; }
    public uint RowVersion { get; set; }
}

public sealed class RiskComment : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid RiskId { get; set; }
    public Guid? AuthorId { get; set; }
    public User? Author { get; set; }
    public required string Body { get; set; }
    public DateTime At { get; set; }
}

public sealed class Schedule : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Title { get; set; }
    public Guid TemplateId { get; set; }
    public Template? Template { get; set; }
    public Guid? LeadId { get; set; }
    public User? Lead { get; set; }
    public int IntervalMonths { get; set; }
    /// <summary>The due date of the next assessment. It is created <see cref="LeadDays"/> before this.</summary>
    public DateOnly NextDueOn { get; set; }
    public int LeadDays { get; set; }
    public bool Enabled { get; set; } = true;
}

/// <summary>A token with which a tool of the organisation may send reports to the import, and nothing else.</summary>
public sealed class ImportToken : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Name { get; set; }
    public required string TokenHash { get; set; }
    public Guid? CreatedById { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
}

/// <summary>Where the organisation's events are sent. At most five for each organisation, and none at first.</summary>
public sealed class Webhook : IOrgOwned
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public required string Name { get; set; }
    public required string Url { get; set; }
    /// <summary>Encrypted with the keys of the data folder, and never sent back.</summary>
    public required string Secret { get; set; }
    public DateTime SecretCreatedAt { get; set; }
    public bool Enabled { get; set; }
    public bool AssessmentCompleted { get; set; }
    public bool RiskCritical { get; set; }
    /// <summary>The redacted report goes with a completed assessment.</summary>
    public bool IncludeReport { get; set; }
    public uint RowVersion { get; set; }
}

/// <summary>An event that waits for sending, and later a line of the history.</summary>
public sealed class WebhookDelivery : IOrgOwned
{
    /// <summary>Also the id of the event and its Idempotency-Key, the same in every attempt.</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrganizationId { get; set; }
    public Guid WebhookId { get; set; }
    public Webhook? Webhook { get; set; }
    public required string Event { get; set; }
    /// <summary>The assessment or risk, for the history.</summary>
    public string Subject { get; set; } = "";
    /// <summary>Exactly what is sent. Emptied after the receiver has it.</summary>
    public required string Body { get; set; }
    public bool ReportLeftOut { get; set; }
    public DeliveryStatus Status { get; set; }
    public int Attempts { get; set; }
    public int? HttpStatus { get; set; }
    /// <summary>A stable code, which the user interface translates.</summary>
    public string? Error { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? LastAttemptAt { get; set; }
    public DateTime? NextAttemptAt { get; set; }
    public uint RowVersion { get; set; }
}

/// <summary>One line of the audit log. The database refuses to change these.</summary>
public sealed class AuditEvent
{
    public long Id { get; set; }
    /// <summary>Null for events of the whole platform, such as a sign-in.</summary>
    public Guid? OrganizationId { get; set; }
    public Guid? UserId { get; set; }
    public required string Actor { get; set; }
    public required string Action { get; set; }
    public string? EntityType { get; set; }
    public Guid? EntityId { get; set; }
    public string Detail { get; set; } = "";
    public DateTime At { get; set; }
}
