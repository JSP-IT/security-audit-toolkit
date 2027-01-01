using System.Globalization;
using System.Text.Json;
using SecurityAudit.Data;

namespace SecurityAudit.Imports;

/// <summary>
/// The privacy summary of Document Privacy Studio, version 1: which checks found something in a document, without names or
/// values. The tool gives no severities on purpose, so the rule is here and in docs/import-formats.md.
/// </summary>
public sealed class DocumentPrivacyAdapter : IImportAdapter
{
    /// <summary>A PDF has no tracked changes, but the same check finds that it keeps its earlier versions.</summary>
    private const string EarlierVersions = "pdf.earlier_versions";

    /// <summary>The checks of the tool. One that the file does not mention has not been made.</summary>
    private static readonly string[] Checks = ["people", "properties", "comments", "tracked_changes", "external_references", "embedded_objects", "macros", "hidden_content", "archive"];

    /// <summary>The rules that the tool documents, in plain words. Another one is shown as the file has it.</summary>
    private static readonly Dictionary<string, (string En, string Fi)> Rules = new()
    {
        ["ooxml.core.creator"] = ("author", "tekijä"),
        ["ooxml.core.last_modified_by"] = ("last modified by", "viimeksi muokannut"),
        ["ooxml.app.company"] = ("company or organisation", "yritys tai organisaatio"),
        ["ooxml.app.manager"] = ("manager", "esihenkilö"),
        ["ooxml.people.list"] = ("list of people", "henkilöluettelo"),
        ["ooxml.digital_signatures"] = ("digital signatures", "sähköiset allekirjoitukset"),
        ["ooxml.core.dates"] = ("dates of making, changing and printing", "luonti-, muokkaus- ja tulostusajat"),
        ["ooxml.core.revision"] = ("revision number", "version järjestysnumero"),
        ["ooxml.core.descriptive"] = ("title, subject and other descriptions", "otsikko, aihe ja muut kuvaustiedot"),
        ["ooxml.app.application"] = ("application and its version", "sovellus ja sen versio"),
        ["ooxml.app.template"] = ("name of the template", "mallipohjan nimi"),
        ["ooxml.app.total_editing_time"] = ("total editing time", "muokkausaika yhteensä"),
        ["ooxml.custom.properties"] = ("custom properties", "mukautetut ominaisuudet"),
        ["ooxml.docx.revision_save_ids"] = ("identifiers of editing sessions", "muokkauskertojen tunnisteet"),
        ["ooxml.printer_settings"] = ("printer settings", "tulostimen asetukset"),
        ["ooxml.comments"] = ("comments", "kommentit"),
        ["ooxml.docx.tracked_changes"] = ("tracked changes", "jäljitetyt muutokset"),
        ["ooxml.docx.track_changes_on"] = ("change tracking is on", "muutosten jäljitys on päällä"),
        ["ooxml.xlsx.revision_log"] = ("history of a shared workbook", "jaetun työkirjan muutoshistoria"),
        ["ooxml.rels.hyperlinks"] = ("links", "linkit"),
        ["ooxml.rels.external_resources"] = ("resources outside the document", "asiakirjan ulkopuoliset resurssit"),
        ["ooxml.rels.file_paths"] = ("local or network file paths", "paikalliset tai verkon tiedostopolut"),
        ["ooxml.app.hyperlink_base"] = ("base address of links", "linkkien perusosoite"),
        ["ooxml.embedded.objects"] = ("embedded objects and files", "upotetut objektit ja tiedostot"),
        ["ooxml.macros.vba_project"] = ("VBA macros", "VBA-makrot"),
        ["ooxml.macros.macro_enabled_type"] = ("file type that allows macros", "makrot salliva tiedostotyyppi"),
        ["ooxml.macros.excel4_macro_sheets"] = ("Excel 4.0 macro sheets", "Excel 4.0 -makrotaulukot"),
        ["ooxml.macros.activex_controls"] = ("ActiveX controls", "ActiveX-komponentit"),
        ["ooxml.xlsx.hidden_sheets"] = ("hidden worksheets", "piilotetut laskentataulukot"),
        ["ooxml.pptx.hidden_slides"] = ("hidden slides", "piilotetut diat"),
        ["ooxml.pptx.speaker_notes"] = ("speaker notes", "puhujan muistiinpanot"),
        ["ooxml.docx.hidden_text"] = ("hidden text", "piiloteksti"),
        ["ooxml.thumbnail"] = ("preview image", "esikatselukuva"),
        ["ooxml.custom_xml_parts"] = ("custom XML data", "mukautetut XML-tiedot"),
        ["odf.meta.initial_creator"] = ("first author", "alkuperäinen tekijä"),
        ["odf.meta.creator"] = ("last modified by", "viimeksi muokannut"),
        ["odf.meta.printed_by"] = ("printed by", "tulostaja"),
        ["odf.digital_signatures"] = ("digital signatures", "sähköiset allekirjoitukset"),
        ["odf.meta.dates"] = ("dates of making, changing and printing", "luonti-, muokkaus- ja tulostusajat"),
        ["odf.meta.editing_statistics"] = ("number and time of edits", "muokkausten määrä ja kesto"),
        ["odf.meta.generator"] = ("application and its version", "sovellus ja sen versio"),
        ["odf.meta.descriptive"] = ("title, subject and other descriptions", "otsikko, aihe ja muut kuvaustiedot"),
        ["odf.meta.user_defined"] = ("custom properties", "mukautetut ominaisuudet"),
        ["odf.settings.printer_name"] = ("name of the printer", "tulostimen nimi"),
        ["odf.annotations"] = ("comments", "kommentit"),
        ["odf.tracked_changes"] = ("tracked changes", "jäljitetyt muutokset"),
        ["odf.settings.record_changes"] = ("change tracking is on", "muutosten jäljitys on päällä"),
        ["odf.links.hyperlinks"] = ("links", "linkit"),
        ["odf.links.external_resources"] = ("resources outside the document", "asiakirjan ulkopuoliset resurssit"),
        ["odf.links.file_paths"] = ("local or network file paths", "paikalliset tai verkon tiedostopolut"),
        ["odf.meta.template"] = ("reference to the template", "viittaus mallipohjaan"),
        ["odf.embedded.objects"] = ("embedded objects", "upotetut objektit"),
        ["odf.macros.basic"] = ("Basic macros", "Basic-makrot"),
        ["odf.macros.scripts"] = ("scripts", "komentosarjat"),
        ["odf.macros.event_listeners"] = ("macros that start from an event", "tapahtumasta käynnistyvät makrot"),
        ["odf.hidden.text"] = ("hidden text, paragraphs and sections", "piilotetut tekstit, kappaleet ja osat"),
        ["odf.thumbnail"] = ("preview image", "esikatselukuva"),
        ["pdf.info.author"] = ("author", "tekijä"),
        ["pdf.xmp.creator"] = ("author in the XMP metadata", "tekijä XMP-metatiedoissa"),
        ["pdf.signatures"] = ("digital signatures", "sähköiset allekirjoitukset"),
        ["pdf.info.dates"] = ("dates of making and changing", "luonti- ja muokkausajat"),
        ["pdf.info.descriptive"] = ("title, subject and keywords", "otsikko, aihe ja avainsanat"),
        ["pdf.info.application"] = ("application and its version", "sovellus ja sen versio"),
        ["pdf.info.custom"] = ("custom properties", "mukautetut ominaisuudet"),
        ["pdf.xmp.properties"] = ("XMP metadata", "XMP-metatiedot"),
        ["pdf.xmp.history"] = ("editing history in the XMP metadata", "muokkaushistoria XMP-metatiedoissa"),
        ["pdf.xmp.other"] = ("metadata of pages, pictures or other parts", "sivujen, kuvien tai muiden osien metatiedot"),
        ["pdf.annotations"] = ("comments and markings", "kommentit ja merkinnät"),
        [EarlierVersions] = ("earlier versions in the file", "aiemmat versiot tiedostossa"),
        ["pdf.links.hyperlinks"] = ("links", "linkit"),
        ["pdf.links.external_resources"] = ("other files and addresses", "muut tiedostot ja osoitteet"),
        ["pdf.links.file_paths"] = ("local or network file paths", "paikalliset tai verkon tiedostopolut"),
        ["pdf.attachments"] = ("attached files", "liitetiedostot"),
        ["pdf.embedded_media"] = ("embedded media", "upotettu media"),
        ["pdf.javascript"] = ("JavaScript", "JavaScript-koodi"),
        ["pdf.automatic_actions"] = ("automatic actions", "itsestään käynnistyvät toiminnot"),
        ["pdf.form_fields"] = ("filled form fields", "täytetyt lomakekentät"),
        ["pdf.hidden_annotations"] = ("hidden markings and fields", "piilotetut merkinnät ja kentät"),
        ["pdf.hidden_layers"] = ("hidden layers", "piilotetut tasot"),
        ["pdf.invisible_text"] = ("pages with invisible text", "sivut, joilla on näkymätöntä tekstiä"),
        ["pdf.pages_without_text"] = ("pages without text, such as scanned papers", "sivut ilman tekstiä, esimerkiksi skannatut paperit"),
        ["pdf.application_data"] = ("data of applications", "sovellusten tiedot"),
        ["pdf.thumbnails"] = ("preview images of pages", "sivujen esikatselukuvat"),
        ["archive.unsafe_entry_names"] = ("unsafe names inside the file", "vaaralliset nimet tiedoston sisällä"),
        ["archive.duplicate_entry_names"] = ("the same name twice inside the file", "sama nimi kahdesti tiedoston sisällä"),
        ["archive.encrypted_entries"] = ("encrypted parts", "salatut osat"),
    };

    public string Key => "document-privacy-summary";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "data-retention";

    public bool Recognises(SuppliedData data) => data.HasFormat(Key) || IsFullReport(data);

    /// <summary>The whole inspection report of the same tool. It has names and values, and an import would keep them as evidence.</summary>
    private static bool IsFullReport(SuppliedData data) =>
        data.Json.Has("schema_version", out _) && data.Json.Has("tool", out var tool)
        && tool.ValueKind == JsonValueKind.Object && tool.TextOrNull("name") is "document-privacy-studio" or "Document Privacy Studio";

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        if (!data.HasFormat(Key))
        {
            throw AppException.File("import_full_report", "This is the full inspection report of Document Privacy Studio, with names and values of the document. Export the privacy summary there and import it instead.");
        }
        var version = root.GetProperty("version").Raw();
        if (version != "1")
        {
            throw SuppliedData.Version(this, version);
        }
        var states = new Dictionary<string, string>();
        foreach (var check in root.List("checks"))
        {
            var status = check.Text("status");
            states[check.Text("check")] = status is "inspected" or "partial" or "not_inspected" ? status : throw new FormatException("status");
        }
        foreach (var check in Checks)
        {
            states.TryAdd(check, "not_inspected");
        }
        var findings = new List<ParsedFinding>();
        foreach (var group in root.List("findings").GroupBy(f => f.Text("check")))
        {
            var found = string.Join(", ", group.Select(f => $"{Rule(f.Text("rule"), data)} ({JsonReading.Number(f.Count("count"))})"));
            var detail = data.In($"Found: {found}.", $"Löytyi: {found}.");
            if (states.GetValueOrDefault(group.Key) != "inspected")
            {
                detail += data.In(" This check could not read everything, so there can be more.", " Tämä tarkistus ei voinut lukea kaikkea, joten löydettävää voi olla enemmän.");
            }
            findings.Add(new ParsedFinding(SeverityOf(group.Key), group.Key.ToUpperInvariant(), Title(group.Any(f => f.Text("rule") == EarlierVersions) ? EarlierVersions : group.Key, data), detail, CategoryKey));
        }
        var complete = root.Text("status") == "complete" && states.Values.All(s => s == "inspected");
        string In(string state) => string.Join(", ", states.Where(s => s.Value == state).Select(s => Name(s.Key, data))) is { Length: > 0 } names ? names : data.In("none", "ei mitään");
        var format = root.GetProperty("document").Text("format");
        return new ParsedReport(Key, "1", root.GetProperty("tool").TextOrNull("version"), $"{data.In("Hidden information of a document", "Asiakirjan piilotiedot")} ({format})",
            findings.Count > 0 || !complete ? "attention" : "pass",
            new Dictionary<string, string>
            {
                ["fileType"] = format,
                ["inspection"] = Status(root.Text("status"), data),
                ["inspected"] = In("inspected"),
                ["inspectedPartly"] = In("partial"),
                ["notInspected"] = In("not_inspected"),
                ["neverInspected"] = string.Join(", ", root.List("notInspected").Select(n => Never(n.GetString() ?? throw new FormatException("notInspected"), data))),
            }, findings);
    }

    /// <summary>What a reader can see in the file is medium, and what only tells about its making is low. An unknown check is medium.</summary>
    private static Severity SeverityOf(string check) => check is "people" or "properties" or "archive" ? Severity.Low : Severity.Medium;

    private static string Rule(string rule, SuppliedData data) => Rules.TryGetValue(rule, out var text) ? data.In(text.En, text.Fi) : SuppliedData.Short(rule);

    private static string Status(string status, SuppliedData data) => status switch
    {
        "complete" => data.In("complete", "täydellinen"),
        "partial" => data.In("partial", "osittainen"),
        "unsupported" => data.In("not made: the file type is not supported", "tekemättä: tiedostotyyppiä ei tueta"),
        "failed" => data.In("not made: the file could not be read", "tekemättä: tiedostoa ei voitu lukea"),
        _ => status,
    };

    private static string Name(string check, SuppliedData data) => check switch
    {
        "people" => data.In("people", "henkilöt"),
        "properties" => data.In("properties", "ominaisuudet"),
        "comments" => data.In("comments", "kommentit"),
        "tracked_changes" => data.In("tracked changes", "jäljitetyt muutokset"),
        "external_references" => data.In("external references", "ulkoiset viittaukset"),
        "embedded_objects" => data.In("embedded objects", "upotetut objektit"),
        "macros" => data.In("macros", "makrot"),
        "hidden_content" => data.In("hidden content", "piilotettu sisältö"),
        "archive" => data.In("file structure", "tiedoston rakenne"),
        _ => check,
    };

    private static string Title(string check, SuppliedData data) => check switch
    {
        "people" => data.In("The document has names of people or organisations in its metadata", "Asiakirjan taustatiedoissa on henkilöiden tai organisaatioiden nimiä"),
        "properties" => data.In("The document has metadata of its making", "Asiakirjassa on taustatietoja sen tekemisestä"),
        "comments" => data.In("The document has comments", "Asiakirjassa on kommentteja"),
        "tracked_changes" => data.In("The document has tracked changes or records them", "Asiakirjassa on jäljitettyjä muutoksia tai niiden jäljitys on päällä"),
        EarlierVersions => data.In("The file can still have earlier versions of the document", "Tiedostossa voi olla yhä asiakirjan aiempia versioita"),
        "external_references" => data.In("The document refers to places outside it", "Asiakirja viittaa itsensä ulkopuolelle"),
        "embedded_objects" => data.In("The document has embedded files", "Asiakirjassa on upotettuja tiedostoja"),
        "macros" => data.In("The document has macros or scripts", "Asiakirjassa on makroja tai komentosarjoja"),
        "hidden_content" => data.In("The document has hidden content", "Asiakirjassa on piilotettua sisältöä"),
        "archive" => data.In("The structure of the file is unusual", "Tiedoston rakenne on poikkeava"),
        _ => data.In($"The check found something: {check}", $"Tarkistus löysi huomautettavaa: {check}"),
    };

    /// <summary>What the tool never looks at, whatever the document has.</summary>
    private static string Never(string what, SuppliedData data) => what switch
    {
        "body_text" => data.In("visible text", "näkyvä teksti"),
        "image_metadata" => data.In("metadata of images", "kuvien taustatiedot"),
        "embedded_object_contents" => data.In("content of embedded files", "upotettujen tiedostojen sisältö"),
        "macro_code" => data.In("code of macros", "makrojen koodi"),
        "binary_parts" => data.In("binary parts", "binääriosat"),
        "encrypted_documents" => data.In("documents with a password", "salasanalla suojatut asiakirjat"),
        "cached_values" => data.In("stored values of other files", "muista tiedostoista tallentuneet arvot"),
        "pdf_pictures" => data.In("text in the pictures of a PDF, such as scanned papers", "teksti PDF:n kuvissa, esimerkiksi skannatuissa papereissa"),
        "pdf_covered_text" => data.In("covered text in a PDF", "peitetty teksti PDF:ssä"),
        "pdf_other_contents" => data.In("content of the earlier versions, layers and forms of a PDF", "PDF:n aiempien versioiden, tasojen ja lomakkeiden sisältö"),
        _ => SuppliedData.Short(what),
    };
}

/// <summary>
/// The redaction summary of Local Redact Studio, version 1: how many things a person hid in a text or a picture. It is
/// supporting evidence of a way of working, and no proof that everything sensitive was found or removed.
/// </summary>
public sealed class RedactionAdapter : IImportAdapter
{
    public string Key => "redaction-summary";
    public IReadOnlyList<string> Versions => ["1"];
    public string CategoryKey => "data-retention";

    public bool Recognises(SuppliedData data) => data.HasFormat(Key);

    public ParsedReport Parse(SuppliedData data, DateOnly today)
    {
        var root = data.Json!.Value;
        var version = root.GetProperty("version").Raw();
        if (version != "1")
        {
            throw SuppliedData.Version(this, version);
        }
        var type = root.GetProperty("file").Text("type");
        var redactions = root.GetProperty("redactions");
        var output = root.GetProperty("output");
        var confirmed = root.GetProperty("review").GetProperty("confirmed").GetBoolean();
        var verified = output.GetProperty("verified").GetBoolean();
        var metadataRemoved = output.TryGetProperty("metadataRemoved", out var removed) ? removed.GetBoolean() : (bool?)null;
        var remaining = output.TryGetProperty("remainingValues", out _) ? output.Count("remainingValues") : (int?)null;
        var timedOut = output.TryGetProperty("timedOutSearches", out _) ? output.Count("timedOutSearches") : (int?)null;

        var findings = new List<ParsedFinding>();
        void Add(Severity severity, string code, string title, string detail) => findings.Add(new ParsedFinding(severity, code, title, detail, CategoryKey));
        if (!confirmed)
        {
            Add(Severity.Medium, "NOT_CONFIRMED", data.In("Nobody confirmed the redactions", "Kukaan ei vahvistanut peittämisiä"),
                data.In("The program proposes what to hide, and a person has to look through the whole file.", "Ohjelma ehdottaa peitettävää, ja ihmisen pitää käydä koko tiedosto läpi."));
        }
        if (!verified)
        {
            Add(Severity.Medium, "NOT_VERIFIED", data.In("The redacted copy was not verified", "Peitettyä kopiota ei tarkistettu"),
                data.In("The check of the saved copy was not made or did not pass.", "Tallennetun kopion tarkistusta ei tehty tai se ei mennyt läpi."));
        }
        if (remaining > 0)
        {
            Add(Severity.Medium, "VALUES_REMAIN", data.In($"Hidden values are still in the copy: {remaining}", $"Peitettyjä arvoja on yhä kopiossa: {remaining}"),
                data.In("The same value was found elsewhere in the redacted copy. Look at the copy before it is shared.", "Sama arvo löytyi peitetystä kopiosta muualta. Tarkista kopio ennen kuin se jaetaan."));
        }
        if (timedOut > 0)
        {
            Add(Severity.Low, "SEARCH_TIMED_OUT", data.In($"Searches that did not finish: {timedOut}", $"Kesken jääneitä hakuja: {timedOut}"),
                data.In("A search ran out of time, so it may have missed something. Look through the file by hand.", "Haun aika loppui, joten siltä on voinut jäädä jotain löytymättä. Käy tiedosto läpi käsin."));
        }
        // A text file has no metadata of its own to remove.
        if (metadataRemoved == false && type != "text")
        {
            Add(Severity.Low, "METADATA_KEPT", data.In("The metadata of the file was not removed", "Tiedoston taustatietoja ei poistettu"),
                data.In("A picture can tell the place, the time and the device.", "Kuva voi kertoa paikan, ajan ja laitteen."));
        }
        var rules = redactions.List("byRule").Select(r => (Name: Rule(r.Text("rule"), data), Accepted: r.Count("accepted"), Rejected: r.Count("rejected"))).ToList();
        string Rules(Func<(string Name, int Accepted, int Rejected), int> count) =>
            string.Join(", ", rules.Where(r => count(r) > 0).Select(r => $"{r.Name} ({JsonReading.Number(count(r))})")) is { Length: > 0 } list ? list : data.In("none", "ei mitään");
        string Flag(bool value) => value ? data.In("yes", "kyllä") : data.In("no", "ei");
        string Maybe(int? count) => count is { } n ? JsonReading.Number(n) : data.In("not told", "ei kerrottu");
        return new ParsedReport(Key, "1", root.GetProperty("tool").TextOrNull("version"), $"{data.In("Redaction of a file", "Tiedoston peittäminen")} ({type})", findings.Count > 0 ? "attention" : "pass",
            new Dictionary<string, string>
            {
                ["fileType"] = type,
                ["confirmed"] = Flag(confirmed),
                ["redactions"] = JsonReading.Number(redactions.Count("total")),
                ["redactedManually"] = JsonReading.Number(redactions.Count("manual")),
                ["redactedCustom"] = JsonReading.Number(redactions.Count("custom")),
                ["redactedByRule"] = Rules(r => r.Accepted),
                ["proposalsRejected"] = Rules(r => r.Rejected),
                ["copyVerified"] = Flag(verified),
                ["metadataRemoved"] = metadataRemoved is { } yes ? Flag(yes) : data.In("not told", "ei kerrottu"),
                ["remainingValues"] = Maybe(remaining),
                ["timedOutSearches"] = Maybe(timedOut),
            }, findings)
        {
            DataFrom = DateOnly.ParseExact(root.Text("processedOn"), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        };
    }

    /// <summary>The rules that the tool documents. Another one is shown as the file has it.</summary>
    private static string Rule(string rule, SuppliedData data) => rule switch
    {
        "private-key" => data.In("private keys", "yksityiset avaimet"),
        "known-token" => data.In("access tokens", "käyttötunnisteet"),
        "jwt" => "JSON Web Token",
        "http-auth" => data.In("HTTP credentials", "HTTP-tunnukset"),
        "url-credentials" => data.In("credentials in addresses", "osoitteissa olevat tunnukset"),
        "named-secret" => data.In("named secrets", "nimetyt salaisuudet"),
        "personal-identity-code" => data.In("Finnish personal identity codes", "henkilötunnukset"),
        "phone" => data.In("telephone numbers", "puhelinnumerot"),
        "email" => data.In("email addresses", "sähköpostiosoitteet"),
        "ipv4" => data.In("IPv4 addresses", "IPv4-osoitteet"),
        "ipv6" => data.In("IPv6 addresses", "IPv6-osoitteet"),
        _ => SuppliedData.Short(rule),
    };
}
