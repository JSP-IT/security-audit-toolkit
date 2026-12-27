using System.Globalization;

namespace SecurityAudit.Reports;

/// <summary>The fixed texts of the reports in both languages.</summary>
public sealed class ReportTexts(string language)
{
    private static readonly Dictionary<string, (string En, string Fi)> Texts = new()
    {
        ["executive"] = ("Executive summary", "Johdon yhteenveto"),
        ["technical"] = ("Technical assessment report", "Tekninen katselmusraportti"),
        ["remediation"] = ("Remediation action plan", "Korjaussuunnitelma"),
        ["comparison"] = ("Historical comparison", "Vertailu aiempaan"),
        ["notice"] = (
            "This is an internal assessment, made by the organisation or its adviser from the information that was available. It is not a certification, an audit opinion of an accredited body or a statement of regulatory compliance. References to frameworks help in comparison and do not show conformity with them.",
            "Tämä on sisäinen katselmus, jonka organisaatio tai sen neuvonantaja on tehnyt käytettävissä olleiden tietojen perusteella. Se ei ole sertifiointi, akkreditoidun toimielimen lausunto eikä osoitus lakien tai määräysten noudattamisesta. Viittaukset viitekehyksiin auttavat vertailussa eivätkä osoita niiden vaatimusten täyttymistä."),
        ["redacted"] = ("Known patterns of sensitive information have been replaced in this report. Read it through before sharing it.", "Tunnetut arkaluonteisten tietojen muodot on korvattu tässä raportissa. Lue raportti läpi ennen jakamista."),
        ["generated"] = ("Generated", "Luotu"),
        ["by"] = ("by", "tekijä"),
        ["page"] = ("Page", "Sivu"),
        ["assessment"] = ("Assessment", "Katselmus"),
        ["scope"] = ("Scope", "Rajaus"),
        ["template"] = ("Template", "Mallipohja"),
        ["status"] = ("Status", "Tila"),
        ["lead"] = ("Lead", "Vastuuhenkilö"),
        ["completed"] = ("Completed", "Valmistunut"),
        ["not_completed"] = ("Not completed: the results may still change.", "Kesken: tulokset voivat vielä muuttua."),
        ["conclusions"] = ("Conclusions", "Johtopäätökset"),
        ["score"] = ("Overall result", "Kokonaistulos"),
        ["score_note"] = ("Weighted share of the applicable controls: met counts fully, partly met by half.", "Sovellettavien kontrollien painotettu osuus: toteutunut lasketaan kokonaan, osittain toteutunut puolikkaana."),
        ["change"] = ("Change from", "Muutos edelliseen"),
        ["points"] = ("points", "prosenttiyksikköä"),
        ["key_figures"] = ("Key figures", "Tunnusluvut"),
        ["open_risks"] = ("Open risks", "Avoimet riskit"),
        ["accepted_risks"] = ("Accepted risks", "Hyväksytyt riskit"),
        ["closed_risks"] = ("Closed risks", "Suljetut riskit"),
        ["open_actions"] = ("Open actions", "Avoimet toimenpiteet"),
        ["overdue_actions"] = ("Overdue actions", "Myöhässä olevat toimenpiteet"),
        ["evidence_coverage"] = ("Controls with the required evidence", "Kontrollit, joilla on vaadittu näyttö"),
        ["categories"] = ("Results by category", "Tulokset osa-alueittain"),
        ["category"] = ("Category", "Osa-alue"),
        ["risks_by_severity"] = ("Open risks by severity", "Avoimet riskit vakavuuden mukaan"),
        ["severity"] = ("Severity", "Vakavuus"),
        ["count"] = ("Count", "Määrä"),
        ["top_risks"] = ("Most serious open risks", "Vakavimmat avoimet riskit"),
        ["gaps"] = ("Most important gaps", "Tärkeimmät puutteet"),
        ["risk"] = ("Risk", "Riski"),
        ["risks"] = ("Risks", "Riskit"),
        ["owner"] = ("Owner", "Vastuuhenkilö"),
        ["due"] = ("Due", "Määräpäivä"),
        ["control"] = ("Control", "Kontrolli"),
        ["controls"] = ("Controls", "Kontrollit"),
        ["result"] = ("Result", "Tulos"),
        ["weight"] = ("Weight", "Painoarvo"),
        ["notes"] = ("Notes", "Havainnot"),
        ["evidence"] = ("Evidence", "Näyttö"),
        ["frameworks"] = ("Frameworks", "Viitekehykset"),
        ["action"] = ("Action", "Toimenpide"),
        ["actions"] = ("Actions", "Toimenpiteet"),
        ["assignee"] = ("Assignee", "Tekijä"),
        ["remediation_text"] = ("Remediation", "Korjausohje"),
        ["reason"] = ("Reason", "Perustelu"),
        ["until"] = ("Until", "Voimassa"),
        ["likelihood"] = ("Likelihood", "Todennäköisyys"),
        ["impact"] = ("Impact", "Vaikutus"),
        ["risk_score"] = ("Risk score", "Riskiluku"),
        ["none"] = ("None.", "Ei yhtään."),
        ["earlier"] = ("Earlier", "Aiempi"),
        ["later"] = ("Later", "Myöhempi"),
        ["improved"] = ("Improved", "Parantunut"),
        ["worsened"] = ("Worsened", "Heikentynyt"),
        ["unchanged"] = ("Unchanged", "Ennallaan"),
        ["new_control"] = ("Not in the earlier one", "Ei aiemmassa"),
        ["removed_control"] = ("Not in the later one", "Ei myöhemmässä"),
        ["difference"] = ("Change", "Muutos"),
        ["measure"] = ("Measure", "Mittari"),
        ["value"] = ("Value", "Arvo"),
        ["overdue"] = ("overdue", "myöhässä"),
        ["ControlResult.NotAssessed"] = ("Not assessed", "Arvioimatta"),
        ["ControlResult.Met"] = ("Met", "Toteutuu"),
        ["ControlResult.Partial"] = ("Partly met", "Toteutuu osittain"),
        ["ControlResult.NotMet"] = ("Not met", "Ei toteudu"),
        ["ControlResult.NotApplicable"] = ("Not applicable", "Ei sovelleta"),
        ["Severity.Low"] = ("Low", "Matala"),
        ["Severity.Medium"] = ("Medium", "Kohtalainen"),
        ["Severity.High"] = ("High", "Korkea"),
        ["Severity.Critical"] = ("Critical", "Kriittinen"),
        ["AssessmentStatus.InProgress"] = ("In progress", "Kesken"),
        ["AssessmentStatus.InReview"] = ("In review", "Tarkistettavana"),
        ["AssessmentStatus.Completed"] = ("Completed", "Valmis"),
        ["RiskStatus.Open"] = ("Open", "Avoin"),
        ["RiskStatus.InTreatment"] = ("In treatment", "Käsittelyssä"),
        ["RiskStatus.PendingVerification"] = ("Waiting for verification", "Odottaa varmistusta"),
        ["RiskStatus.Closed"] = ("Closed", "Suljettu"),
        ["RiskStatus.Accepted"] = ("Accepted", "Hyväksytty"),
        ["ActionStatus.Open"] = ("Open", "Avoin"),
        ["ActionStatus.InProgress"] = ("In progress", "Työn alla"),
        ["ActionStatus.Done"] = ("Done", "Tehty"),
        ["ActionStatus.Verified"] = ("Verified", "Varmistettu"),
    };

    public string Language { get; } = language;
    public CultureInfo Culture { get; } = CultureInfo.GetCultureInfo(language == "fi" ? "fi-FI" : "en-GB");
    public string this[string key] => Language == "fi" ? Texts[key].Fi : Texts[key].En;
    public string Of<T>(T value)
        where T : struct, Enum => this[$"{typeof(T).Name}.{value}"];
    /// <summary>The beginning of the name of the file, in plain letters.</summary>
    public string FileName(string kind) => Language != "fi" ? kind : this[kind].ToLowerInvariant().Replace(' ', '-').Replace('ä', 'a').Replace('ö', 'o');
    public string Date(DateOnly? date) => date?.ToString(Language == "fi" ? "d.M.yyyy" : "d MMM yyyy", Culture) ?? "–";
    public string Time(DateTime at) => $"{Date(DateOnly.FromDateTime(at))} {at.ToString(Language == "fi" ? "H.mm" : "HH:mm", CultureInfo.InvariantCulture)}";
    public string Percent(decimal? value) => value is { } v ? v.ToString("0.#", Culture) + (Language == "fi" ? "\u00a0%" : "%") : "–";
}
