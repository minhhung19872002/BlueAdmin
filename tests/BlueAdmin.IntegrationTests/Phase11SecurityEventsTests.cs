using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.Infrastructure.Sessions;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// <c>POST /blueid/events</c> with signed security events as BlueID sends them (contract 7.1–7.5): which ones are taken, and what they do
/// to the BlueAdmin sessions of the person or the organization.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11SecurityEventsTests(BlueAdminFixture fx)
{
    private const string Audience = "https://api.admin.blue.test";
    private static readonly string[] Everything = ["GLOBAL_ADMIN"];

    private FakeUser NewAdmin(string tenant = BlueAdminFixture.TenantA, string domain = "acme.test")
    {
        var user = fx.BlueId.Data.AddUser(tenant, "ev" + Guid.NewGuid().ToString("N")[..10] + "@" + domain, "Event Admin", Everything[0]);
        user.Locale = "en";
        return user;
    }

    private async Task<HttpResponseMessage> PostAsync(string set, string contentType = "application/secevent+jwt")
    {
        using var client = fx.Server.CreateClient();
        var content = new StringContent(set, Encoding.ASCII);
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return await client.PostAsync("https://localhost/blueid/events", content);
    }

    private async Task DeliverAsync(string set) => (await PostAsync(set)).StatusCode.Should().Be(HttpStatusCode.Accepted);

    private Task DeliverAsync(string type, FakeUser user, object payload, DateTimeOffset? toe = null) =>
        DeliverAsync(fx.BlueId.SecurityEvent(type, "user", user.Id, user.TenantId, payload, Audience, toe));

    private static async Task<bool> SignedInAsync(AdminBrowser browser) => (await browser.GetAsync("/api/me")).StatusCode switch
    {
        HttpStatusCode.OK => true,
        HttpStatusCode.Unauthorized => false,
        var other => throw new InvalidOperationException("unexpected " + other),
    };

    private async Task<List<AdminSession>> SessionsAsync(FakeUser user)
    {
        var valkey = fx.Service<IConnectionMultiplexer>().GetDatabase();
        var store = fx.Service<IAdminSessionStore>();
        var found = new List<AdminSession>();
        foreach (var id in await valkey.SetMembersAsync("ba:sub:" + user.Id))
        {
            if (await store.GetAsync(id.ToString(), default) is { } s) found.Add(s);
        }
        return found;
    }

    [Theory]
    [InlineData("user.disabled", """{"reason":"admin_action"}""")]
    [InlineData("user.deleted", """{"restoreUntil":"2027-01-25T00:00:00Z","permanent":false}""")]
    [InlineData("user.sessions_revoked", """{"reason":"admin_action","sessionIds":null}""")]
    [InlineData("user.credentials_changed", """{"kind":"password"}""")]
    public async Task An_event_that_ends_a_persons_sessions_ends_them_all_in_BlueAdmin(string type, string payload)
    {
        var user = NewAdmin();
        using var laptop = await fx.SignInAsync(user);
        using var phone = await fx.SignInAsync(user);
        using var colleague = await fx.SignInAsync(fx.GlobalAdmin);
        (await SignedInAsync(laptop)).Should().BeTrue();

        await DeliverAsync(type, user, JsonSerializer.Deserialize<JsonElement>(payload));

        (await SessionsAsync(user)).Should().BeEmpty();
        (await SignedInAsync(laptop)).Should().BeFalse();
        (await SignedInAsync(phone)).Should().BeFalse();
        (await SignedInAsync(colleague)).Should().BeTrue();
    }

    [Theory]
    [InlineData("mfa_added")]
    [InlineData("app_password_revoked")]
    public async Task Other_credential_changes_leave_the_session_alone(string kind)
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        await DeliverAsync("user.credentials_changed", user, new { kind });
        (await SignedInAsync(browser)).Should().BeTrue();
    }

    [Fact]
    public async Task Ending_one_BlueID_session_ends_only_that_one()
    {
        var user = NewAdmin();
        using var lost = await fx.SignInAsync(user);
        var lostSid = (await SessionsAsync(user)).Single().BlueIdSid!;
        using var kept = await fx.SignInAsync(user);

        // "Sign out this device" in the person's own account page (contract 7.2, 7.5).
        await DeliverAsync("user.sessions_revoked", user, new { reason = "user_action", sessionIds = new[] { lostSid } });

        (await SignedInAsync(lost)).Should().BeFalse();
        (await SignedInAsync(kept)).Should().BeTrue();
    }

    [Fact]
    public async Task A_sign_in_made_after_the_event_happened_stays()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        // The password was changed at BlueID a moment before this sign-in; the event arrives after it (contract 7.5: iat ≤ toe).
        await DeliverAsync("user.credentials_changed", user, new { kind = "password" }, DateTimeOffset.UtcNow.AddSeconds(-30));
        (await SignedInAsync(browser)).Should().BeTrue();
    }

    [Theory]
    [InlineData("tenant.suspended", """{"reason":"unpaid"}""")]
    [InlineData("tenant.deleted", """{"deletedAt":"2026-12-26T00:00:00Z"}""")]
    public async Task A_suspended_or_deleted_organization_is_shut_out_until_resumed(string type, string payload)
    {
        var tenant = "tenant-ev" + Guid.NewGuid().ToString("N")[..8];
        fx.BlueId.Data.AddTenant(tenant, "Events", tenant + ".test");
        var user = NewAdmin(tenant, tenant + ".test");
        using var browser = await fx.SignInAsync(user);
        using var other = await fx.SignInAsync(fx.GlobalAdmin);
        using (var push = new FakePushBrowser())
        {
            (await browser.SendAsync(HttpMethod.Post, "/api/notifications/push", push.Subscription)).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await DeliverAsync(fx.BlueId.SecurityEvent(type, "tenant", tenant, tenant, JsonSerializer.Deserialize<JsonElement>(payload), Audience));

        (await SignedInAsync(browser)).Should().BeFalse();
        (await SignedInAsync(other)).Should().BeTrue();
        using (var scope = fx.App.Services.CreateScope())
        {
            (await scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().PushSubscriptions.CountAsync(p => p.UserSub == user.Id)).Should().Be(0);
        }

        if (type != "tenant.suspended") return;
        await DeliverAsync(fx.BlueId.SecurityEvent("tenant.resumed", "tenant", tenant, tenant, new { }, Audience));
        using var back = await fx.SignInAsync(user);
        (await SignedInAsync(back)).Should().BeTrue();
    }

    [Fact]
    public async Task An_event_signed_by_someone_else_or_for_someone_else_is_refused_and_does_nothing()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        using var stranger = RSA.Create(2048);
        string Set(string audience = Audience, RSA? key = null, string? issuer = null, string type = "secevent+jwt") =>
            fx.BlueId.SecurityEvent("user.disabled", "user", user.Id, user.TenantId, new { reason = "admin_action" }, audience, seq: 1000, key: key, issuer: issuer, tokenType: type);
        async Task Refused(HttpResponseMessage r, string err)
        {
            r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            JsonSerializer.Deserialize<JsonElement>(await r.Content.ReadAsStringAsync()).GetProperty("err").GetString().Should().Be(err);
        }

        await Refused(await PostAsync(Set(key: stranger)), "invalid_key");
        await Refused(await PostAsync(Set(audience: "https://api.mail.blue.test")), "invalid_audience");
        await Refused(await PostAsync(Set(issuer: "https://elsewhere.test/")), "invalid_issuer");
        await Refused(await PostAsync(Set(type: "at+jwt")), "invalid_request");
        await Refused(await PostAsync("not a token"), "invalid_request");
        await Refused(await PostAsync(Set(), "application/json"), "invalid_request");

        (await SignedInAsync(browser)).Should().BeTrue();
    }

    [Fact]
    public async Task An_event_delivered_again_or_out_of_date_is_accepted_without_acting_twice()
    {
        var user = NewAdmin();
        var set = fx.BlueId.SecurityEvent("user.sessions_revoked", "user", user.Id, user.TenantId, new { reason = "admin_action", sessionIds = (string[]?)null }, Audience,
            DateTimeOffset.UtcNow.AddMinutes(5), seq: 7);
        using (var first = await fx.SignInAsync(user))
        {
            await DeliverAsync(set);
            (await SessionsAsync(user)).Should().BeEmpty();
        }

        // A session put in the store by hand: signing in would be refused, the event being "in the future" so that only the
        // sequence and the identifier can stop it from acting again.
        var store = fx.Service<IAdminSessionStore>();
        var session = new AdminSession { Id = Guid.NewGuid().ToString("N"), Sub = user.Id, TenantId = user.TenantId, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow };
        await store.SaveAsync(session, default);
        await DeliverAsync(set);
        await DeliverAsync(fx.BlueId.SecurityEvent("user.disabled", "user", user.Id, user.TenantId, new { reason = "admin_action" }, Audience, DateTimeOffset.UtcNow.AddMinutes(5), seq: 6));
        (await store.GetAsync(session.Id, default)).Should().NotBeNull();

        await DeliverAsync(fx.BlueId.SecurityEvent("user.disabled", "user", user.Id, user.TenantId, new { reason = "admin_action" }, Audience, DateTimeOffset.UtcNow.AddMinutes(5), seq: 8));
        (await store.GetAsync(session.Id, default)).Should().BeNull();
    }

    [Fact]
    public async Task Admin_roles_that_change_hold_at_once_without_signing_in_again()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        async Task<HttpStatusCode> StatusAsync(string path) => (await browser.GetAsync(path)).StatusCode;
        async Task<DigestPrefs> PrefsAsync()
        {
            using var scope = fx.App.Services.CreateScope();
            return await scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().DigestPrefs.AsNoTracking().SingleAsync(p => p.UserSub == user.Id);
        }
        // As at BlueID: new tokens carry what the event says.
        async Task ChangeRolesAsync(params string[] roles)
        {
            user.AdminRoles.Clear();
            user.AdminRoles.AddRange(roles);
            await DeliverAsync("user.admin_roles_changed", user, new { adminRoles = roles });
        }
        (await browser.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Weekly", incidentEmails = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.OK);
        (await SessionsAsync(user)).Single().Tokens.Should().NotBeEmpty();

        await ChangeRolesAsync("REPORTS_READER");
        (await SessionsAsync(user)).Single().Tokens.Should().BeEmpty("the tokens carry the old roles");
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.Forbidden);
        (await StatusAsync("/api/messages")).Should().Be(HttpStatusCode.Forbidden);
        (await StatusAsync("/api/reports")).Should().Be(HttpStatusCode.OK);
        var prefs = await PrefsAsync();
        (prefs.MessagesPaused, prefs.HealthPaused, prefs.Frequency).Should().Be((true, false, DigestFrequency.Weekly), "what was chosen stays for when the role comes back");

        await ChangeRolesAsync();
        (await StatusAsync("/api/reports")).Should().Be(HttpStatusCode.Forbidden);
        (await PrefsAsync()).HealthPaused.Should().BeTrue();

        await ChangeRolesAsync(Everything);
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.OK);
        prefs = await PrefsAsync();
        (prefs.MessagesPaused, prefs.HealthPaused).Should().Be((false, false));
    }

    [Fact]
    public async Task A_role_taken_away_counts_from_the_next_token_when_its_event_never_comes()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        async Task<HttpStatusCode> StatusAsync(string path) => (await browser.GetAsync(path)).StatusCode;
        // As when the tokens of the session have run out (15 minutes at BlueID).
        async Task RunOutAsync()
        {
            var store = fx.Service<IAdminSessionStore>();
            await store.DropTokensAsync(user.Id, default);
        }
        (await browser.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Weekly", incidentEmails = true })).StatusCode.Should().Be(HttpStatusCode.OK);

        user.AdminRoles.Clear();
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.OK, "nothing told BlueAdmin yet");
        await RunOutAsync();
        await StatusAsync("/api/groups");
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.Forbidden);
        using (var scope = fx.App.Services.CreateScope())
        {
            var prefs = await scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().DigestPrefs.AsNoTracking().SingleAsync(p => p.UserSub == user.Id);
            (prefs.MessagesPaused, prefs.HealthPaused).Should().Be((true, true));
        }

        // Given back, with the event this time.
        user.AdminRoles.AddRange(Everything);
        await DeliverAsync("user.admin_roles_changed", user, new { adminRoles = Everything });
        (await StatusAsync("/api/groups")).Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Marking_the_time_of_a_session_does_not_write_over_a_refresh_going_on()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        var store = fx.Service<IAdminSessionStore>();
        var session = (await SessionsAsync(user)).Single();
        session.LastSeenAt = DateTimeOffset.UtcNow.AddMinutes(-2);
        await store.SaveAsync(session, default);

        await using (await store.LockAsync(session.Id, TimeSpan.FromSeconds(5), default))
        {
            (await SignedInAsync(browser)).Should().BeTrue("the time is marked later, the request is not held up");
            (await store.GetAsync(session.Id, default))!.LastSeenAt.Should().Be(session.LastSeenAt);
        }

        (await SignedInAsync(browser)).Should().BeTrue();
        (await store.GetAsync(session.Id, default))!.LastSeenAt.Should().BeAfter(session.LastSeenAt.AddMinutes(1));
    }

    [Fact]
    public async Task A_role_change_from_before_the_sign_in_does_not_replace_newer_roles()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        await DeliverAsync("user.admin_roles_changed", user, new { adminRoles = Array.Empty<string>() }, DateTimeOffset.UtcNow.AddSeconds(-30));
        (await browser.GetAsync("/api/groups")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Events_BlueAdmin_does_not_know_or_need_are_accepted_and_change_nothing()
    {
        var user = NewAdmin();
        using var browser = await fx.SignInAsync(user);
        await DeliverAsync("user.brand_new_thing", user, new { anything = 1 });
        await DeliverAsync("user.updated", user, new { changed = new[] { "displayName" } });
        await DeliverAsync("user.license_changed", user, new { added = new[] { "mail.standard" }, removed = Array.Empty<string>() });
        await DeliverAsync(fx.BlueId.SecurityEvent("group.membership_changed", "group", Guid.NewGuid().ToString(), user.TenantId,
            new { added = new[] { new { type = "user", id = user.Id } }, removed = Array.Empty<object>() }, Audience));
        (await SignedInAsync(browser)).Should().BeTrue();
    }
}
