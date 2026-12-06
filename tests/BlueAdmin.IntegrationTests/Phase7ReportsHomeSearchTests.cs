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
            catalog.GetProperty("signIns").GetProperty("request").GetString().Should().Be("B-13");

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

        var id = rec.GetProperty("id").GetString()!;
        var me = await admin.GetJsonAsync<JsonElement>("/api/me");
        var prefs = me.GetProperty("prefs");
        var saved = await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { dismissedActions = new[] { id } });
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        var after = await admin.GetJsonAsync<JsonElement>("/api/home");
        after.GetProperty("recommendations").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id).GetProperty("dismissed").GetBoolean().Should().BeTrue();
        await admin.SendAsync(HttpMethod.Put, "/api/me/prefs", new { dismissedActions = prefs.GetProperty("dismissedActions") });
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
    }
}
