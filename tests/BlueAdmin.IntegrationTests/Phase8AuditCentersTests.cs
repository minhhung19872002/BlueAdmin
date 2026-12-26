using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase8AuditCentersTests(BlueAdminFixture fx)
{
    private static string Iso(DateTimeOffset t) => Uri.EscapeDataString(t.UtcDateTime.ToString("O"));

    [Fact]
    public async Task Unified_audit_merges_sources_newest_first_and_pages_without_gaps_or_duplicates()
    {
        var tag = "unified" + Guid.NewGuid().ToString("N")[..6];
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 4; i++)
        {
            fx.Mail.AuditLog.Add(new FakeProduct.FakeAuditEntry($"m{tag}{i}", now.AddMinutes(-10 - i * 2), "mail.settings.update", tag));
            fx.Chat.AuditLog.Add(new FakeProduct.FakeAuditEntry($"c{tag}{i}", now.AddMinutes(-11 - i * 2), "chat.settings.update", tag));
        }
        // Two entries at exactly the same time across products: the cursor must not drop either.
        fx.Drive.AuditLog.Add(new FakeProduct.FakeAuditEntry($"d{tag}", now.AddMinutes(-10), "drive.settings.update", tag));
        // BlueID's own log (contract 1.23, B-13), one entry at the same time again.
        fx.BlueId.Data.AddAudit(BlueAdminFixture.TenantA, now.AddMinutes(-10), "user.password.reset", fx.GlobalAdmin, "user", tag);
        fx.BlueId.Data.AddAudit(BlueAdminFixture.TenantA, now.AddMinutes(-30), "policy.tokens.update", fx.GlobalAdmin, "policy", tag);
        fx.BlueId.Data.AddAudit(BlueAdminFixture.TenantB, now.AddMinutes(-12), "user.create", null, "user", tag);

        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var from = now.AddHours(-1);
        var to = now.AddMinutes(1);
        var ids = new List<string>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await admin.GetJsonAsync<JsonElement>($"/api/audit/search?from={Iso(from)}&to={Iso(to)}&q={tag}&top=3" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            var items = page.GetProperty("items").EnumerateArray().ToList();
            items.Select(i => i.GetProperty("occurredAt").GetDateTimeOffset()).Should().BeInDescendingOrder();
            ids.AddRange(items.Select(i => i.GetProperty("id").GetString()!));
            if (pages == 0)
            {
                var sources = page.GetProperty("sources").EnumerateArray().ToDictionary(s => s.GetProperty("service").GetString()!);
                sources["ID"].GetProperty("source").GetProperty("ok").GetBoolean().Should().BeTrue();
                sources["MAIL"].GetProperty("source").GetProperty("ok").GetBoolean().Should().BeTrue();
            }
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null && pages < 10);
        ids.Should().OnlyHaveUniqueItems().And.HaveCount(11, "9 product entries and BlueID's 2 of this tenant");
        ids.Should().Contain("DRIVE:d" + tag).And.Contain("MAIL:m" + tag + "0");
        ids.Count(i => i.StartsWith("ID:", StringComparison.Ordinal)).Should().Be(2);

        var csv = await (await admin.GetAsync($"/api/audit/search/export.csv?from={Iso(from)}&to={Iso(to)}&q={tag}&services=MAIL")).Content.ReadAsStringAsync();
        csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(5);
    }

    [Fact]
    public async Task A_single_source_pages_past_its_first_read_and_its_export_is_whole()
    {
        var tag = "single" + Guid.NewGuid().ToString("N")[..6];
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 1100; i++) fx.Mail.AuditLog.Add(new FakeProduct.FakeAuditEntry($"s{tag}{i}", now.AddMinutes(-10).AddSeconds(-i), "mail.settings.update", tag));
        try
        {
            using var admin = await fx.SignInAsync(fx.GlobalAdmin);
            var range = $"from={Iso(now.AddHours(-1))}&to={Iso(now.AddMinutes(1))}&q={tag}&services=MAIL";
            var first = await admin.GetJsonAsync<JsonElement>($"/api/audit/search?{range}&top=100");
            first.GetProperty("items").GetArrayLength().Should().Be(100);
            first.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.String, "the source has more than a page");

            var csv = await (await admin.GetAsync($"/api/audit/search/export.csv?{range}")).Content.ReadAsStringAsync();
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Should().HaveCount(1100).And.OnlyHaveUniqueItems();
        }
        finally
        {
            fx.Mail.AuditLog.RemoveAll(a => a.TargetName == tag);
        }
    }

    [Fact]
    public async Task BlueID_entries_that_do_not_match_the_text_do_not_hide_older_ones_that_do()
    {
        // BlueID has no text search (contract 1.23): BlueAdmin matches what it read, so it must go on reading past entries that do not match.
        var tag = "deep" + Guid.NewGuid().ToString("N")[..6];
        var now = DateTimeOffset.UtcNow;
        for (var i = 0; i < 20; i++) fx.BlueId.Data.AddAudit(BlueAdminFixture.TenantA, now.AddDays(-20).AddSeconds(-i), "user.update", fx.GlobalAdmin, "user", "other");
        fx.BlueId.Data.AddAudit(BlueAdminFixture.TenantA, now.AddDays(-20).AddMinutes(-5), "user.update", fx.GlobalAdmin, "user", tag);
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var found = new List<string?>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await admin.GetJsonAsync<JsonElement>($"/api/audit/search?from={Iso(now.AddDays(-21))}&to={Iso(now.AddDays(-19))}&q={tag}&services=ID&top=5"
                + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            found.AddRange(page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("targetId").GetString()));
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null && pages < 20);
        cursor.Should().BeNull("paging ends");
        found.Should().Equal(tag);
    }

    [Fact]
    public async Task Own_actions_are_in_the_search_and_a_broken_product_only_loses_its_part()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var marker = "audit-" + Guid.NewGuid().ToString("N")[..6];
        (await admin.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title = marker, description = "x", service = "OTHER", severity = "C", contact = new { name = "A", email = "a@acme.test" },
        })).StatusCode.Should().Be(HttpStatusCode.Created);

        fx.Mail.Mode = FakeProductMode.Broken;
        try
        {
            var r = await admin.GetJsonAsync<JsonElement>("/api/audit/search?action=support.create");
            r.GetProperty("items").EnumerateArray().Should().Contain(i => i.GetProperty("service").GetString() == "ADMIN" && i.GetProperty("targetName").GetString() == marker);
            var sources = r.GetProperty("sources").EnumerateArray().ToDictionary(s => s.GetProperty("service").GetString()!);
            sources["MAIL"].GetProperty("source").GetProperty("ok").GetBoolean().Should().BeFalse();
        }
        finally
        {
            fx.Mail.Mode = FakeProductMode.Normal;
        }
        (await admin.GetAsync($"/api/audit/search?from={Iso(DateTimeOffset.UtcNow.AddDays(-100))}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.GetAsync("/api/audit/search?cursor=@@")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/audit/search")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_centers_list_only_products_that_accept_the_admin()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var all = await admin.GetJsonAsync<JsonElement>("/api/admin-centers");
        all.EnumerateArray().Select(c => c.GetProperty("system").GetString()).Should().Contain(["MAIL", "CHAT", "DRIVE"]);
        var mail = all.EnumerateArray().First(c => c.GetProperty("system").GetString() == "MAIL");
        mail.GetProperty("links").GetArrayLength().Should().BeGreaterThan(0, mail.GetRawText());
        mail.GetProperty("links")[0].GetProperty("key").GetString().Should().Be("admin_center");

        // A user admin holds no product role: every product refuses (contract 2.3), so no product center is listed.
        using var userAdmin = await fx.SignInAsync(fx.UserAdmin);
        (await userAdmin.GetJsonAsync<JsonElement>("/api/admin-centers")).EnumerateArray().Select(c => c.GetProperty("system").GetString())
            .Should().NotContain(["MAIL", "CHAT", "DRIVE"]);

        var me = await admin.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("navigation").EnumerateArray().Select(n => n.GetProperty("key").GetString()).Should().Contain("recommendations");
    }

    [Fact]
    public async Task The_BlueSite_link_goes_to_the_address_of_the_admins_own_organization()
    {
        // BlueDrive says where each organization's BlueSite is (contract 12); links are kept per admin, so these two sign in for the first time.
        var tag = "site" + Guid.NewGuid().ToString("N")[..6];
        var ours = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Site " + tag, "GLOBAL_ADMIN");
        var theirs = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantB, tag + "@other.test", "Site " + tag, "GLOBAL_ADMIN");
        async Task<string?> LinkAsync(FakeUser user)
        {
            using var s = await fx.SignInAsync(user);
            var drive = (await s.GetJsonAsync<JsonElement>("/api/admin-centers")).EnumerateArray().Single(c => c.GetProperty("system").GetString() == "DRIVE");
            return drive.GetProperty("links").EnumerateArray().Single(l => l.GetProperty("key").GetString() == "site_admin").GetProperty("url").GetString();
        }
        fx.Drive.SiteAddress[BlueAdminFixture.TenantA] = "https://acme.bluesite.test";
        try
        {
            (await LinkAsync(ours)).Should().Be("https://acme.bluesite.test/sites");
            (await LinkAsync(theirs)).Should().Be(fx.Drive.BaseUrl + "/sites", "an organization without its own address keeps the shared one");
            fx.Drive.SiteAddress[BlueAdminFixture.TenantB] = "https://other.bluesite.test";
            var second = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantB, tag + "2@other.test", "Site2 " + tag, "GLOBAL_ADMIN");
            (await LinkAsync(second)).Should().Be("https://other.bluesite.test/sites");
        }
        finally
        {
            fx.Drive.SiteAddress.Clear();
        }
    }
}
