using System.Text;
using Microsoft.EntityFrameworkCore;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Files;
using SecurityAudit.Webhooks;

namespace SecurityAudit.Seed;

/// <summary>
/// Fictitious organisations, people, assessments and risks for trying the application out and for the screenshots.
/// The password is public, so this is never for real use, and it is only added to an empty database.
/// </summary>
public sealed class DemoData(IServiceScopeFactory scopes, TimeProvider clock, ILogger<DemoData> log)
{
    public const string Password = "demo-password-1234";
    private DateTime Now => clock.UtcNow();

    private sealed record People(User Admin, User Auditor, User Contributor, User Viewer);

    public async Task AddAsync(string language, CancellationToken cancel)
    {
        var fi = language == "fi";
        string T(string english, string finnish) => fi ? finnish : english;
        People people;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AuditDb>();
            if (await db.Users.AnyAsync(cancel))
            {
                return;
            }
            User Person(string name, string email, bool admin = false)
            {
                var user = new User { Name = name, Email = email, Language = language, IsPlatformAdmin = admin, CreatedAt = Now.AddMonths(-14) };
                user.PasswordHash = Secrets.HashPassword(user, Password);
                db.Users.Add(user);
                return user;
            }
            people = new People(Person("Aino Admin", "admin@example.com", admin: true), Person("Eero Example", "auditor@example.com"),
                Person("Sofia Sample", "contributor@example.com"), Person("Ville Viewer", "viewer@example.com"));
            await db.SaveChangesAsync(cancel);
        }
        await AddOrganizationAsync(T("Example Engineering Ltd", "Esimerkki Suunnittelu Oy"), T("Engineering", "Suunnittelu"), language, people, full: true, T, cancel);
        await AddOrganizationAsync(T("Sample Bakery Ltd", "Mallileipomo Oy"), T("Food", "Elintarvike"), language, people, full: false, T, cancel);
        log.LogWarning("Demonstration data was added. Its password is public: do not use this installation for real information.");
    }

    private async Task AddOrganizationAsync(string name, string industry, string language, People people, bool full, Func<string, string, string> t, CancellationToken cancel)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<AuditDb>();
        var tenant = services.GetRequiredService<Tenant>();
        var current = services.GetRequiredService<CurrentUser>();
        var audit = services.GetRequiredService<AuditLog>();
        var files = services.GetRequiredService<FileStore>();
        var webhooks = services.GetRequiredService<WebhookOutbox>();
        var today = clock.Today();

        var organization = new Organization { Name = name, Industry = industry, Language = language, CreatedAt = Now.AddMonths(-13) };
        tenant.Enter(organization.Id, Role.OrgAdmin);
        db.Organizations.Add(organization);
        await db.SaveChangesAsync(cancel);
        db.Users.AttachRange(people.Admin, people.Auditor, people.Contributor, people.Viewer);
        current.User = await db.Users.SingleAsync(u => u.Id == people.Auditor.Id, cancel);
        foreach (var (user, role) in new[] { (people.Admin, Role.OrgAdmin), (people.Auditor, Role.Auditor), (people.Contributor, Role.Contributor), (people.Viewer, Role.Viewer) }.Take(full ? 4 : 2))
        {
            db.Memberships.Add(new Membership { UserId = user.Id, Role = role, CreatedAt = Now.AddMonths(-13) });
        }
        var (categories, templates) = Catalogue.For(organization.Id, language, Now.AddMonths(-13));
        db.Categories.AddRange(categories);
        db.Templates.AddRange(templates);
        audit.Add("organization.created", "organization", organization.Id, organization.Name);
        await db.SaveChangesAsync(cancel);

        // Each character is the result of one control, in groups of three: + met, / partly met, - not met, 0 not applicable, ? not assessed.
        async Task<Assessment> AssessAsync(string title, string results, int monthsAgo, bool completed, int template = 0)
        {
            var at = Now.AddMonths(-monthsAgo);
            var assessment = AssessmentEndpoints.FromTemplate(templates[template], title, at.AddDays(-9));
            results = results.Replace(" ", "", StringComparison.Ordinal);
            assessment.LeadId = people.Auditor.Id;
            assessment.Scope = t("The office network, cloud services and laptops of the whole company.", "Koko yrityksen toimistoverkko, pilvipalvelut ja kannettavat tietokoneet.");
            for (var i = 0; i < assessment.Items.Count; i++)
            {
                var item = assessment.Items[i];
                item.Result = results[i] switch { '+' => ControlResult.Met, '/' => ControlResult.Partial, '-' => ControlResult.NotMet, '0' => ControlResult.NotApplicable, _ => ControlResult.NotAssessed };
                if (item.Result == ControlResult.NotAssessed)
                {
                    continue;
                }
                (item.AssessedById, item.AssessedAt) = (people.Contributor.Id, at.AddDays(-3));
                item.Notes = item.Result switch
                {
                    ControlResult.Partial => t("In place for most systems. Two exceptions are listed in the evidence.", "Käytössä useimmissa järjestelmissä. Kaksi poikkeusta on kirjattu näyttöön."),
                    ControlResult.NotMet => t("Not in place. Agreed to plan the work with the IT partner.", "Ei käytössä. Sovittu työn suunnittelusta IT-kumppanin kanssa."),
                    ControlResult.NotApplicable => t("The company does not make software of its own.", "Yritys ei tee omia ohjelmistoja."),
                    _ => "",
                };
                db.ItemChanges.Add(new ItemChange { ItemId = item.Id, From = ControlResult.NotAssessed, To = item.Result, Notes = item.Notes, UserId = people.Contributor.Id, At = at.AddDays(-3) });
            }
            assessment.DueOn = completed ? DateOnly.FromDateTime(at) : today.AddDays(full ? 12 : -6);
            if (completed)
            {
                (assessment.Status, assessment.CompletedAt, assessment.CompletedById) = (AssessmentStatus.Completed, at, people.Auditor.Id);
                assessment.Score = Scoring.Score(assessment.Items.Select(i => (i.Result, i.Weight)));
            }
            db.Assessments.Add(assessment);
            await db.SaveChangesAsync(cancel);
            return assessment;
        }

        if (!full)
        {
            await AssessAsync(t("Yearly security assessment", "Vuosittainen tietoturvakatselmus") + $" {today.Year}", "+/- /-- +/- /+/ +/- --/ -/+ /-/ --- --/ /0- -/- /+-", 0, completed: false);
            return;
        }

        await AssessAsync(t("First security assessment", "Ensimmäinen tietoturvakatselmus"), "+-- /-- +-- +/- +// --- +/- -// --/ --- +0- -/- -/-", 12, completed: true);
        var spring = await AssessAsync(t("Follow-up assessment", "Seurantakatselmus"), "++/ /-- ++/ ++/ +// -/- +/+ /-/ /-/ /-- +0/ /-/ +/-", 6, completed: true);
        spring.Summary = t("Backups and updates have improved. Administrator accounts still lack the second step in sign-in.", "Varmuuskopiointi ja päivitykset ovat parantuneet. Ylläpitotunnuksilta puuttuu yhä kirjautumisen toinen vaihe.");
        var latest = await AssessAsync(t("Yearly security assessment", "Vuosittainen tietoturvakatselmus") + $" {today.Year}", "+++ +++ ++/ +++ ++/ /-/ +++ +++ +/+ +-+ +0+ +/+ ++/", 0, completed: true);
        latest.Summary = t(
            "The company's basic protection is in good shape, and the result has improved clearly in a year. The most important next steps are deleting old data, practising the incident plan and reacting to alerts outside office hours.",
            "Yrityksen perussuojaus on hyvässä kunnossa, ja tulos on parantunut selvästi vuodessa. Tärkeimmät seuraavat askeleet ovat vanhojen tietojen poistaminen, poikkeamaohjeen harjoittelu ja hälytyksiin reagointi työajan ulkopuolella.");
        await AssessAsync(t("Recovery readiness check", "Toipumisvalmiuden tarkistus"), "+/+ +/? ??? ???", 0, completed: false, template: 2);
        await db.SaveChangesAsync(cancel);

        async Task<Evidence> EvidenceAsync(string title, string file, string text, int collectedDaysAgo, int? expiresInDays, params string[] codes)
        {
            var evidence = new Evidence { Title = title, OwnerId = people.Contributor.Id, CollectedOn = today.AddDays(-collectedDaysAgo), ExpiresOn = expiresInDays is { } days ? today.AddDays(days) : null, CreatedAt = Now.AddDays(-collectedDaysAgo) };
            evidence.Links.AddRange(latest.Items.Where(i => codes.Contains(i.Code)).Select(i => new EvidenceLink { ItemId = i.Id }));
            db.Evidence.Add(evidence);
            await EvidenceEndpoints.AddVersionAsync(db, tenant, files, evidence, 1, file, Encoding.UTF8.GetBytes(text), "", people.Contributor.Id, Now.AddDays(-collectedDaysAgo), cancel);
            audit.Add("evidence.created", "evidence", evidence.Id, title, user: people.Contributor);
            return evidence;
        }
        await EvidenceAsync(t("User account review", "Käyttäjätunnusten tarkistus"), "account-review.csv", "account,owner,status\naino@example.com,Aino Admin,active\nformer@example.com,,removed\n", 20, 345, "IAM-1", "IAM-2", "IAM-3");
        await EvidenceAsync(t("Sign-in policy of the cloud services", "Pilvipalvelujen kirjautumiskäytäntö"), "sign-in-policy.txt", "Second step: required for everyone\nExceptions: none\n", 18, 160, "MFA-1", "MFA-2", "MFA-3");
        await EvidenceAsync(t("Backup job report", "Varmuuskopiointiraportti"), "backup-report.log", "backup 10.0.0.12 files OK\nbackup 10.0.0.14 mail OK\nReport sent to it@example.com\n", 15, 16, "BAC-1", "BAC-2");
        await EvidenceAsync(t("Update status of devices", "Laitteiden päivitystila"), "updates.csv", "device,state\nLAPTOP-01,current\nLAPTOP-02,current\n", 40, -3, "UPD-1", "UPD-2");
        await EvidenceAsync(t("Security training attendance", "Tietoturvakoulutuksen osallistujat"), "training.csv", "person,date\nAino Admin,2026-10-05\nSofia Sample,2026-10-05\n", 60, 305, "AWA-1");
        await EvidenceAsync(t("Encryption state of laptops", "Kannettavien salauksen tila"), "encryption.csv", "device,encrypted\nLAPTOP-01,yes\nLAPTOP-02,yes\n", 25, null, "ENC-1", "END-1", "END-2");
        await EvidenceAsync(t("Incident response plan", "Poikkeamaohje"), "incident-plan.md", "# Incident plan\n\n1. Call the IT partner.\n2. Isolate the device.\n3. Write down what happened.\n", 90, 275, "INC-1", "BCP-1", "SUP-1");
        await db.SaveChangesAsync(cancel);

        var imports = services.GetRequiredService<ImportService>();
        async Task<ImportRun> ImportAsync(string file)
        {
            await using var stream = typeof(DemoData).Assembly.GetManifestResourceStream($"examples/{file}")!;
            using var memory = new MemoryStream();
            await stream.CopyToAsync(memory, cancel);
            return await imports.ImportAsync(new FormFile(memory, 0, memory.Length, "file", file), null, null, [], false, people.Auditor.Id, null, cancel);
        }
        var restore = await ImportAsync("restore-evidence.json");
        var retention = await ImportAsync("data-retention-auditor.json");
        await ImportAsync("asset-inventory.csv");

        async Task<Risk> RiskAsync(string title, string description, string category, int likelihood, int impact, User owner, int? due, string remediation, int createdMonthsAgo, params (string Title, User Assignee, int Due, ActionStatus Status)[] actions)
        {
            var risk = await RiskEndpoints.NewRiskAsync(new RiskEndpoints.RiskRequest(title, description, categories.Single(c => c.Key == category).Id, likelihood, impact, owner.Id, due is { } d ? today.AddDays(d) : null, remediation, null),
                db, tenant, current, audit, webhooks, clock, cancel);
            risk.CreatedAt = Now.AddMonths(-createdMonthsAgo);
            foreach (var action in actions)
            {
                risk.Status = RiskStatus.InTreatment;
                risk.Actions.Add(new RemediationAction
                {
                    Title = action.Title,
                    AssigneeId = action.Assignee.Id,
                    DueOn = today.AddDays(action.Due),
                    Status = action.Status,
                    CreatedAt = risk.CreatedAt,
                    DoneAt = action.Status is ActionStatus.Done or ActionStatus.Verified ? Now.AddDays(-5) : null,
                    DoneById = action.Status is ActionStatus.Done or ActionStatus.Verified ? action.Assignee.Id : null,
                });
            }
            await db.SaveChangesAsync(cancel);
            return risk;
        }
        var restoreRisk = await RiskAsync(t("Restoring the inventory database failed in the test", "Varastotietokannan palautus epäonnistui testissä"), t("The restore test showed that the invoices table is missing from the backup.", "Palautustesti osoitti, että laskutaulu puuttuu varmuuskopiosta."),
            "backup-recovery", 3, 5, people.Auditor, 14, t("Add the table to the backup job and repeat the restore test.", "Lisää taulu varmuuskopiointiin ja toista palautustesti."), 0,
            (t("Correct the backup job", "Korjaa varmuuskopiointityö"), people.Contributor, 5, ActionStatus.InProgress), (t("Repeat the restore test", "Toista palautustesti"), people.Contributor, 14, ActionStatus.Open));
        var finding = restore.Findings.First(f => f.Severity == Severity.High);
        (finding.Status, finding.RiskId) = (FindingStatus.RiskCreated, restoreRisk.Id);
        restoreRisk.Attachments.Add(new RiskEvidence { EvidenceId = restore.EvidenceId!.Value });
        restoreRisk.Comments.Add(new RiskComment { AuthorId = people.Contributor.Id, Body = t("The IT partner has promised a new job by Friday.", "IT-kumppani lupasi uuden ajon perjantaihin mennessä."), At = Now.AddDays(-1) });

        var retentionRisk = await RiskAsync(t("Old applicant and customer data is not deleted", "Vanhoja hakija- ja asiakastietoja ei poisteta"), t("Files have been kept years over their retention period.", "Tiedostoja on säilytetty vuosia yli säilytysajan."),
            "data-retention", 5, 4, people.Contributor, -4, t("Delete the expired files and make the deletion a monthly routine.", "Poista vanhentuneet tiedostot ja tee poistosta kuukausittainen rutiini."), 2,
            (t("Delete the files that the report lists", "Poista raportissa luetellut tiedostot"), people.Contributor, -4, ActionStatus.Open), (t("Write the retention routine", "Kirjoita säilytysohje"), people.Auditor, 20, ActionStatus.Open));
        retentionRisk.Attachments.Add(new RiskEvidence { EvidenceId = retention.EvidenceId!.Value });

        await RiskAsync(t("Nobody sees alerts outside office hours", "Kukaan ei näe hälytyksiä työajan ulkopuolella"), "", "logging-monitoring", 4, 3, people.Auditor, 45, t("Agree on duty hours with the IT partner.", "Sovi päivystyksestä IT-kumppanin kanssa."), 5);
        var waiting = await RiskAsync(t("The incident plan has not been practised", "Poikkeamaohjetta ei ole harjoiteltu"), "", "incident-response", 3, 3, people.Contributor, 7, "", 6,
            (t("Hold a one-hour tabletop exercise", "Pidä tunnin pöytäharjoitus"), people.Contributor, -2, ActionStatus.Done));
        waiting.Status = RiskStatus.PendingVerification;
        var minor = await RiskAsync(t("Deputy for the payroll contact is missing", "Palkanlaskennan yhteyshenkilöltä puuttuu sijainen"), "", "business-continuity", 2, 2, people.Auditor, 60, "", 1);
        minor.Description = t("Only one person knows the contact at the payroll service.", "Vain yksi henkilö tuntee palkkapalvelun yhteyshenkilön.");
        var accepted = await RiskAsync(t("The meeting room display runs unsupported software", "Neuvotteluhuoneen näytön ohjelmisto ei ole enää tuettu"), "", "update-management", 2, 3, people.Admin, null, "", 8);
        (accepted.Status, accepted.AcceptanceReason, accepted.AcceptedUntil, accepted.DecidedById, accepted.DecidedAt) = (RiskStatus.Accepted,
            t("The display is in a separate network and is replaced next summer.", "Näyttö on erillisessä verkossa ja uusitaan ensi kesänä."), today.AddDays(190), people.Auditor.Id, Now.AddMonths(-2));
        foreach (var (title, category, likelihood, impact, opened, closed) in new[]
        {
            (t("Administrator accounts without the second step", "Ylläpitotunnukset ilman toista vaihetta"), "mfa", 4, 5, 12, 5),
            (t("Laptops without encryption", "Kannettavat ilman salausta"), "encryption", 3, 5, 12, 7),
            (t("Accounts of people who have left", "Lähteneiden henkilöiden tunnukset"), "iam", 4, 4, 11, 3),
            (t("Default password in the guest network router", "Oletussalasana vierasverkon reitittimessä"), "admin-privileges", 3, 4, 6, 4),
        })
        {
            var risk = await RiskAsync(title, "", category, likelihood, impact, people.Contributor, null, "", opened, (t("Correct and check", "Korjaa ja tarkista"), people.Contributor, -30 * closed, ActionStatus.Verified));
            (risk.Status, risk.ClosedAt, risk.DecidedAt, risk.DecidedById, risk.ClosingNote) = (RiskStatus.Closed, Now.AddMonths(-closed), Now.AddMonths(-closed), people.Auditor.Id, t("Checked from the settings.", "Tarkistettu asetuksista."));
        }
        db.Schedules.Add(new Schedule { Title = t("Yearly security assessment", "Vuosittainen tietoturvakatselmus"), TemplateId = templates[0].Id, LeadId = people.Auditor.Id, IntervalMonths = 12, NextDueOn = today.AddMonths(11), LeadDays = 30 });
        db.Schedules.Add(new Schedule { Title = t("Recovery readiness check", "Toipumisvalmiuden tarkistus"), TemplateId = templates[2].Id, LeadId = people.Auditor.Id, IntervalMonths = 6, NextDueOn = today.AddMonths(5), LeadDays = 14 });
        await db.SaveChangesAsync(cancel);
    }
}
