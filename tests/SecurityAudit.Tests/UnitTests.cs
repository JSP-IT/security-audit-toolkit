using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;
using SecurityAudit.Files;
using SecurityAudit.Imports;
using SecurityAudit.Reports;

namespace SecurityAudit.Tests;

public sealed class UnitTests
{
    [Fact]
    public void Score_weighs_controls_and_leaves_out_the_ones_without_an_answer()
    {
        Assert.Equal(62.5m, Scoring.Score([(ControlResult.Met, 2), (ControlResult.Partial, 1), (ControlResult.NotMet, 1), (ControlResult.NotApplicable, 5), (ControlResult.NotAssessed, 5)]));
        Assert.Null(Scoring.Score([(ControlResult.NotApplicable, 3)]));
        Assert.Null(Scoring.Score([]));
    }

    [Theory]
    [InlineData(4, Severity.Low)]
    [InlineData(5, Severity.Medium)]
    [InlineData(10, Severity.High)]
    [InlineData(16, Severity.High)]
    [InlineData(20, Severity.Critical)]
    public void Default_classification(int score, Severity expected) => Assert.Equal(expected, new OrgSettings().Classify(score));

    // RFC 6238, appendix B (the last six digits of the SHA-1 values).
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void One_time_codes_follow_the_standard(long seconds, string code) =>
        Assert.Equal(code, Secrets.TotpCode("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", seconds / 30));

    [Fact]
    public void A_one_time_code_works_once_and_only_near_its_time()
    {
        var secret = Secrets.NewTotpSecret();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var step = now.ToUnixTimeSeconds() / 30;
        Assert.Equal(32, secret.Length);
        Assert.Equal(step, Secrets.FindTotpStep(secret, Secrets.TotpCode(secret, step), now, 0));
        Assert.Equal(step - 1, Secrets.FindTotpStep(secret, Secrets.TotpCode(secret, step - 1), now, 0));
        Assert.Null(Secrets.FindTotpStep(secret, Secrets.TotpCode(secret, step), now, step));
        Assert.Null(Secrets.FindTotpStep(secret, Secrets.TotpCode(secret, step - 5), now, 0));
    }

    [Theory]
    [InlineData("password=hunter22 rest", "password=[redacted] rest")]
    [InlineData("{\"api_key\": \"abc123\", \"port\": 1}", "{\"api_key\": [redacted], \"port\": 1}")]
    [InlineData("Authorization: Bearer abcdefgh12345", "Authorization: Bearer [redacted]")]
    [InlineData("Authorization: Basic YWxleDpodW50ZXI=", "Authorization: Basic [redacted]")]
    [InlineData("The basic protection and bearer certificates are in order.", "The basic protection and bearer certificates are in order.")]
    [InlineData("postgres://app:s3cret@db/x", "postgres://app:[redacted]@db/x")]
    [InlineData("salasana: kissa123", "salasana: [redacted]")]
    [InlineData("nothing to hide here", "nothing to hide here")]
    public void Credentials_are_always_removed(string text, string expected) => Assert.Equal(expected, Redactor.Secrets(text, "en"));

    [Fact]
    public void Full_redaction_removes_people_addresses_and_own_words()
    {
        var text = Redactor.All("aino@example.com 131052-308T FI21 1234 5600 0007 85 from 10.0.0.12, fe80::1 and 00:1a:2b:3c:4d:5e about project KETTU (v1.2.3)", ["kettu"], "en");
        Assert.Equal("[redacted email] [redacted identity code] [redacted account] from [redacted address], [redacted address] and [redacted address] about project [redacted] (v1.2.3)", text);
        // What was marked in the other language, or is marked twice, reads right in the language of the report.
        Assert.Equal("[peitetty sähköposti], salasana=[peitetty], token=[peitetty]", Redactor.All("[redacted email], salasana=kissa123, token=[redacted key]", [], "fi"));
        Assert.Equal("Bearer {redacted.value}", Redactor.Secrets("Bearer abcdefgh12345", ""));
    }

    [Fact]
    public void Redaction_is_fast_for_hostile_text()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Redactor.All(string.Concat(Enumerable.Repeat("a.a-", 50_000)) + "@", [], "en");
        Redactor.All(new string('1', 200_000) + new string(':', 1000), [], "en");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"{watch.Elapsed}");
    }

    [Theory]
    [InlineData("../../etc/passwd.txt", "passwd.txt")]
    [InlineData("C:\\temp\\report.pdf", "report.pdf")]
    [InlineData("a\u202Efdp.txt", "afdp.txt")]
    [InlineData("  ..  ", "file")]
    public void File_names_lose_folders_and_tricks(string name, string expected) => Assert.Equal(expected, FileStore.CleanName(name));

    [Fact]
    public void Formulas_do_not_run_in_a_spreadsheet()
    {
        Assert.Equal("'=1+1", Csv.Field("=1+1", ','));
        Assert.Equal("'@x", Csv.Field("@x", ';'));
        Assert.Equal("\"a,\"\"b\"\"\"", Csv.Field("a,\"b\"", ','));
        Assert.Equal([["a", "b;c"], ["1\n2", ""]], Csv.Read("a,b;c\r\n\"1\n2\",\n"));
    }

    [Fact]
    public async Task Stored_files_are_encrypted_bound_to_their_place_and_checked()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"sat-{Guid.NewGuid():N}");
        try
        {
            FileStore Store(string? key) => new(AppSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DATA_PATH"] = folder, ["FILE_ENCRYPTION_KEY"] = key }).Build()), NullLogger<FileStore>.Instance);
            var store = Store(Convert.ToBase64String(new byte[32]));
            var (org, version, other) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var content = Encoding.UTF8.GetBytes("a secret plan");
            var saved = await store.SaveAsync(org, version, "plan.txt", content, default);
            var path = Path.Combine(folder, "files", org.ToString("N"), version.ToString("N"));

            Assert.True(saved.Encrypted);
            Assert.DoesNotContain("secret", Encoding.Latin1.GetString(await File.ReadAllBytesAsync(path)), StringComparison.Ordinal);
            Assert.Equal(content, await store.ReadAsync(org, version, saved.Sha256, true, default));
            File.Copy(path, Path.Combine(folder, "files", org.ToString("N"), other.ToString("N")));
            Assert.Equal("file_changed", (await Assert.ThrowsAsync<AppException>(() => store.ReadAsync(org, other, saved.Sha256, true, default))).Code);
            Assert.Equal("file_key", (await Assert.ThrowsAsync<AppException>(() => Store(null).ReadAsync(org, version, saved.Sha256, true, default))).Code);

            var plain = await Store(null).SaveAsync(org, Guid.Empty, "plan.txt", content, default);
            await File.WriteAllTextAsync(Path.Combine(folder, "files", org.ToString("N"), Guid.Empty.ToString("N")), "another plan!");
            Assert.Equal("file_changed", (await Assert.ThrowsAsync<AppException>(() => Store(null).ReadAsync(org, Guid.Empty, plain.Sha256, false, default))).Code);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData("run.exe", "MZ", "file_type")]
    [InlineData("page.svg", "<svg/>", "file_type")]
    [InlineData("fake.pdf", "not a pdf", "file_content")]
    [InlineData("binary.txt", "a\0b", "file_content")]
    public async Task Unsuitable_files_are_refused(string name, string content, string code)
    {
        var store = new FileStore(AppSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DATA_PATH"] = Path.GetTempPath() }).Build()), NullLogger<FileStore>.Instance);
        Assert.Equal(code, (await Assert.ThrowsAsync<AppException>(() => store.SaveAsync(Guid.NewGuid(), Guid.NewGuid(), name, Encoding.UTF8.GetBytes(content), default))).Code);
    }

    [Theory]
    [InlineData("FILE_ENCRYPTION_KEY", "short")]
    [InlineData("REQUIRE_HTTPS", "yes please")]
    [InlineData("DB_PORT", "0")]
    [InlineData("DB_SSL_MODE", "sometimes")]
    [InlineData("DEMO_DATA", "sv")]
    [InlineData("SUMMARY_ORIGIN", "*")]
    [InlineData("SUMMARY_ORIGIN", "null")]
    [InlineData("SUMMARY_ORIGIN", "workbench.example.com")]
    [InlineData("SUMMARY_ORIGIN", "https://*.example.com")]
    [InlineData("SUMMARY_ORIGIN", "https://workbench.example.com/")]
    [InlineData("SUMMARY_ORIGIN", "https://Workbench.example.com")]
    [InlineData("SUMMARY_ORIGIN", "https://workbench.example.com:443")]
    [InlineData("SUMMARY_ORIGIN", "https://a.example.com https://b.example.com")]
    [InlineData("SUMMARY_ORIGIN", "https://me@workbench.example.com")]
    [InlineData("SUMMARY_ORIGIN", "ftp://workbench.example.com")]
    public void Wrong_settings_stop_the_start(string key, string value) =>
        Assert.Contains(key, Assert.Throws<InvalidOperationException>(() => AppSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [key] = value }).Build())).Message, StringComparison.Ordinal);

    [Fact]
    public void A_secret_can_come_from_a_file()
    {
        var file = Path.GetTempFileName();
        File.WriteAllText(file, "from-a-file\n");
        Assert.Contains("from-a-file", AppSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["DB_PASSWORD_FILE"] = file, ["DB_PASSWORD"] = "other" }).Build()).ConnectionString, StringComparison.Ordinal);
        File.Delete(file);
    }

    [Fact]
    public void Comparison_finds_better_worse_new_and_removed_controls()
    {
        static AssessmentItem Item(string code, ControlResult result) => new() { Code = code, Title = code, CategoryKey = "c", CategoryName = "C", Weight = 1, Result = result };
        var c = ReportBuilder.Compare(new Assessment { Title = "Old", TemplateName = "T" },
            [Item("A", ControlResult.NotMet), Item("B", ControlResult.Met), Item("C", ControlResult.Met), Item("D", ControlResult.NotApplicable), Item("Z", ControlResult.Met)],
            [Item("A", ControlResult.Partial), Item("B", ControlResult.NotMet), Item("C", ControlResult.Met), Item("D", ControlResult.NotMet), Item("N", ControlResult.Met)], t => t);
        Assert.Equal(["improved", "worsened", "unchanged", "unchanged", "new_control", "removed_control"], c.Controls.Select(x => x.Change));
        Assert.Equal((1, 1, 2), (c.Improved, c.Worsened, c.Unchanged));
    }
}
