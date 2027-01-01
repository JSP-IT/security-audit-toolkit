using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Imports;

namespace SecurityAudit.Tests;

/// <summary>The files in examples/imports come from the tools' own repositories (except the two formats of this application).</summary>
public sealed class ImportTests
{
    private static readonly DateOnly Today = new(2026, 12, 1);
    private static readonly ImportReader Reader = new([new ConfigurationBaselineAdapter(), new DataRetentionAdapter(), new RestoreEvidenceAdapter(), new SbomReleaseDiffAdapter(), new DocumentPrivacyAdapter(), new RedactionAdapter(), new AssetInventoryAdapter(), new FindingsAdapter()]);

    private static ParsedReport Read(byte[] content, string? adapter = null, string language = "en") => Reader.Read(content, adapter, Today, language);
    private static ParsedReport Read(string text, string? adapter = null, string language = "en") => Read(Encoding.UTF8.GetBytes(text), adapter, language);
    private static string Refused(string text, string? adapter = null) => Assert.Throws<AppException>(() => Read(text, adapter)).Code;

    private static string Changed(string file, Action<JsonNode> change)
    {
        var json = JsonNode.Parse(Samples.Import(file))!;
        change(json);
        return json.ToJsonString();
    }

    [Theory]
    [InlineData("configuration-baseline.json", "configuration-baseline", "unversioned", "fail", 3)]
    [InlineData("restore-evidence.json", "restore-evidence", "1", "fail", 9)]
    [InlineData("data-retention-auditor.json", "data-retention-auditor", "1.0", "fail", 9)]
    [InlineData("sbom-release-diff.json", "sbom-release-diff", "1", "attention", 10)]
    [InlineData("document-privacy-summary.json", "document-privacy-summary", "1", "attention", 5)]
    [InlineData("redaction-summary.json", "redaction-summary", "1", "pass", 0)]
    [InlineData("asset-inventory.csv", "asset-inventory-csv", "1", "fail", 9)]
    [InlineData("findings.json", "findings-json", "1", "fail", 2)]
    public void Every_example_is_recognised_and_read(string file, string adapter, string version, string outcome, int findings)
    {
        var report = Read(Samples.Import(file));
        Assert.Equal((adapter, version, outcome, findings), (report.Adapter, report.FormatVersion, report.Outcome, report.Findings.Count));
        Assert.Equal(findings, Read(Samples.Import(file), adapter).Findings.Count);
        Assert.All(report.Findings, f => Assert.False(string.IsNullOrWhiteSpace(f.Title)));
    }

    [Fact]
    public void Finnish_organisations_get_finnish_findings()
    {
        Assert.Contains(Read(Samples.Import("asset-inventory.csv"), language: "fi").Findings, f => f.Title == "Tallennustilaa ei ole salattu: LAPTOP-02");
        Assert.Contains(Read(Samples.Import("configuration-baseline.json"), language: "fi").Findings, f => f.Title == "Asetus poikkeaa perustasosta: /service/port");
    }

    [Theory]
    [InlineData("restore-evidence.json", "report_schema_version", "2")]
    [InlineData("data-retention-auditor.json", "reportVersion", "\"2.0\"")]
    [InlineData("sbom-release-diff.json", "report_version", "2")]
    [InlineData("document-privacy-summary.json", "version", "2")]
    [InlineData("redaction-summary.json", "version", "\"1.1\"")]
    [InlineData("findings.json", "version", "7")]
    public void Unknown_versions_are_named_in_the_refusal(string file, string field, string value)
    {
        var error = Assert.Throws<AppException>(() => Read(Changed(file, j => j[field] = JsonNode.Parse(value))));
        Assert.Equal("import_version", error.Code);
        Assert.Contains(value.Trim('"'), error.Message, StringComparison.Ordinal);
        Assert.Contains("Supported:", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void New_fields_and_kinds_of_the_same_version_are_accepted()
    {
        // restore-evidence promises only additions within version 1, and asks readers to accept them.
        var report = Read(Changed("restore-evidence.json", j =>
        {
            j["something_new"] = 1;
            j["checks"]![0]!["kind"] = "owner";
        }));
        Assert.Contains(report.Findings, f => f.Title.Contains("owner", StringComparison.Ordinal));
    }

    [Fact]
    public void Broken_reports_are_refused()
    {
        Assert.Equal("import_not_json", Refused("{\"a\":"));
        Assert.Equal("import_not_json", Refused("{\"format\":\"x\",\"format\":\"security-audit-findings\"}"));
        Assert.Equal("import_not_json", Refused(string.Concat(Enumerable.Repeat("[", 100))));
        Assert.Equal("import_unknown", Refused("{}"));
        Assert.Equal("import_unknown", Refused("hello"));
        Assert.Equal("import_mismatch", Refused(Encoding.UTF8.GetString(Samples.Import("findings.json")), "restore-evidence"));
        Assert.Equal("invalid", Refused("{}", "nonsense"));
        Assert.Equal("import_fields", Refused(Changed("restore-evidence.json", j => j.AsObject().Remove("checks"))));
        Assert.Equal("import_fields", Refused(Changed("restore-evidence.json", j => j["checks"]![0]!["status"] = "perhaps")));
        Assert.Equal("import_fields", Refused(Changed("data-retention-auditor.json", j => j["summary"]!["overdue"] = "five")));
        Assert.Equal("import_summary", Refused(Changed("configuration-baseline.json", j => j["summary"]!["total"] = 9)));
        Assert.Equal("import_fields", Refused(Changed("sbom-release-diff.json", j => j["policy"] = null)));
        Assert.Equal("import_fields", Refused(Changed("findings.json", j => j["findings"]![0]!["severity"] = "awful")));
        Assert.Equal("import_fields", Refused(Changed("document-privacy-summary.json", j => j["checks"]![0]!["status"] = "perhaps")));
        Assert.Equal("import_fields", Refused(Changed("document-privacy-summary.json", j => j["findings"]![0]!["count"] = "many")));
        Assert.Equal("import_fields", Refused(Changed("redaction-summary.json", j => j["output"]!["verified"] = "yes")));
        Assert.Equal("import_fields", Refused(Changed("redaction-summary.json", j => j["processedOn"] = "yesterday")));
        Assert.Equal("import_not_text", Assert.Throws<AppException>(() => Read([0x7B, 0xFF, 0xFE])).Code);
        Assert.Equal("import_too_large", Assert.Throws<AppException>(() => Read(new byte[SuppliedData.MaxBytes + 1])).Code);
        Assert.Equal("import_too_many", Refused("{\"format\":\"security-audit-findings\",\"version\":1,\"title\":\"t\",\"findings\":[" + string.Join(',', Enumerable.Repeat("{\"severity\":\"low\",\"title\":\"x\"}", ImportReader.MaxFindings + 1)) + "]}"));
    }

    [Fact]
    public void A_privacy_summary_gives_one_finding_for_each_check()
    {
        var report = Read(Samples.Import("document-privacy-summary.json"));
        Assert.Equal("PEOPLE Low, PROPERTIES Low, COMMENTS Medium, TRACKED_CHANGES Medium, EXTERNAL_REFERENCES Medium", string.Join(", ", report.Findings.Select(f => $"{f.Code} {f.Severity}")));
        Assert.Equal("Found: tracked changes (12), change tracking is on (1).", report.Findings[3].Detail);
        Assert.EndsWith("there can be more.", report.Findings[4].Detail, StringComparison.Ordinal);
        Assert.Equal("Löytyi: tekijä (1), viimeksi muokannut (1).", Read(Samples.Import("document-privacy-summary.json"), language: "fi").Findings[0].Detail);
    }

    [Theory]
    [InlineData("people", Severity.Low)]
    [InlineData("properties", Severity.Low)]
    [InlineData("archive", Severity.Low)]
    [InlineData("comments", Severity.Medium)]
    [InlineData("tracked_changes", Severity.Medium)]
    [InlineData("external_references", Severity.Medium)]
    [InlineData("embedded_objects", Severity.Medium)]
    [InlineData("macros", Severity.Medium)]
    [InlineData("hidden_content", Severity.Medium)]
    [InlineData("something_new", Severity.Medium)]
    public void The_severity_of_a_privacy_finding_comes_from_its_check(string check, Severity severity)
    {
        var finding = Assert.Single(Read(Changed("document-privacy-summary.json", j => j["findings"] = new JsonArray(new JsonObject { ["rule"] = "a.new.rule", ["check"] = check, ["count"] = 2 }))).Findings);
        Assert.Equal((severity, check.ToUpperInvariant()), (finding.Severity, finding.Code));
        Assert.Contains("a.new.rule (2)", finding.Detail, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("en", "The file can still have earlier versions of the document", "Found: earlier versions in the file (2).", "covered text in a PDF")]
    [InlineData("fi", "Tiedostossa voi olla yhä asiakirjan aiempia versioita", "Löytyi: aiemmat versiot tiedostossa (2).", "peitetty teksti PDF:ssä")]
    public void The_summary_of_a_pdf_has_its_own_words(string language, string title, string detail, string never)
    {
        var report = Read(Changed("document-privacy-summary.json", j =>
        {
            j["document"]!["format"] = "pdf";
            j["findings"] = new JsonArray(new JsonObject { ["rule"] = "pdf.earlier_versions", ["check"] = "tracked_changes", ["count"] = 2 });
            j["notInspected"] = new JsonArray("pdf_pictures", "pdf_covered_text");
        }), language: language);
        var finding = Assert.Single(report.Findings);
        Assert.Equal((title, detail, Severity.Medium), (finding.Title, finding.Detail, finding.Severity));
        Assert.Equal("pdf", report.Facts["fileType"]);
        Assert.Contains(never, report.Facts["neverInspected"], StringComparison.Ordinal);
    }

    [Fact]
    public void A_check_that_was_not_made_does_not_look_clean()
    {
        static void Empty(JsonNode j) => j["findings"] = new JsonArray();
        var partial = Read(Changed("document-privacy-summary.json", Empty));
        Assert.Equal(("attention", "external references", "macros"), (partial.Outcome, partial.Facts["inspectedPartly"], partial.Facts["notInspected"]));
        Assert.Contains("visible text", partial.Facts["neverInspected"], StringComparison.Ordinal);

        // A check that the file leaves out was not made either.
        var silent = Read(Changed("document-privacy-summary.json", j =>
        {
            Empty(j);
            j["status"] = "complete";
            j["checks"] = new JsonArray(new JsonObject { ["check"] = "people", ["status"] = "inspected" });
        }));
        Assert.Equal(("attention", "people"), (silent.Outcome, silent.Facts["inspected"]));
        Assert.Contains("hidden content", silent.Facts["notInspected"], StringComparison.Ordinal);

        var clean = Read(Changed("document-privacy-summary.json", j =>
        {
            Empty(j);
            j["status"] = "complete";
            foreach (var check in j["checks"]!.AsArray())
            {
                check!["status"] = "inspected";
            }
        }));
        Assert.Equal(("pass", "none"), (clean.Outcome, clean.Facts["notInspected"]));
    }

    [Fact]
    public async Task The_full_inspection_report_is_refused_and_not_kept()
    {
        const string Full = """{"schema_version":"1.0","tool":{"name":"document-privacy-studio","version":"0.3.0"},"document":{"file_name":"offer.docx"},"status":"complete","checks":[],"findings":[{"id":"ooxml.core.creator","value":"Example Person"}],"not_inspected":[]}""";
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        foreach (var path in new[] { "~/imports/preview", "~/imports" })
        {
            await team.Contributor.FailsAsync(422, "import_full_report", HttpMethod.Post, path, Browser.File("report.json", Full));
        }
        Assert.Empty((await team.Contributor.GetAsync<Paged<EvidenceEndpoints.EvidenceRow>>("~/evidence")).Items);
    }

    [Theory]
    [InlineData("output", "remainingValues", "2", "VALUES_REMAIN", Severity.Medium)]
    [InlineData("output", "timedOutSearches", "1", "SEARCH_TIMED_OUT", Severity.Low)]
    [InlineData("output", "verified", "false", "NOT_VERIFIED", Severity.Medium)]
    [InlineData("review", "confirmed", "false", "NOT_CONFIRMED", Severity.Medium)]
    public void A_redaction_that_did_not_go_well_gives_a_finding(string part, string field, string value, string code, Severity severity)
    {
        var report = Read(Changed("redaction-summary.json", j => j[part]![field] = JsonNode.Parse(value)));
        var finding = Assert.Single(report.Findings);
        Assert.Equal(("attention", code, severity), (report.Outcome, finding.Code, finding.Severity));
    }

    [Fact]
    public void A_redaction_summary_can_leave_out_what_was_not_looked_for()
    {
        var report = Read(Changed("redaction-summary.json", j =>
        {
            var output = j["output"]!.AsObject();
            output.Remove("metadataRemoved");
            output.Remove("remainingValues");
            output.Remove("timedOutSearches");
        }));
        Assert.Equal(("pass", "not told", "not told"), (report.Outcome, report.Facts["remainingValues"], report.Facts["metadataRemoved"]));
        Assert.Equal(("email addresses (4)", "email addresses (1), IPv4 addresses (2)"), (report.Facts["redactedByRule"], report.Facts["proposalsRejected"]));
        Assert.Equal(new DateOnly(2026, 11, 28), report.DataFrom);

        // A text has no metadata to remove, and a picture has.
        Assert.Empty(Read(Changed("redaction-summary.json", j => j["output"]!["metadataRemoved"] = false)).Findings);
        Assert.Equal("METADATA_KEPT", Assert.Single(Read(Changed("redaction-summary.json", j => (j["output"]!["metadataRemoved"], j["file"]!["type"]) = (false, "jpeg"))).Findings).Code);
    }

    [Theory]
    [InlineData("asset_v2,type\nA,x\n", "import_version", "adapter=asset-inventory-csv version=2 supported=1")]
    [InlineData("asset_v1,colour\nA,x\n", "import_column_unknown", "column=colour known=asset_v1, type, owner, system, supported_until, last_updated, encrypted, backup, mfa, admin_users")]
    [InlineData("asset_v1,type,type\nA,x,y\n", "import_column_twice", "column=type")]
    [InlineData("asset_v1,type\nA\n", "import_row_fields", "row=2 fields=1 header=2")]
    [InlineData("asset_v1,type\n,laptop\n", "import_row_name", "row=2")]
    [InlineData("asset_v1,supported_until\nA,31.12.2026\n", "import_row_date", "row=2 column=supported_until")]
    [InlineData("asset_v1,encrypted\nA,yes\nB,maybe\n", "import_row_flag", "row=3 column=encrypted")]
    [InlineData("asset_v1,admin_users\nA,many\n", "import_row_number", "row=2 column=admin_users")]
    [InlineData("asset_v1,type\n", "import_no_assets", "")]
    [InlineData("asset_v1,type\nA,\"open\n", "import_quote", "")]
    public void Broken_inventories_are_refused(string csv, string code, string values)
    {
        var error = Assert.Throws<AppException>(() => Read(csv));
        Assert.Equal((422, code), (error.Status, error.Code));
        Assert.Equal(values, string.Join(' ', error.Values!.Select(v => $"{v.Key}={v.Value}")));
    }

    [Fact]
    public async Task A_refusal_carries_its_code_and_values_for_the_reader_s_own_language()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var answer = await team.Contributor.SendAsync(HttpMethod.Post, "~/imports/preview", Browser.File("devices.csv", "asset_v1,encrypted\nA,maybe\n"));
        Assert.Equal(422, (int)answer.StatusCode);
        var problem = await answer.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("import_row_flag", problem.GetProperty("code").GetString());
        Assert.Equal("""{"row":"2","column":"encrypted"}""", problem.GetProperty("values").GetRawText());
    }

    [Fact]
    public void Findings_of_a_finnish_organisation_have_no_english_of_the_adapters()
    {
        Assert.Contains(Read(Samples.Import("restore-evidence.json"), language: "fi").Findings, f => f.Title == "Palautustarkistus epäonnistui – tiedosto on olemassa: db/invoices.csv");
        Assert.Contains(Read(Samples.Import("sbom-release-diff.json"), language: "fi").Findings, f => f.Detail.StartsWith("Syy: vertailtavat luettelot", StringComparison.Ordinal));
        var secret = Read(Changed("findings.json", j => j["findings"]![0]!["title"] = "password=hunter22"), language: "fi");
        Assert.Equal("password=[peitetty]", secret.Findings[0].Title);
    }

    [Fact]
    public void Finnish_spreadsheets_and_empty_fields_work()
    {
        var report = Read("\uFEFFasset_v1;encrypted;backup;supported_until\r\nKone;ei;;2027-01-15\r\n");
        Assert.Equal(["SUPPORT_ENDING", "NOT_ENCRYPTED"], report.Findings.Select(f => f.Code));
    }

    [Fact]
    public void Text_of_a_report_is_cleaned()
    {
        var finding = Read(Changed("findings.json", j =>
        {
            j["findings"]![0]!["title"] = "Line\u0007 with password=hunter22";
            j["findings"]![0]!["detail"] = new string('x', 5000);
        })).Findings[0];
        Assert.Equal("Line  with password=[redacted]", finding.Title);
        Assert.Equal(2000, finding.Detail.Length);
    }

    [Fact]
    public async Task Preview_saves_nothing_and_import_keeps_the_original_as_evidence()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var file = Samples.Import("restore-evidence.json");
        var assessment = await team.Auditor.AssessmentAsync();
        var control = assessment.Items.Single(i => i.Code == "BAC-1").Id;

        var preview = await team.Contributor.PostAsync<ImportEndpoints.Preview>("~/imports/preview", Browser.File("r.json", file));
        Assert.Equal(("restore-evidence", 9, null), (preview.Adapter, preview.Findings.Count, preview.ImportedBefore));
        Assert.Empty((await team.Contributor.GetAsync<Paged<ImportEndpoints.ImportRow>>("~/imports")).Items);

        var id = (await team.Contributor.PostAsync<Created>("~/imports", Browser.File("r.json", file, ("itemIds", control.ToString()), ("expiresOn", "2027-11-20")))).Id;
        var view = await team.Viewer.GetAsync<ImportEndpoints.ImportView>($"~/imports/{id}");
        var evidence = await team.Viewer.GetAsync<EvidenceEndpoints.EvidenceView>($"~/evidence/{view.EvidenceId}");
        Assert.Equal(new DateOnly(2026, 11, 20), evidence.CollectedOn);
        Assert.Equal("BAC-1", Assert.Single(evidence.Controls).Code);
        var download = await team.Viewer.SendAsync(HttpMethod.Get, $"~/evidence/{evidence.Id}/versions/{evidence.Versions[0].Id}/file");
        Assert.Equal(file, await download.Content.ReadAsByteArrayAsync());

        await team.Contributor.FailsAsync(409, "imported_before", HttpMethod.Post, "~/imports", Browser.File("r.json", file));
        Assert.NotNull((await team.Contributor.PostAsync<ImportEndpoints.Preview>("~/imports/preview", Browser.File("r.json", file))).ImportedBefore);
        await team.Contributor.PostAsync<Created>("~/imports", Browser.File("r.json", file, ("again", "true")));
    }

    [Fact]
    public async Task A_finding_becomes_a_risk_once_or_is_dismissed()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var id = (await team.Contributor.PostAsync<Created>("~/imports", Browser.File("a.csv", Samples.Import("asset-inventory.csv")))).Id;
        var findings = (await team.Contributor.GetAsync<ImportEndpoints.ImportView>($"~/imports/{id}")).Findings;
        var body = new { title = "No backup of the old NAS", likelihood = 4, impact = 5 };

        var risk = (await team.Contributor.PostAsync<Created>($"~/imports/{id}/findings/{findings.Single(f => f.Code == "NO_BACKUP").Id}/risk", body)).Id;
        var view = await team.Contributor.GetAsync<RiskEndpoints.RiskView>($"~/risks/{risk}");
        Assert.Equal((Severity.Critical, "Backup and recovery", 1), (view.Severity, view.Category, view.Attachments.Count));
        await team.Contributor.FailsAsync(409, "status", HttpMethod.Post, $"~/imports/{id}/findings/{findings.Single(f => f.Code == "NO_BACKUP").Id}/risk", body);

        await team.Contributor.PutAsync($"~/imports/{id}/findings/{findings[0].Id}", new { status = "dismissed" });
        Assert.Equal(FindingStatus.Dismissed, (await team.Contributor.GetAsync<ImportEndpoints.ImportView>($"~/imports/{id}")).Findings[0].Status);
    }

    [Fact]
    public async Task An_import_token_sends_reports_to_its_organisation_and_opens_nothing_else()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var token = await team.Admin.PostAsync<OrgEndpoints.NewToken>("~/import-tokens", new { name = "Nightly job", days = 30 });
        async Task<HttpResponseMessage> SendAsync(string path, string? bearer)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = Browser.File("f.json", Samples.Import("findings.json")) };
            request.Headers.Authorization = bearer is null ? null : new AuthenticationHeaderValue("Bearer", bearer);
            request.Headers.Add("X-Requested-With", "security-audit-toolkit");
            return await app.Anonymous().Client.SendAsync(request);
        }

        Assert.Equal(401, (int)SendAsync("/api/v1/ingest", null).Status());
        Assert.Equal(401, (int)SendAsync("/api/v1/ingest", "sati_wrong").Status());
        Assert.Equal(401, (int)SendAsync($"/api/v1/organizations/{team.Organization}/imports", token.Token).Status());
        Assert.Equal(200, (int)SendAsync("/api/v1/ingest", token.Token).Status());
        Assert.Equal("Nightly job", Assert.Single((await team.Viewer.GetAsync<Paged<ImportEndpoints.ImportRow>>("~/imports")).Items).ImportedBy);

        app.Time.Now = app.Time.Now.AddDays(31);
        Assert.Equal(401, (int)SendAsync("/api/v1/ingest", token.Token).Status());
        app.Time.Now = app.Time.Now.AddDays(-31);
        await team.Admin.DeleteAsync($"~/import-tokens/{token.Id}");
        Assert.Equal(401, (int)SendAsync("/api/v1/ingest", token.Token).Status());
    }
}
