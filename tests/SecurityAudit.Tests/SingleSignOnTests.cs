using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using SecurityAudit.Auth;
using SecurityAudit.Data;
using SecurityAudit.Features;

namespace SecurityAudit.Tests;

/// <summary>Single sign-on against a provider made in the test. docs/administration.md describes the same rules.</summary>
public sealed class SingleSignOnTests
{
    private const string Company = "Example Company";

    private static async Task<(TestApp App, FakeProvider Provider)> StartAsync(bool localLogin = false, string? organization = Company, params (string Key, string Value)[] more)
    {
        var provider = new FakeProvider();
        var app = new TestApp { Provider = provider };
        await app.InitializeAsync();
        // The framework checks the times of tokens with the clock of the computer.
        app.Time.Now = DateTimeOffset.UtcNow;
        foreach (var (key, value) in new[]
        {
            ("OIDC_ISSUER", FakeProvider.Issuer), ("OIDC_CLIENT_SECRET", provider.ClientSecret), ("PUBLIC_URL", FakeProvider.PublicUrl), ("OIDC_ORGANIZATION", organization ?? ""),
            ("AUTH_LOCAL_LOGIN", localLogin ? "true" : "false"),
        }.Concat(more))
        {
            app.Settings[key] = value;
        }
        return (app, provider);
    }

    /// <summary>A browser at the address where people open the application.</summary>
    private static Browser Browser(TestApp app) => new(app.CreateClient(new() { AllowAutoRedirect = false, BaseAddress = new Uri(FakeProvider.PublicUrl) }));

    private static async Task<Dictionary<string, string>> AskAsync(Browser browser, string address = "/auth/oidc/login")
    {
        var answer = await browser.Client.GetAsync(new Uri(address, UriKind.Relative));
        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.StartsWith(FakeProvider.Issuer + "/protocol/openid-connect/auth?", answer.Headers.Location!.AbsoluteUri, StringComparison.Ordinal);
        return Query(answer.Headers.Location);
    }

    private static Dictionary<string, string> Query(Uri address) => QueryHelpers.ParseQuery(address.Query).ToDictionary(p => p.Key, p => p.Value.ToString());

    private static Task<HttpResponseMessage> ReturnAsync(Browser browser, string code, string state) =>
        browser.Client.GetAsync(new Uri($"/auth/oidc/callback?code={code}&state={Uri.EscapeDataString(state)}", UriKind.Relative));

    private static async Task<(Browser Browser, HttpResponseMessage Answer)> TryAsync(TestApp app, FakeProvider provider, Dictionary<string, object?> person, string address = "/auth/oidc/login")
    {
        var browser = Browser(app);
        var asked = await AskAsync(browser, address);
        person = new(person) { ["nonce"] = asked["nonce"] };
        return (browser, await ReturnAsync(browser, provider.Code(provider.Sign(person), asked["code_challenge"]), asked["state"]));
    }

    private static async Task<(Browser Browser, AuthEndpoints.Me Me)> SignInAsync(TestApp app, FakeProvider provider, Dictionary<string, object?> person, string address = "/auth/oidc/login")
    {
        var (browser, answer) = await TryAsync(app, provider, person, address);
        Assert.True(answer.StatusCode == HttpStatusCode.Redirect, $"{(int)answer.StatusCode} {await answer.Content.ReadAsStringAsync()}");
        var me = await browser.GetAsync<AuthEndpoints.Me>("me");
        browser.Organization = me.Organizations.Count == 1 ? me.Organizations[0].Id : null;
        return (browser, me);
    }

    private static async Task RefusedAsync(HttpResponseMessage answer, int status, string code)
    {
        Assert.Equal((status, "text/html"), ((int)answer.StatusCode, answer.Content.Headers.ContentType!.MediaType));
        Assert.Contains($"data-notice=\"{code}\"", await answer.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain(answer.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [], c => c.StartsWith("sat_session=", StringComparison.Ordinal));
    }

    private static Task<HttpResponseMessage> LogoutAsync(TestApp app, HttpContent content) =>
        app.CreateClient(new() { HandleCookies = false, BaseAddress = new Uri("http://app:8080") }).PostAsync(new Uri(BackchannelLogout.Path, UriKind.Relative), content);

    private static Task<HttpResponseMessage> LogoutAsync(TestApp app, string token) => LogoutAsync(app, new FormUrlEncodedContent([new("logout_token", token)]));

    private static async Task<bool> SignedInAsync(Browser browser) => (await browser.SendAsync(HttpMethod.Get, "me")).IsSuccessStatusCode;

    private static AppSettings Read(params (string Key, string? Value)[] settings) =>
        AppSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => s.Value)).Build());

    [Fact]
    public async Task The_request_to_the_provider_has_pkce_state_nonce_and_the_public_address()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        var browser = Browser(app);
        var answer = await browser.Client.GetAsync(new Uri("/auth/oidc/login?next=%2Faccount&ui=fi", UriKind.Relative));
        var query = Query(answer.Headers.Location!);
        Assert.Equal(("code", "S256", FakeProvider.ClientId, "openid profile email", FakeProvider.PublicUrl + "/auth/oidc/callback", "fi"),
            (query["response_type"], query["code_challenge_method"], query["client_id"], query["scope"], query["redirect_uri"], query["ui_locales"]));
        Assert.True(query["state"].Length > 40 && query["nonce"].Length > 40);
        var cookies = answer.Headers.GetValues("Set-Cookie").ToList();
        Assert.Equal(2, cookies.Count);
        Assert.All(cookies, c => Assert.True(c.Contains("samesite=lax", StringComparison.OrdinalIgnoreCase) && c.Contains("httponly", StringComparison.OrdinalIgnoreCase) && c.Contains("secure", StringComparison.OrdinalIgnoreCase), c));
        // No page of the application opens at the provider's return address without its answer.
        await RefusedAsync(await browser.Client.GetAsync(new Uri("/auth/oidc/callback", UriKind.Relative)), 400, "sso_failed");
        await RefusedAsync(await browser.Client.GetAsync(new Uri("/auth/oidc/callback?error=access_denied&state=x", UriKind.Relative)), 400, "sso_failed");
    }

    [Theory]
    [InlineData("Viewer", Role.Viewer, false)]
    [InlineData("contributor,VIEWER,unknown", Role.Contributor, false)]
    [InlineData("viewer,auditor,contributor", Role.Auditor, false)]
    [InlineData("auditor,admin", Role.OrgAdmin, false)]
    [InlineData("Platform-Admin", null, true)]
    [InlineData("platform-admin,viewer", Role.Viewer, true)]
    [InlineData("orgAdmin,operator,editor,3", null, false)]
    [InlineData("", null, false)]
    public void The_strongest_known_role_of_this_client_counts(string roles, Role? role, bool platformAdmin)
    {
        SsoPerson Of(string claim) => SsoPerson.From(new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "1"), new Claim("resource_access", claim)])), FakeProvider.ClientId)!;
        var person = Of(JsonSerializer.Serialize(FakeProvider.Person("1", null, roles.Split(','))["resource_access"]));
        Assert.Equal((role, platformAdmin, "1"), (person.Role, person.PlatformAdmin, person.Name));
        string[] strangeClaims = ["", "[]", "{", "\"admin\"", """{"CLIENT":["admin"]}""", """{"CLIENT":{"roles":"admin"}}""", """{"CLIENT":{"roles":[1,null]}}"""];
        foreach (var strange in strangeClaims.Select(c => c.Replace("CLIENT", FakeProvider.ClientId, StringComparison.Ordinal)))
        {
            Assert.Equal((null, false), (Of(strange).Role, Of(strange).PlatformAdmin));
        }
    }

    [Fact]
    public async Task The_first_administrator_makes_the_organisation_and_the_provider_decides_the_roles_at_every_sign_in()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        // Before there is an organisation, others get in but see nothing yet.
        Assert.Empty((await SignInAsync(app, provider, FakeProvider.Person("early", "early@example.com", "auditor"))).Me.Organizations);

        var (admin, me) = await SignInAsync(app, provider, FakeProvider.Person("anna", "Anna@Example.com", "admin", "platform-admin"), "/auth/oidc/login?next=%2Faccount%3Fa%3D1&ui=fi");
        Assert.Equal(("Test anna", "anna@example.com", "fi", true, false, true), (me.Name, me.Email, me.Language, me.IsPlatformAdmin, me.HasPassword, me.SingleSignOn));
        Assert.Equal((Company, Role.OrgAdmin), (Assert.Single(me.Organizations).Name, me.Organizations[0].Role));
        Assert.Equal(3, (await admin.GetAsync<List<TemplateEndpoints.TemplateRow>>("~/templates")).Count);
        var other = (await admin.PostAsync<Created>("platform/organizations", new { name = "Another company", language = "en" })).Id;

        // One role after another. Rights here follow, and the roles of other organisations stay.
        var (_, viewer) = await SignInAsync(app, provider, FakeProvider.Person("ville", "ville@example.com", "viewer"));
        Assert.Equal(Role.Viewer, Assert.Single(viewer.Organizations).Role);
        await admin.PostAsync($"platform/organizations/{other}/members", new { userId = viewer.Id, role = "contributor" });
        var (_, auditor) = await SignInAsync(app, provider, new(FakeProvider.Person("ville", "ville.new@example.com", "auditor", "viewer")) { ["name"] = "Ville Virtanen" });
        Assert.Equal((viewer.Id, "Ville Virtanen", "ville.new@example.com"), (auditor.Id, auditor.Name, auditor.Email));
        Assert.Equal([("Another company", Role.Contributor), (Company, Role.Auditor)], auditor.Organizations.Select(o => (o.Name, o.Role)));
        var (_, platform) = await SignInAsync(app, provider, FakeProvider.Person("ville", "ville.new@example.com", "platform-admin"));
        Assert.True(platform.IsPlatformAdmin);
        Assert.Equal("Another company", Assert.Single(platform.Organizations).Name);
        Assert.False((await SignInAsync(app, provider, FakeProvider.Person("ville", "ville.new@example.com", "viewer"))).Me.IsPlatformAdmin);

        var log = (await admin.GetAsync<Paged<OrgEndpoints.AuditRow>>("~/audit")).Items;
        Assert.Equal(["organization.created", "member.added", "member.role_changed", "member.removed", "member.added"], log.Reverse().Select(a => a.Action));
        Assert.Equal(("{actor.sso}", "Ville Virtanen: {role.auditor}"), (log[2].Actor, log[2].Detail));
        var members = await admin.GetAsync<List<OrgEndpoints.MemberView>>("~/members");
        Assert.All(members, m => Assert.Equal((true, true, false), (m.SingleSignOn, m.RoleFromProvider, m.Pending)));
        admin.Organization = other;
        Assert.All(await admin.GetAsync<List<OrgEndpoints.MemberView>>("~/members"), m => Assert.Equal((true, false), (m.SingleSignOn, m.RoleFromProvider)));
    }

    [Fact]
    public async Task People_without_a_role_an_address_or_an_open_account_get_no_session()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        await RefusedAsync((await TryAsync(app, provider, FakeProvider.Person("none", "none@example.com", "something"))).Answer, 403, "sso_no_access");
        await RefusedAsync((await TryAsync(app, provider, FakeProvider.Person("mail", null, "viewer"))).Answer, 403, "sso_no_email");
        await RefusedAsync((await TryAsync(app, provider, FakeProvider.Person("mail", "not an address", "viewer"))).Answer, 403, "sso_no_email");
        Assert.Equal(0, await app.InDbAsync(null, db => db.Users.CountAsync()));

        var (admin, _) = await SignInAsync(app, provider, FakeProvider.Person("boss", "boss@example.com", "admin", "platform-admin"));
        var (closed, me) = await SignInAsync(app, provider, FakeProvider.Person("closed", "closed@example.com", "auditor"));
        await admin.PutAsync($"platform/users/{me.Id}", new { disabled = true, isPlatformAdmin = false });
        Assert.False(await SignedInAsync(closed));
        await RefusedAsync((await TryAsync(app, provider, FakeProvider.Person("closed", "closed@example.com", "admin"))).Answer, 403, "sso_disabled");
    }

    private static Dictionary<string, object?> Unverified(Dictionary<string, object?> person) => new(person) { ["email_verified"] = false };

    [Fact]
    public async Task An_account_that_was_here_is_linked_by_a_verified_address_and_its_password_ends()
    {
        var (app, provider) = await StartAsync(localLogin: true, organization: "Company");
        await using var stop = app;
        var team = await app.TeamAsync();
        var auditor = team.People[Role.Auditor];
        var token = (await team.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{auditor.Id}/setup-link")).Token;
        await RefusedAsync((await TryAsync(app, provider, Unverified(FakeProvider.Person("a", auditor.Email, "admin")))).Answer, 403, "sso_email_conflict");

        await app.InDbAsync(null, db => db.Users.Where(u => u.Id == auditor.Id).ExecuteUpdateAsync(u => u.SetProperty(x => x.TotpEnabled, true).SetProperty(x => x.TotpSecret, "x")));
        Assert.True(await SignedInAsync(team.Auditor));
        // Some providers write the value as text.
        var (_, me) = await SignInAsync(app, provider, new(FakeProvider.Person("a", auditor.Email.ToUpperInvariant(), "contributor")) { ["email_verified"] = "true" });
        Assert.Equal((auditor.Id, Role.Contributor, false, false), (me.Id, Assert.Single(me.Organizations).Role, me.HasPassword, me.TotpEnabled));
        Assert.False(await SignedInAsync(team.Auditor));
        await app.Anonymous().FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = auditor.Email, password = TestApp.Password });
        await app.Anonymous().FailsAsync(410, "link_gone", HttpMethod.Post, "setup-links/use", new { token, password = TestApp.Password });
        await team.Admin.FailsAsync(409, "sso_account", HttpMethod.Post, $"~/members/{auditor.Id}/setup-link");
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(false, false), await app.Anonymous().PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));
        Assert.Contains((await team.Platform.GetAsync<Paged<OrgEndpoints.AuditRow>>("platform/audit")).Items, a => a.Action == "account.sso_linked" && a.Actor == "Auditor");

        // The platform administrator may give a password again, and the next single sign-on leaves it.
        token = (await team.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{auditor.Id}/setup-link")).Token;
        await app.Anonymous().PostAsync("setup-links/use", new { token, password = TestApp.Password });
        Assert.True((await SignInAsync(app, provider, FakeProvider.Person("a", auditor.Email, "contributor"))).Me.HasPassword);
        Assert.True(await SignedInAsync(await app.SignInAsync("Auditor")));
    }

    [Fact]
    public async Task The_administrator_of_another_organisation_does_not_get_in_with_an_account_that_they_prepared()
    {
        var (app, provider) = await StartAsync(localLogin: true, organization: Company);
        await using var stop = app;
        // They add the victim's address to their own organisation, open the password link themselves and stay signed in.
        var theirs = await app.TeamAsync("Their");
        var link = (await theirs.Admin.PostAsync<PlatformEndpoints.LinkToken>("~/members", new { name = "Victim", email = "victim@example.com", role = "viewer" })).Token;
        var inside = app.Anonymous();
        await inside.PostAsync("setup-links/use", new { token = link, password = TestApp.Password });
        Assert.True(await SignedInAsync(inside));

        var (_, me) = await SignInAsync(app, provider, FakeProvider.Person("victim", "victim@example.com", "admin", "platform-admin"));
        Assert.Equal(["Example Company", "TheirCompany"], me.Organizations.Select(o => o.Name));
        Assert.False(await SignedInAsync(inside));
        await app.Anonymous().FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = "victim@example.com", password = TestApp.Password });
        Assert.NotEqual(HttpStatusCode.OK, (await theirs.Admin.SendAsync(HttpMethod.Post, $"~/members/{me.Id}/setup-link")).StatusCode);
    }

    [Fact]
    public async Task The_keeper_of_the_server_gets_in_when_the_provider_is_lost()
    {
        var (app, provider) = await StartAsync(localLogin: true);
        await using var stop = app;
        var (_, me) = await SignInAsync(app, provider, FakeProvider.Person("only", "only@example.com", "admin", "platform-admin"));
        provider.Down = true;
        // What the command --recover does.
        await using var scope = app.Services.CreateAsyncScope();
        var token = await PlatformEndpoints.RecoverAsync(scope.ServiceProvider.GetRequiredService<AuditDb>(), scope.ServiceProvider.GetRequiredService<AuditLog>(), app.Time, me.Email, default);
        var browser = Browser(app);
        await browser.PostAsync("setup-links/use", new { token, password = TestApp.Password });
        var own = await browser.GetAsync<AuthEndpoints.Me>("me");
        Assert.Equal((me.Id, true, true), (own.Id, own.IsPlatformAdmin, own.HasPassword));
    }

    [Fact]
    public async Task A_linked_account_takes_a_new_address_only_when_it_is_verified_and_free()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        // A new account may have an address that is not verified.
        var first = (await SignInAsync(app, provider, Unverified(FakeProvider.Person("a", "a@example.com", "admin")))).Me;
        Assert.Equal("a@example.com", first.Email);
        var changed = (await SignInAsync(app, provider, new(Unverified(FakeProvider.Person("a", "new@example.com", "auditor"))) { ["name"] = "New Name" })).Me;
        Assert.Equal((first.Id, "a@example.com", "New Name", Role.Auditor), (changed.Id, changed.Email, changed.Name, changed.Organizations[0].Role));
        Assert.Equal("new@example.com", (await SignInAsync(app, provider, FakeProvider.Person("a", "new@example.com", "auditor"))).Me.Email);
        await SignInAsync(app, provider, FakeProvider.Person("b", "b@example.com", "viewer"));
        Assert.Equal("b@example.com", (await SignInAsync(app, provider, FakeProvider.Person("b", "new@example.com", "viewer"))).Me.Email);
    }

    [Fact]
    public async Task Taking_the_address_of_somebody_who_has_not_signed_in_yet_gives_nothing()
    {
        var (app, provider) = await StartAsync(localLogin: true, organization: "Company");
        await using var stop = app;
        var team = await app.TeamAsync();
        // An account of their own, connected to the provider and with a password, whose address they then change to the victim's.
        var (attacker, attackerMe) = await SignInAsync(app, provider, FakeProvider.Person("attacker", "viewer@example.com", "viewer"));
        var token = (await team.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{attackerMe.Id}/setup-link")).Token;
        await app.Anonymous().PostAsync("setup-links/use", new { token, password = TestApp.Password });
        (attacker, _) = await SignInAsync(app, provider, Unverified(FakeProvider.Person("attacker", "victim@example.com", "viewer")));
        var (victim, victimMe) = await SignInAsync(app, provider, FakeProvider.Person("victim", "victim@example.com", "admin", "platform-admin"));
        Assert.NotEqual(attackerMe.Id, victimMe.Id);
        await app.Anonymous().FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = "victim@example.com", password = TestApp.Password });
        var still = await attacker.GetAsync<AuthEndpoints.Me>("me");
        Assert.Equal((attackerMe.Id, Role.Viewer, false), (still.Id, still.Organizations[0].Role, still.IsPlatformAdmin));
        Assert.True(await SignedInAsync(victim));
    }

    [Fact]
    public async Task An_account_that_goes_to_another_person_of_the_provider_loses_its_sessions_and_password()
    {
        var (app, provider) = await StartAsync(localLogin: true, organization: "Company");
        await using var stop = app;
        var team = await app.TeamAsync();
        var viewer = team.People[Role.Viewer];
        var (old, _) = await SignInAsync(app, provider, FakeProvider.Person("old", viewer.Email, "viewer"));
        var token = (await team.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{viewer.Id}/setup-link")).Token;
        await app.Anonymous().PostAsync("setup-links/use", new { token, password = TestApp.Password });
        (old, _) = await SignInAsync(app, provider, FakeProvider.Person("old", viewer.Email, "viewer"));
        var password = await app.SignInAsync("Viewer");
        Assert.True(await SignedInAsync(old) && await SignedInAsync(password));
        token = (await team.Platform.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{viewer.Id}/setup-link")).Token;
        await RefusedAsync((await TryAsync(app, provider, Unverified(FakeProvider.Person("new", viewer.Email, "viewer")))).Answer, 403, "sso_email_conflict");

        // The same role as before: the change of the person is enough.
        var (_, me) = await SignInAsync(app, provider, FakeProvider.Person("new", viewer.Email, "viewer"));
        Assert.Equal((viewer.Id, false), (me.Id, me.HasPassword));
        Assert.False(await SignedInAsync(old) || await SignedInAsync(password));
        await app.Anonymous().FailsAsync(400, "sign_in", HttpMethod.Post, "sign-in", new { email = viewer.Email, password = TestApp.Password });
        await app.Anonymous().FailsAsync(410, "link_gone", HttpMethod.Post, "setup-links/use", new { token, password = TestApp.Password });
        await RefusedAsync((await TryAsync(app, provider, Unverified(FakeProvider.Person("old", viewer.Email, "admin")))).Answer, 403, "sso_email_conflict");
    }

    [Fact]
    public async Task Two_first_sign_ins_at_the_same_moment_make_one_account_and_one_organisation()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        await Task.WhenAll(Enumerable.Range(0, 5).Select(i => SignInAsync(app, provider, FakeProvider.Person($"{i % 2}", $"{i % 2}@example.com", "admin"))));
        Assert.Equal((2, 1, 2), await app.InDbAsync(null, async db => (await db.Users.CountAsync(), await db.Organizations.CountAsync(), await db.Memberships.IgnoreQueryFilters().CountAsync())));
    }

    [Theory]
    [InlineData("issuer")]
    [InlineData("audience")]
    [InlineData("expired")]
    [InlineData("nonce")]
    [InlineData("unknown key")]
    [InlineData("signature")]
    [InlineData("state")]
    [InlineData("another browser")]
    [InlineData("used code")]
    public async Task An_answer_that_does_not_hold_is_refused(string fault)
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        var browser = Browser(app);
        var asked = await AskAsync(browser);
        var person = new Dictionary<string, object?>(FakeProvider.Person("x", "x@example.com", "admin")) { ["nonce"] = fault == "nonce" ? "another" : asked["nonce"] };
        if (fault == "issuer")
        {
            person["iss"] = "https://auth.example.test/realms/other";
        }
        else if (fault == "audience")
        {
            person["aud"] = "another-application";
        }
        else if (fault == "expired")
        {
            (person["iat"], person["exp"]) = (DateTimeOffset.UtcNow.AddMinutes(-20).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds());
        }
        var token = fault switch { "unknown key" => provider.SignWithUnknownKey(person), "signature" => provider.SignWithBadSignature(person), _ => provider.Sign(person) };
        var code = provider.Code(token, asked["code_challenge"]);
        if (fault == "used code")
        {
            code = "used-before";
        }
        await RefusedAsync(await ReturnAsync(fault == "another browser" ? Browser(app) : browser, code, fault == "state" ? "made-up" : asked["state"]), 400, "sso_failed");
        Assert.Equal(0, await app.InDbAsync(null, db => db.Users.CountAsync()));
    }

    [Fact]
    public async Task The_person_comes_back_to_a_page_of_this_application_only_and_in_the_chosen_language()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        var person = FakeProvider.Person("p", "p@example.com", "admin");
        async Task<string> ToAsync(string next) => (await TryAsync(app, provider, person, "/auth/oidc/login?next=" + Uri.EscapeDataString(next))).Answer.Headers.Location!.OriginalString;
        Assert.Equal("/o/1/risks?status=open&page=2", await ToAsync("/o/1/risks?status=open&page=2"));
        Assert.Equal("/o/1/risks?search=%C3%A4#comments", await ToAsync("/o/1/risks?search=ä#comments"));
        foreach (var next in new[] { "", "/o/..//evil.example", "/x/../auth/oidc/login", "https://evil.example", "//evil.example", "/\\evil.example", "\\/evil.example", "o/1", "/auth/oidc/login?next=/", "/\t/evil.example" })
        {
            Assert.Equal("/", await ToAsync(next));
        }

        // lang is a choice of the person and is saved. ui, the language of the page, is only for the provider and a new account.
        Assert.Equal("en", (await SignInAsync(app, provider, person)).Me.Language);
        Assert.Equal("en", (await SignInAsync(app, provider, person, "/auth/oidc/login?ui=fi")).Me.Language);
        Assert.Equal("fi", (await SignInAsync(app, provider, person, "/auth/oidc/login?lang=fi&ui=en")).Me.Language);
        Assert.Equal("fi", (await SignInAsync(app, provider, person, "/auth/oidc/login?lang=sv")).Me.Language);
        Assert.Equal("fi", (await AskAsync(Browser(app), "/auth/oidc/login?lang=fi&ui=en"))["ui_locales"]);
        Assert.DoesNotContain("ui_locales", await AskAsync(Browser(app), "/auth/oidc/login?lang=sv"));
        var shared = Browser(app);
        shared.Client.DefaultRequestHeaders.Add("Cookie", "workbench_preferences=language=fi&theme=dark&domain=example.test");
        Assert.Equal("fi", (await AskAsync(shared))["ui_locales"]);
    }

    [Fact]
    public async Task With_single_sign_on_only_there_are_no_passwords_and_the_sign_in_page_goes_straight_to_the_provider()
    {
        var (app, provider) = await StartAsync(more: ("OIDC_PROVIDER_NAME", "Company account"));
        await using var stop = app;
        var browser = Browser(app);
        var info = await browser.GetAsync<AuthEndpoints.Info>("info");
        Assert.Equal((false, false, "Company account"), (info.NeedsSetup, info.LocalLogin, info.SingleSignOn!.Name));
        foreach (var path in new[] { "setup", "sign-in", "setup-links/check", "setup-links/use" })
        {
            await browser.FailsAsync(404, "not_found", HttpMethod.Post, path, new { code = "", name = "", email = "", password = "", language = "en", token = "" });
        }
        // Once by itself, and then the button, so that a browser without cookies for the session does not go round.
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(true, false), await browser.PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(false, false), await browser.PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));

        var (admin, me) = await SignInAsync(app, provider, FakeProvider.Person("a", "a@example.com", "admin", "platform-admin"));
        foreach (var (method, path) in new[]
        {
            (HttpMethod.Put, "me/password"), (HttpMethod.Post, "me/totp"), (HttpMethod.Post, "me/totp/enable"), (HttpMethod.Post, "me/totp/disable"), (HttpMethod.Post, "platform/users"),
            (HttpMethod.Post, $"platform/users/{me.Id}/setup-link"), (HttpMethod.Post, $"platform/users/{me.Id}/reset-totp"), (HttpMethod.Post, "~/members"), (HttpMethod.Post, $"~/members/{me.Id}/setup-link"),
        })
        {
            await admin.FailsAsync(404, "not_found", method, path, new { name = "x", email = "x@example.com", role = "viewer", language = "en", isPlatformAdmin = false, current = "", password = "", code = "" });
        }

        // Signing out ends both sessions, and the page says so once.
        var address = (await admin.PostAsync<AuthEndpoints.SignOutAnswer>("me/sign-out")).Redirect!;
        Assert.StartsWith(FakeProvider.Issuer + "/protocol/openid-connect/logout?", address, StringComparison.Ordinal);
        var query = Query(new Uri(address));
        Assert.Equal((FakeProvider.ClientId, FakeProvider.PublicUrl + "/", 3), (query["client_id"], query["post_logout_redirect_uri"], query["id_token_hint"].Split('.').Length));
        Assert.False(await SignedInAsync(admin));
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(false, true), await admin.PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(true, false), await admin.PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));

        // A session that a password once opened does not go on.
        var (again, _) = await SignInAsync(app, provider, FakeProvider.Person("a", "a@example.com", "admin"));
        Assert.NotNull(await app.InDbAsync(null, db => db.Sessions.Select(s => s.IdToken).SingleAsync()));
        Assert.DoesNotContain(".", await app.InDbAsync(null, db => db.Sessions.Select(s => s.IdToken!).SingleAsync()), StringComparison.Ordinal);
        await app.InDbAsync(null, db => db.Sessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.SsoSubject, (string?)null)));
        Assert.False(await SignedInAsync(again));
    }

    [Fact]
    public async Task The_organisation_of_the_roles_stays_clear()
    {
        var (app, provider) = await StartAsync();
        await using (app)
        {
            var (admin, _) = await SignInAsync(app, provider, FakeProvider.Person("a", "a@example.com", "admin", "platform-admin"));
            await admin.FailsAsync(409, "sso_organization_name", HttpMethod.Put, "~", new { name = "Renamed", settings = new OrgSettings() });
            await admin.PutAsync("~", new { name = Company.ToUpperInvariant(), settings = new OrgSettings() });
            var other = (await admin.PostAsync<Created>("platform/organizations", new { name = "Other", language = "en" })).Id;
            admin.Organization = other;
            await admin.PutAsync("~", new { name = "Other name", settings = new OrgSettings() });
            await admin.FailsAsync(409, "sso_organization_name", HttpMethod.Put, "~", new { name = Company, settings = new OrgSettings() });
        }

        // Without the setting the roles are for the only organisation, whatever its name.
        (app, provider) = await StartAsync(organization: null);
        await using (app)
        {
            var (first, me) = await SignInAsync(app, provider, FakeProvider.Person("a", "a@example.com", "admin", "platform-admin"));
            Assert.Empty(me.Organizations);
            first.Organization = (await first.PostAsync<Created>("platform/organizations", new { name = "Only", language = "en" })).Id;
            await first.PutAsync("~", new { name = "Only one", settings = new OrgSettings() });
            Assert.Equal(("Only one", Role.Auditor), (await SignInAsync(app, provider, FakeProvider.Person("b", "b@example.com", "auditor"))).Me.Organizations.Select(o => (o.Name, o.Role)).Single());
            await first.FailsAsync(409, "sso_organization", HttpMethod.Post, "platform/organizations", new { name = "Second", language = "en" });

            var settings = app.Services.GetRequiredService<AppSettings>();
            await app.InDbAsync(null, async db => { await SsoAccounts.CheckAsync(db, settings, default); return 0; });
            await app.InDbAsync(null, async db =>
            {
                db.Organizations.Add(new Organization { Name = "Second" });
                await db.SaveChangesAsync();
                Assert.Contains("OIDC_ORGANIZATION", (await Assert.ThrowsAsync<InvalidOperationException>(() => SsoAccounts.CheckAsync(db, settings, default))).Message, StringComparison.Ordinal);
                return 0;
            });
        }
    }

    [Fact]
    public async Task The_provider_can_end_its_sessions_here()
    {
        var (app, provider) = await StartAsync(localLogin: true, more: ("REQUIRE_HTTPS", "true"));
        await using var stop = app;
        Dictionary<string, object?> At(string session) => new(FakeProvider.Person("anna", "anna@example.com", "admin", "platform-admin")) { ["sid"] = session };
        var (one, me) = await SignInAsync(app, provider, At("one"));
        var (two, _) = await SignInAsync(app, provider, At("two"));
        var (someone, _) = await SignInAsync(app, provider, FakeProvider.Person("someone", "someone@example.com", "viewer"));
        // The same person with a password too: the platform administrator may give one.
        var link = (await one.PostAsync<PlatformEndpoints.LinkToken>($"platform/users/{me.Id}/setup-link")).Token;
        var password = Browser(app);
        await password.PostAsync("setup-links/use", new { token = link, password = TestApp.Password });
        (one, _) = await SignInAsync(app, provider, At("one"));
        (two, _) = await SignInAsync(app, provider, At("two"));

        var good = FakeProvider.Logout("one", "anna");
        Dictionary<string, object?> With(string name, object? value) => new(good) { [name] = value };
        var parts = provider.Sign(good).Split('.');
        var old = DateTimeOffset.UtcNow.AddMinutes(-10).ToUnixTimeSeconds();
        foreach (var (fault, token) in new Dictionary<string, string>
        {
            ["empty"] = "",
            ["no token"] = "not.a.token",
            ["no signature"] = $"{Base64UrlEncoder.Encode("""{"alg":"none","typ":"JWT"}""")}.{parts[1]}.",
            ["unknown key"] = provider.SignWithUnknownKey(good),
            ["wrong signature"] = provider.SignWithBadSignature(good),
            ["issuer"] = provider.Sign(With("iss", "https://auth.example.test/realms/other")),
            ["audience"] = provider.Sign(With("aud", "another-application")),
            ["expired"] = provider.Sign(With("exp", old)),
            ["issued later"] = provider.Sign(With("iat", DateTimeOffset.UtcNow.AddMinutes(20).ToUnixTimeSeconds())),
            ["no event"] = provider.Sign(With("events", null)),
            ["another event"] = provider.Sign(With("events", new { something = new { } })),
            ["event as text"] = provider.Sign(With("events", FakeProvider.LogoutEvent)),
            ["nonce"] = provider.Sign(With("nonce", "x")),
            ["nobody"] = provider.Sign(FakeProvider.Logout(null, null)),
            ["empty session"] = provider.Sign(With("sid", "")),
            ["number as session"] = provider.Sign(With("sid", 1)),
            ["ID token"] = provider.Sign(new(At("one")) { ["nonce"] = "x" }),
        })
        {
            var refused = await LogoutAsync(app, token);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest && refused.Headers.CacheControl!.NoStore, $"{fault}: {refused.StatusCode}");
            Assert.Equal("""{"error":"invalid_request"}""", await refused.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await LogoutAsync(app, JsonContent.Create(new { logout_token = provider.Sign(good) }))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LogoutAsync(app, new FormUrlEncodedContent([new("logout_token", provider.Sign(good)), new("more", new string('x', BackchannelLogout.MaxBodyBytes))]))).StatusCode);
        Assert.True(await SignedInAsync(one) && await SignedInAsync(two) && await SignedInAsync(password) && await SignedInAsync(someone));

        var done = await LogoutAsync(app, provider.Sign(good));
        Assert.Equal((HttpStatusCode.OK, "", true), (done.StatusCode, await done.Content.ReadAsStringAsync(), done.Headers.CacheControl!.NoStore));
        Assert.False(await SignedInAsync(one));
        Assert.True(await SignedInAsync(two) && await SignedInAsync(password) && await SignedInAsync(someone));
        Assert.Equal(HttpStatusCode.OK, (await LogoutAsync(app, provider.Sign(FakeProvider.Logout("unknown", null)))).StatusCode);
        Assert.True(await SignedInAsync(two));

        (one, _) = await SignInAsync(app, provider, At("one"));
        Assert.Equal(HttpStatusCode.OK, (await LogoutAsync(app, provider.Sign(FakeProvider.Logout(null, "anna")))).StatusCode);
        Assert.False(await SignedInAsync(one) || await SignedInAsync(two));
        Assert.True(await SignedInAsync(password) && await SignedInAsync(someone));
        Assert.True(await SignedInAsync((await SignInAsync(app, provider, At("one"))).Browser));
    }

    [Fact]
    public async Task When_the_provider_does_not_answer_the_page_says_so_and_signing_out_still_works()
    {
        var (app, provider) = await StartAsync();
        await using var stop = app;
        provider.Down = true;
        await RefusedAsync(await Browser(app).Client.GetAsync(new Uri("/auth/oidc/login", UriKind.Relative)), 503, "sso_unavailable");
        var answer = await LogoutAsync(app, provider.Sign(FakeProvider.Logout("one", null)));
        Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"error":"unavailable"}"""), (answer.StatusCode, await answer.Content.ReadAsStringAsync()));
    }

    [Fact]
    public async Task Without_an_issuer_everything_is_as_before()
    {
        await using var app = await TestApp.StartAsync();
        var browser = app.Anonymous();
        var info = await browser.GetAsync<AuthEndpoints.Info>("info");
        Assert.Equal((true, true, null), (info.NeedsSetup, info.LocalLogin, info.SingleSignOn));
        foreach (var path in new[] { "/auth/oidc/login", "/auth/oidc/callback", "/auth/anything" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await browser.Client.GetAsync(new Uri(path, UriKind.Relative))).StatusCode);
        }
        Assert.Equal(HttpStatusCode.NotFound, (await LogoutAsync(app, "x")).StatusCode);
        Assert.Equal(new AuthEndpoints.AutomaticSignIn(false, false), await browser.PostAsync<AuthEndpoints.AutomaticSignIn>("sign-in/automatic"));
        await app.UserAsync("Anna", platformAdmin: true);
        var anna = await app.SignInAsync("Anna");
        Assert.Null((await anna.PostAsync<AuthEndpoints.SignOutAnswer>("me/sign-out")).Redirect);
        // A session that single sign-on opened ends when it is turned off.
        anna = await app.SignInAsync("Anna");
        await app.InDbAsync(null, db => db.Sessions.ExecuteUpdateAsync(s => s.SetProperty(x => x.SsoSubject, "anna")));
        Assert.False(await SignedInAsync(anna));
    }

    [Fact]
    public void Half_of_the_settings_stops_the_start()
    {
        (string, string?)[] all = [("OIDC_ISSUER", FakeProvider.Issuer), ("OIDC_CLIENT_SECRET", "x"), ("PUBLIC_URL", "https://audit.example.com/")];
        var sso = Read(all).Sso!;
        Assert.Equal(("security-audit-toolkit", "https://audit.example.com", null, true), (sso.ClientId, sso.PublicUrl, sso.Organization, Read(all).LocalLogin));
        Assert.Null(Read().Sso);
        void Stops(string about, params (string, string?)[] settings) => Assert.Contains(about, Assert.Throws<InvalidOperationException>(() => Read(settings)).Message, StringComparison.Ordinal);
        Stops("OIDC_CLIENT_SECRET", all[0], all[2]);
        Stops("PUBLIC_URL", all[0], all[1]);
        Stops("PUBLIC_URL", all[0], all[1], ("PUBLIC_URL", "https://example.com/audit"));
        Stops("PUBLIC_URL", all[0], all[1], ("PUBLIC_URL", "audit.example.com"));
        foreach (var name in new[] { "OIDC_CLIENT_ID", "OIDC_CLIENT_SECRET", "OIDC_CLIENT_SECRET_FILE", "OIDC_ORGANIZATION" })
        {
            Stops("OIDC_ISSUER", (name, "x"));
        }
        Stops("OIDC_ISSUER", ("AUTH_LOCAL_LOGIN", "false"));
        Stops("AUTH_LOCAL_LOGIN", ("AUTH_LOCAL_LOGIN", "no"));
        (string, string?)[] At(string issuer, params (string, string?)[] more) => [("OIDC_ISSUER", issuer), all[1], all[2], .. more];
        Stops("https", At("http://auth.example.com/realms/a"));
        Stops("https", At("http://10.0.0.5/realms/a"));
        Stops("https", At("http://localhost.example.com/realms/a"));
        Stops("address", At("auth.example.com"));
        Stops("address", At("https://user@auth.example.com"));
        foreach (var settings in new[] { At("http://localhost:8080/realms/a"), At("http://auth.workbench.localhost/realms/a"), At("http://keycloak:8080/realms/a", ("OIDC_ALLOW_HTTP", "true")) })
        {
            Assert.NotNull(Read(settings).Sso);
        }
    }
}
