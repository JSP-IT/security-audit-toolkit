using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

public sealed class AccountTests
{
    [Fact]
    public async Task The_first_administrator_needs_the_setup_code_and_is_made_once()
    {
        await using var app = await TestApp.StartAsync();
        var browser = app.Anonymous();
        object Setup(string code, string password = "a long password 1") => new { code, name = "Aino", email = "Aino@Example.com", password, language = "fi" };
        Assert.True((await browser.GetAsync<AuthEndpoints.Info>("info")).NeedsSetup);
        await browser.FailsAsync(400, "invalid", HttpMethod.Post, "setup", Setup("wrong"));
        await browser.FailsAsync(400, "invalid", HttpMethod.Post, "setup", Setup(TestApp.SetupCode, "short"));
        await browser.FailsAsync(400, "invalid", HttpMethod.Post, "setup", Setup(TestApp.SetupCode, "aaaaaaaaaaaaaaaa"));
        await browser.PostAsync("setup", Setup(TestApp.SetupCode));
        var me = await browser.GetAsync<AuthEndpoints.Me>("me");
        Assert.Equal(("aino@example.com", true, "fi"), (me.Email, me.IsPlatformAdmin, me.Language));
        await app.Anonymous().FailsAsync(409, "setup_done", HttpMethod.Post, "setup", Setup(TestApp.SetupCode));
        Assert.False((await browser.GetAsync<AuthEndpoints.Info>("info")).NeedsSetup);
    }

    [Fact]
    public async Task Five_wrong_passwords_lock_the_account_for_a_while()
    {
        await using var app = await TestApp.StartAsync();
        await app.UserAsync("Aino");
        var browser = app.Anonymous();
        var right = new { email = "aino@example.com", password = TestApp.Password };
        for (var i = 0; i < 5; i++)
        {
            await browser.FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = "aino@example.com", password = "wrong" });
        }
        await browser.FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", right);
        await browser.FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = "nobody@example.com", password = "wrong" });
        app.Time.Now = app.Time.Now.AddMinutes(16);
        await browser.PostAsync("sign-in", right);
    }

    [Fact]
    public async Task Sign_in_attempts_are_limited_by_address()
    {
        await using var app = await TestApp.StartAsync(("SIGN_INS_PER_MINUTE", "3"));
        var browser = app.Anonymous();
        for (var i = 0; i < 3; i++)
        {
            await browser.FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = $"a{i}@example.com", password = "wrong" });
        }
        await browser.FailsAsync(429, "too_many", HttpMethod.Post, "sign-in", new { email = "b@example.com", password = "wrong" });
    }

    [Fact]
    public async Task Sessions_end_by_sign_out_time_password_change_and_disabling()
    {
        await using var app = await TestApp.StartAsync();
        var root = await app.UserAsync("Root", platformAdmin: true);
        var user = await app.UserAsync("Aino");
        var platform = await app.SignInAsync(root.Name);
        async Task GoneAsync(Browser b) => await b.FailsAsync(401, "signed_out", HttpMethod.Get, "me");

        var one = await app.SignInAsync(user.Name);
        await one.PostAsync("me/sign-out");
        await GoneAsync(one);

        var (two, three) = (await app.SignInAsync(user.Name), await app.SignInAsync(user.Name));
        await two.FailsAsync(400, "invalid", HttpMethod.Put, "me/password", new { current = "wrong", password = "another long password" });
        await two.PutAsync("me/password", new { current = TestApp.Password, password = "another long password" });
        await two.GetAsync<JsonElement>("me");
        await GoneAsync(three);

        await platform.PutAsync($"platform/users/{user.Id}", new { disabled = true, isPlatformAdmin = false });
        await GoneAsync(two);
        await app.Anonymous().FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = user.Email, password = "another long password" });
        await platform.FailsAsync(409, "own_account", HttpMethod.Put, $"platform/users/{root.Id}", new { disabled = true, isPlatformAdmin = false });

        app.Time.Now = app.Time.Now.AddHours(9);
        await GoneAsync(platform);
    }

    [Fact]
    public async Task Two_step_sign_in_with_app_codes_and_recovery_codes()
    {
        await using var app = await TestApp.StartAsync();
        await app.UserAsync("Aino");
        var browser = await app.SignInAsync("Aino");
        var start = await browser.PostAsync<AuthEndpoints.TotpStart>("me/totp");
        string Code() => Secrets.TotpCode(start.Secret, app.Time.Now.ToUnixTimeSeconds() / 30);
        await browser.FailsAsync(400, "invalid", HttpMethod.Post, "me/totp/enable", new { password = TestApp.Password, code = "000000" });
        var recovery = (await browser.PostAsync<AuthEndpoints.RecoveryCodes>("me/totp/enable", new { password = TestApp.Password, code = Code() })).Codes;
        Assert.Equal(8, recovery.Count);
        Assert.DoesNotContain(start.Secret, await app.InDbAsync(null, db => db.Users.Select(u => u.TotpSecret!).SingleAsync()), StringComparison.Ordinal);

        async Task<bool> SignInAsync(string? code) => (await app.Anonymous().SendAsync(HttpMethod.Post, "sign-in", new { email = "aino@example.com", password = TestApp.Password, code })) is { IsSuccessStatusCode: true } r
            && !(await r.Content.ReadAsStringAsync()).Contains("true", StringComparison.Ordinal);
        Assert.False(await SignInAsync(null));
        Assert.False(await SignInAsync(Code())); // The same code was used above.
        app.Time.Now = app.Time.Now.AddSeconds(30);
        Assert.True(await SignInAsync(Code()));
        Assert.True(await SignInAsync(recovery[0]));
        Assert.False(await SignInAsync(recovery[0]));
        app.Time.Now = app.Time.Now.AddSeconds(30);
        await browser.PostAsync("me/totp/disable", new { password = TestApp.Password, code = Code() });
        Assert.True(await SignInAsync(null));
    }

    [Fact]
    public async Task Changes_need_the_header_that_other_sites_cannot_send()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        Assert.Equal(403, (int)(await team.Auditor.SendAsync(HttpMethod.Post, "~/risks", new { title = "x", likelihood = 1, impact = 1 }, header: false)).StatusCode);
        Assert.Equal(200, (int)(await team.Auditor.SendAsync(HttpMethod.Get, "~/risks", header: false)).StatusCode);
    }

    [Fact]
    public async Task Pages_and_answers_have_the_security_headers_and_the_cookie_its_flags()
    {
        await using var app = await TestApp.StartAsync();
        await app.UserAsync("Aino");
        var response = await app.Anonymous().SendAsync(HttpMethod.Post, "sign-in", new { email = "aino@example.com", password = TestApp.Password });
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unsafe", Assert.Single(response.Headers.GetValues("Content-Security-Policy")), StringComparison.Ordinal);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Https_can_be_required_behind_a_trusted_proxy()
    {
        await using var app = await TestApp.StartAsync(("REQUIRE_HTTPS", "true"));
        await app.Anonymous().FailsAsync(403, "https", HttpMethod.Get, "info");
        Assert.Equal(200, (int)(await app.Anonymous().Client.GetAsync("/health")).StatusCode);
        using var secure = app.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        Assert.Equal(200, (int)(await secure.GetAsync("/api/v1/info")).StatusCode);
    }

    [Fact]
    public async Task A_new_member_chooses_a_password_with_a_link_that_works_once()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var link = await team.Admin.PostAsync<PlatformEndpoints.LinkToken>("~/members", new { name = "Uusi", email = "uusi@example.com", role = "contributor" });
        var browser = app.Anonymous();
        Assert.Equal("Uusi", (await browser.PostAsync<AuthEndpoints.LinkInfo>("setup-links/check", new { token = link.Token })).Name);
        await browser.PostAsync("setup-links/use", new { token = link.Token, password = "a new long password" });
        Assert.Equal(Role.Contributor, Assert.Single((await browser.GetAsync<AuthEndpoints.Me>("me")).Organizations).Role);
        await app.Anonymous().FailsAsync(410, "link_gone", HttpMethod.Post, "setup-links/use", new { token = link.Token, password = "a new long password" });

        var second = await team.Admin.PostAsync<PlatformEndpoints.LinkToken>($"~/members/{link.UserId}/setup-link");
        app.Time.Now = app.Time.Now.AddDays(8);
        await app.Anonymous().FailsAsync(410, "link_gone", HttpMethod.Post, "setup-links/check", new { token = second.Token });
    }

    [Fact]
    public async Task The_keeper_of_the_server_can_recover_a_platform_administrator_but_nobody_else()
    {
        await using var app = await TestApp.StartAsync();
        await app.UserAsync("Boss", platformAdmin: true);
        await app.UserAsync("Worker");
        async Task<string?> RecoverAsync(string email)
        {
            await using var scope = app.Services.CreateAsyncScope();
            return await PlatformEndpoints.RecoverAsync(scope.ServiceProvider.GetRequiredService<AuditDb>(), scope.ServiceProvider.GetRequiredService<AuditLog>(), app.Time, email, CancellationToken.None);
        }
        Assert.Null(await RecoverAsync("worker@example.com"));
        Assert.Null(await RecoverAsync("nobody@example.com"));
        var token = await RecoverAsync("Boss@example.com");
        var boss = app.Anonymous();
        await boss.PostAsync("setup-links/use", new { token, password = "another long sentence" });
        Assert.Contains((await boss.GetAsync<Paged<OrgEndpoints.AuditRow>>("platform/audit")).Items, row => row is { Action: "platform.link_created", Actor: "{actor.server}" });
    }

    [Fact]
    public async Task An_organisation_cannot_take_over_an_account_that_others_use()
    {
        await using var app = await TestApp.StartAsync();
        var ours = await app.TeamAsync("Our");
        var theirs = await app.TeamAsync("Their");
        await ours.Admin.FailsAsync(409, "account_exists", HttpMethod.Post, "~/members", new { name = "x", email = "theirauditor@example.com", role = "viewer" });
        var shared = theirs.People[Role.Auditor].Id;
        await ours.Platform.PostAsync($"platform/organizations/{ours.Organization}/members", new { userId = shared, role = "viewer" });
        await ours.Admin.FailsAsync(409, "shared_account", HttpMethod.Post, $"~/members/{shared}/setup-link");
        await ours.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{shared}/setup-link");
    }

    [Fact]
    public async Task The_last_administrator_stays()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        var root = (await team.Platform.GetAsync<AuthEndpoints.Me>("me")).Id;
        var admin = team.People[Role.OrgAdmin].Id;
        await team.Admin.DeleteAsync($"~/members/{root}");
        await team.Admin.FailsAsync(409, "last_admin", HttpMethod.Put, $"~/members/{admin}", new { role = "viewer" });
        await team.Admin.FailsAsync(409, "last_admin", HttpMethod.Delete, $"~/members/{admin}");
        await team.Admin.PutAsync($"~/members/{team.People[Role.Auditor].Id}", new { role = "orgAdmin" });
        // Two administrators step down at the same moment: only one of them can.
        var results = await Task.WhenAll(team.Admin.SendAsync(HttpMethod.Put, $"~/members/{admin}", new { role = "viewer" }),
            team.Auditor.SendAsync(HttpMethod.Put, $"~/members/{team.People[Role.Auditor].Id}", new { role = "viewer" }));
        Assert.Equal(1, await app.InDbAsync(team.Organization, db => db.Memberships.CountAsync(m => m.Role == Role.OrgAdmin)));
        Assert.Single(results, r => r.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Deleting_an_organisation_needs_its_name_and_removes_everything()
    {
        await using var app = await TestApp.StartAsync();
        var team = await app.TeamAsync();
        await team.Auditor.AssessmentAsync();
        await team.Auditor.EvidenceAsync();
        await team.Platform.FailsAsync(400, "invalid", HttpMethod.Delete, $"platform/organizations/{team.Organization}?confirm=Comp");
        await team.Platform.DeleteAsync($"platform/organizations/{team.Organization}?confirm=Company");
        await team.Admin.FailsAsync(404, "not_found", HttpMethod.Get, "~");
        Assert.Equal(0, await app.InDbAsync(null, db => db.AuditEvents.CountAsync(a => a.OrganizationId == team.Organization)));
        Assert.Equal(1, await app.InDbAsync(null, db => db.AuditEvents.CountAsync(a => a.Action == "platform.organization_deleted")));
        Assert.Empty(Directory.GetDirectories(Path.Combine(app.DataPath, "files")));
    }

    [Fact]
    public async Task A_language_that_comes_from_another_application_does_not_touch_the_name()
    {
        await using var app = await TestApp.StartAsync();
        await app.UserAsync("Anna");
        var browser = await app.SignInAsync("Anna");
        await browser.PutAsync("me", new { language = "fi" });
        var me = await browser.GetAsync<AuthEndpoints.Me>("me");
        Assert.Equal(("Anna", "fi"), (me.Name, me.Language));
        await browser.FailsAsync(400, "invalid", HttpMethod.Put, "me", new { name = "", language = "fi" });
        await browser.FailsAsync(400, "invalid", HttpMethod.Put, "me", new { language = "sv" });
    }
}
