using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase7ReportsHomeSearchTests(BlueAdminFixture fx)
{
    private async Task SetConcealAsync(AdminBrowser admin, bool conceal) =>
        (await admin.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = conceal })).StatusCode.Should().Be(HttpStatusCode.OK);

    [Fact]
    public async Task Usage_of_one_person_shows_their_row_of_each_product_unless_names_are_concealed()
    {
        // docs/11 M-268: the "Usage" tab of a person reads each product's PER_USER reports for that person's row.
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        // A mail admin of its own (reads the MAIL reports): product report catalogs are cached per admin for 10 minutes, and the next test needs a fresh one for the global admin.
        using var r = await fx.SignInAsync(fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "usage-reader" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Usage Reader", "MAIL_ADMIN"));
        var person = fx.UserAdmin;
        await SetConcealAsync(a, true);
        var hidden = await r.GetJsonAsync<JsonElement>($"/api/users/{person.Id}/usage?period=D30");
        hidden.GetProperty("concealed").GetBoolean().Should().BeTrue();
        hidden.GetProperty("products").GetArrayLength().Should().Be(0, "a per-person view would undo the pseudonyms");
        await SetConcealAsync(a, false);
        try
        {
            (await r.GetAsync($"/api/users/{person.Id}/usage?period=D365")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await r.GetJsonAsync<JsonElement>($"/api/users/{person.Id}/usage?period=D30");
            d.GetProperty("concealed").GetBoolean().Should().BeFalse();
            var mail = d.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL");
            var usage = mail.GetProperty("reports").GetProperty("value").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "usage");
            usage.GetProperty("columns").EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().Equal("bytes");
            usage.GetProperty("row").GetProperty("bytes").GetInt64().Should().Be(1024L * 1024 * person.Upn.Length);
            mail.GetProperty("reports").GetProperty("value").EnumerateArray().Should().NotContain(r => r.GetProperty("name").GetString() == "activeUsers", "daily reports are not per person");
            var nobody = await r.GetJsonAsync<JsonElement>("/api/users/no-such-person/usage?period=D7");
            nobody.GetProperty("products").EnumerateArray().First(p => p.GetProperty("product").GetString() == "MAIL")
                .GetProperty("reports").GetProperty("value")[0].GetProperty("row").ValueKind.Should().Be(JsonValueKind.Null);
        }
        finally
        {
            await SetConcealAsync(a, true);
        }
    }

    [Fact]
    public async Task A_home_layout_saved_before_the_data_location_card_still_shows_it()
    {
        // docs/11 M-011: new cards join a saved layout at the end, visible.
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        var saved = await a.SendAsync(HttpMethod.Put, "/api/me/prefs", new { homeLayout = new[] { new { key = "health", visible = true }, new { key = "users", visible = false } } });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        var layout = (await a.GetJsonAsync<JsonElement>("/api/me")).GetProperty("prefs").GetProperty("homeLayout").EnumerateArray()
            .Select(c => (c.GetProperty("key").GetString(), c.GetProperty("visible").GetBoolean())).ToList();
        layout.Take(2).Should().Equal(("health", true), ("users", false));
        layout.Should().Contain(("dataLocation", true));
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        (await g.GetJsonAsync<JsonElement>("/api/settings/profile")).GetProperty("tenant").GetProperty("value").GetProperty("dataRegion").GetString().Should().Be("VN");
    }

    [Fact]
    public async Task Text_of_a_product_follows_the_admins_language_at_once()
    {
        // The catalog is kept for ten minutes: it must not come back in the language chosen before.
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<string?> TitleAsync(string locale)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/reports");
            request.Headers.Add("X-BA-Locale", locale);
            using var response = await admin.Client.SendAsync(request);
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var mail = doc.RootElement.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL");
            return mail.GetProperty("reports").GetProperty("value").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "usage").GetProperty("title").GetString();
        }
        (await TitleAsync("en")).Should().Be("Usage per user");
        (await TitleAsync("vi")).Should().Be("Mức dùng theo người");
        (await TitleAsync("en")).Should().Be("Usage per user");
    }

    [Fact]
    public async Task Report_catalog_lists_every_product_and_one_broken_product_only_loses_its_entry()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Drive.Mode = FakeProductMode.Broken;
        try
        {
            var catalog = await admin.GetJsonAsync<JsonElement>("/api/reports");
            var products = catalog.GetProperty("products").EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!);
            products["MAIL"].GetProperty("reports").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("name").GetString()).Should().Contain("activeUsers");
            products["DRIVE"].GetProperty("reports").GetProperty("ok").GetBoolean().Should().BeFalse();
            // BlueID's sign-in activity is a report source first in the list (contract 1.23, B-13).
            catalog.GetProperty("products")[0].GetProperty("product").GetString().Should().Be("ID");
            products["ID"].GetProperty("reports").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("name").GetString())
                .Should().Equal("signIns", "failedSignIns", "inactiveUsers", "mfaCoverage", "authMethods", "appUsage");

            var active = await admin.GetJsonAsync<JsonElement>("/api/reports/active-users?period=D7");
            active.GetProperty("dates").GetArrayLength().Should().Be(7);
            var series = active.GetProperty("series").EnumerateArray().ToDictionary(s => s.GetProperty("product").GetString()!);
            series["MAIL"].GetProperty("values").GetProperty("value").EnumerateArray().Should().OnlyContain(v => v.ValueKind == JsonValueKind.Number);
            series["DRIVE"].GetProperty("values").GetProperty("ok").GetBoolean().Should().BeFalse();
        }
        finally
        {
            fx.Drive.Mode = FakeProductMode.Normal;
        }
        (await admin.GetAsync("/api/reports/active-users?period=D2")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetAsync("/api/reports/NOPE/activeUsers")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task BlueID_sign_in_activity_reports_come_from_its_admin_api_and_conceal_names()
    {
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "signin" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Sign In Person");
        var now = DateTimeOffset.UtcNow;
        fx.BlueId.Data.AddSignIn(person, now.AddHours(-3));
        fx.BlueId.Data.AddSignIn(person, now.AddHours(-2), "FAILURE", "invalid_password");
        fx.BlueId.Data.AddSignIn(person, now.AddHours(-1), "FAILURE", "invalid_password");
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        await SetConcealAsync(admin, false);
        try
        {
            var log = await admin.GetJsonAsync<JsonElement>("/api/reports/ID/signIns?period=D7");
            var rows = log.GetProperty("data").GetProperty("rows").EnumerateArray().Where(r => r.GetProperty("user").GetProperty("userPrincipalName").GetString() == person.Upn).ToList();
            rows.Should().HaveCount(3);
            rows.Select(r => r.GetProperty("result").GetString()).Should().Equal("FAILURE", "FAILURE", "SUCCESS");
            var failed = await admin.GetJsonAsync<JsonElement>("/api/reports/ID/failedSignIns?period=D7");
            failed.GetProperty("data").GetProperty("rows").EnumerateArray()
                .Single(r => r.GetProperty("user").GetProperty("userPrincipalName").GetString() == person.Upn).GetProperty("failures").GetInt32().Should().Be(2);
            var mfa = await admin.GetJsonAsync<JsonElement>("/api/reports/ID/mfaCoverage?period=D30");
            mfa.GetProperty("data").GetProperty("rows")[0].GetProperty("members").GetInt32().Should().BeGreaterThan(0);
            (await admin.GetAsync("/api/reports/ID/signIns?period=D180")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the sign-in log goes back 30 days");
            var detail = await admin.GetJsonAsync<JsonElement>($"/api/users/{person.Id}");
            detail.GetProperty("signIns").GetProperty("value").GetArrayLength().Should().Be(3, "the user panel lists the person's recent sign-ins");

            await SetConcealAsync(admin, true);
            var hidden = await admin.GetJsonAsync<JsonElement>("/api/reports/ID/failedSignIns?period=D7");
            hidden.GetProperty("concealed").GetBoolean().Should().BeTrue();
            hidden.GetProperty("data").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("user").GetProperty("userPrincipalName").GetString()).Should().NotContain(person.Upn);
            var csv = await (await admin.GetAsync("/api/reports/ID/signIns.csv?period=D7")).Content.ReadAsStringAsync();
            csv.Should().Contain("FAILURE").And.NotContain(person.Upn);
        }
        finally
        {
            await SetConcealAsync(admin, true);
        }
    }

    /// <summary>B-50 (contract 1.58): second steps in use and the applications people open; an older BlueID says what it waits for.</summary>
    [Fact]
    public async Task Sign_in_methods_and_application_usage_come_from_BlueID_or_say_they_wait()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var methods = (await admin.GetJsonAsync<JsonElement>("/api/reports/ID/authMethods?period=D30")).GetProperty("data").GetProperty("rows").EnumerateArray()
            .ToDictionary(r => r.GetProperty("method").GetString()!);
        methods["TOTP"].GetProperty("people").GetInt32().Should().Be(11);
        methods["TOTP"].GetProperty("share").GetDouble().Should().Be(55);
        methods["NONE"].GetProperty("people").GetInt32().Should().Be(4);
        methods["PHISHING_RESISTANT"].GetProperty("share").GetDouble().Should().Be(25);
        var apps = (await admin.GetJsonAsync<JsonElement>("/api/reports/ID/appUsage?period=D90")).GetProperty("data").GetProperty("rows").EnumerateArray().ToList();
        apps.Select(r => r.GetProperty("application").GetString()).Should().Equal("BlueMail", "Acme HR");
        apps[1].GetProperty("lastUsedAt").ValueKind.Should().Be(JsonValueKind.Null, "nobody opened it");
        (await (await admin.GetAsync("/api/reports/ID/appUsage.csv?period=D7")).Content.ReadAsStringAsync()).Should().Contain("Acme HR");
        (await admin.GetAsync("/api/reports/ID/appUsage?period=D180")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "BlueID keeps the count for 90 days");

        fx.BlueId.Data.ReportsBefore158 = true;
        try
        {
            var old = await admin.GetAsync("/api/reports/ID/authMethods?period=D30");
            old.StatusCode.Should().Be(HttpStatusCode.NotImplemented);
            (await old.Content.ReadAsStringAsync()).Should().Contain("B-50");
        }
        finally
        {
            fx.BlueId.Data.ReportsBefore158 = false;
        }
    }

    [Fact]
    public async Task A_product_with_a_broken_report_loses_only_its_own_column_and_its_export_ends()
    {
        // Reports are kept per admin for some minutes: one of their own, so no other test sees the broken one.
        var tag = "broken" + Guid.NewGuid().ToString("N")[..6];
        using var admin = await fx.SignInAsync(fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", tag, "GLOBAL_ADMIN"));
        fx.Chat.ActiveUsersBroken = true;
        try
        {
            var merged = await admin.GetJsonAsync<JsonElement>("/api/reports/active-users?period=D7");
            var series = merged.GetProperty("series").EnumerateArray().ToDictionary(s => s.GetProperty("product").GetString()!);
            series["CHAT"].GetProperty("values").GetProperty("value").EnumerateArray().Should().OnlyContain(v => v.ValueKind == JsonValueKind.Null);
            series["MAIL"].GetProperty("values").GetProperty("value").EnumerateArray().Should().OnlyContain(v => v.ValueKind == JsonValueKind.Number);
            (await admin.GetAsync("/api/reports/CHAT/activeUsers.csv?period=D7")).StatusCode.Should().Be(HttpStatusCode.BadGateway);
        }
        finally
        {
            fx.Chat.ActiveUsersBroken = false;
        }
    }

    [Fact]
    public async Task Per_user_reports_conceal_names_by_org_setting_also_in_csv()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        await SetConcealAsync(admin, true);
        try
        {
            var hidden = await admin.GetJsonAsync<JsonElement>("/api/reports/MAIL/usage?period=D7");
            hidden.GetProperty("concealed").GetBoolean().Should().BeTrue();
            var cells = hidden.GetProperty("data").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("user").GetProperty("displayName").GetString()!).ToList();
            cells.Should().NotBeEmpty().And.OnlyContain(c => c.Length == 16 && !c.Contains('@'));
            var again = await admin.GetJsonAsync<JsonElement>("/api/reports/MAIL/usage?period=D7");
            again.GetProperty("data").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("user").GetProperty("displayName").GetString()!).Should().Equal(cells);

            var bytes = await (await admin.GetAsync("/api/reports/MAIL/usage.csv?period=D7")).Content.ReadAsByteArrayAsync();
            bytes.Take(3).Should().Equal(0xEF, 0xBB, 0xBF);
            var csv = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            csv.Should().StartWith("User,Storage").And.NotContain(fx.GlobalAdmin.Upn);

            await SetConcealAsync(admin, false);
            var shown = await admin.GetJsonAsync<JsonElement>("/api/reports/MAIL/usage?period=D7");
            shown.GetProperty("data").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("user").GetProperty("userPrincipalName").GetString()).Should().Contain(fx.GlobalAdmin.Upn);
            (await (await admin.GetAsync("/api/reports/MAIL/activeUsers.csv?period=D7")).Content.ReadAsStringAsync()).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(8);
        }
        finally
        {
            await SetConcealAsync(admin, true);
        }
    }

    [Fact]
    public async Task Reports_need_the_reports_permission()
    {
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/reports")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Home_merges_product_metrics_and_recommendations_with_links_to_own_pages()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Chat.Mode = FakeProductMode.Broken;
        JsonElement home;
        try
        {
            home = await admin.GetJsonAsync<JsonElement>("/api/home");
        }
        finally
        {
            fx.Chat.Mode = FakeProductMode.Normal;
        }
        var products = home.GetProperty("products").EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!);
        products["MAIL"].GetProperty("metrics").GetProperty("value")[0].GetProperty("key").GetString().Should().Be("accounts");
        products["CHAT"].GetProperty("metrics").GetProperty("ok").GetBoolean().Should().BeFalse();
        var rec = home.GetProperty("recommendations").EnumerateArray().First(r => r.GetProperty("product").GetString() == "MAIL");
        rec.GetProperty("path").GetString().Should().Be("/setup/domains/acme.test");
        rec.GetProperty("severity").GetString().Should().Be("WARNING");
        home.GetProperty("recommendations").EnumerateArray().Should().NotContain(r => r.GetProperty("product").GetString() == "CHAT");

        // BlueID's figures and the actions derived from them (GET /admin/v1/overview, contract 1.23, B-03).
        var idMetrics = products["ID"].GetProperty("metrics");
        idMetrics.GetProperty("ok").GetBoolean().Should().BeTrue();
        idMetrics.GetProperty("value").EnumerateArray().Select(m => m.GetProperty("key").GetString()).Should().Contain(["members", "mfaPercent", "failedSignInsLast7Days"]);
        home.GetProperty("blueIdRecommendations").GetProperty("ok").GetBoolean().Should().BeTrue();
        var mfa = home.GetProperty("recommendations").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "mfaCoverage");
        mfa.GetProperty("product").GetString().Should().Be("ID");
        mfa.GetProperty("titleKey").GetString().Should().Be("home.id.action.mfaCoverage.title");
        mfa.GetProperty("path").GetString().Should().Be("/settings/security");

        var id = rec.GetProperty("id").GetString()!;
        var me = await admin.GetJsonAsync<JsonElement>("/api/me");
        var prefs = me.GetProperty("prefs");
        var saved = await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { dismissedActions = new[] { id } });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        var after = await admin.GetJsonAsync<JsonElement>("/api/home");
        after.GetProperty("recommendations").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id).GetProperty("dismissed").GetBoolean().Should().BeTrue();
        await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { dismissedActions = prefs.GetProperty("dismissedActions") });
    }

    /// <summary>A-051: favorite setup steps are the admin's own, kept without duplicates, and bounded.</summary>
    [Fact]
    public async Task Favorite_setup_steps_are_saved_per_admin()
    {
        using var admin = await fx.SignInAsync(fx.UserAdmin);
        try
        {
            var saved = await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { favoriteSetupSteps = new[] { "domain", "users", "domain" } });
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            var me = await admin.GetJsonAsync<JsonElement>("/api/me");
            me.GetProperty("prefs").GetProperty("favoriteSetupSteps").EnumerateArray().Select(e => e.GetString()).Should().Equal("domain", "users");
            using var other = await fx.SignInAsync(fx.GlobalAdmin);
            (await other.GetJsonAsync<JsonElement>("/api/me")).GetProperty("prefs").GetProperty("favoriteSetupSteps").EnumerateArray()
                .Select(e => e.GetString()).Should().NotContain("users", "favorites belong to the admin who chose them");
            var tooMany = await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { favoriteSetupSteps = Enumerable.Range(0, 51).Select(i => "s" + i).ToArray() });
            tooMany.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await tooMany.Content.ReadAsStringAsync()).Should().Contain("favorites_invalid");
        }
        finally
        {
            await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { favoriteSetupSteps = Array.Empty<string>() });
        }
    }

    [Fact]
    public async Task Search_finds_users_and_groups_only_where_the_admin_may_read()
    {
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Searchable " + Guid.NewGuid().ToString("N")[..6]);
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var hits = await admin.GetJsonAsync<JsonElement>("/api/search?q=" + Uri.EscapeDataString(fx.UserAdmin.DisplayName[..4]));
        hits.GetProperty("users").GetProperty("value").EnumerateArray().Select(h => h.GetProperty("path").GetString()).Should().Contain("/users/" + fx.UserAdmin.Id);
        var g = await admin.GetJsonAsync<JsonElement>("/api/search?q=" + Uri.EscapeDataString(group.DisplayName));
        g.GetProperty("groups").GetProperty("value").EnumerateArray().Select(h => h.GetProperty("id").GetString()).Should().Contain(group.Id);

        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        var limited = await billing.GetJsonAsync<JsonElement>("/api/search?q=" + Uri.EscapeDataString(group.DisplayName));
        limited.GetProperty("groups").ValueKind.Should().Be(JsonValueKind.Null);

        using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
        var foreign = await other.GetJsonAsync<JsonElement>("/api/search?q=" + Uri.EscapeDataString(group.DisplayName));
        foreign.GetProperty("groups").GetProperty("value").GetArrayLength().Should().Be(0);
        (await admin.GetJsonAsync<JsonElement>("/api/search?q=a")).GetProperty("users").ValueKind.Should().Be(JsonValueKind.Null);

        // docs/11 M-013: domains of the organization and help articles (message center posts).
        var d = await admin.GetJsonAsync<JsonElement>("/api/search?q=acme.te");
        d.GetProperty("domains").GetProperty("value").EnumerateArray().Select(h => h.GetProperty("path").GetString()).Should().Contain("/setup/domains/acme.test");
        limited = await billing.GetJsonAsync<JsonElement>("/api/search?q=acme.te");
        limited.GetProperty("domains").ValueKind.Should().Be(JsonValueKind.Null);
        using var op = await fx.SignInAsync(fx.Operator);
        var word = "Zebrafind" + Guid.NewGuid().ToString("N")[..6];
        var post = await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new
        {
            title = new Dictionary<string, string> { ["en"] = word + " how to" }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed",
        });
        post.StatusCode.Should().Be(HttpStatusCode.OK);
        var art = await admin.GetJsonAsync<JsonElement>("/api/search?q=" + word);
        art.GetProperty("articles").EnumerateArray().Select(h => h.GetProperty("title").GetString()).Should().Contain(word + " how to");
    }
}
