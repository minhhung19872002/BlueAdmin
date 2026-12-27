using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Collaboration groups (docs/11 M-104, M-119, M-131, M-260; BlueID contract 1.84, admin contract 5.4 and 10.6).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11CollaborationGroupsTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task A_collaboration_group_takes_guests_when_allowed_and_shows_what_the_products_opened()
    {
        var tag = "team" + Guid.NewGuid().ToString("N")[..6];
        var guest = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + ".guest@partner.example", "Guest " + tag);
        guest.AccountType = "GUEST";
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        object Body(string type, bool? guests) => new { displayName = "Team " + tag, type, membership = "ASSIGNED", mailLocalPart = tag, domain = "acme.test", allowGuests = guests };

        (await Error(await a.SendAsync(HttpMethod.Post, "/api/groups", Body("DISTRIBUTION", true)))).Should().Contain("group_guest_setting_not_allowed");
        fx.BlueId.NoCollaborationGroups = true;
        try
        {
            var old = await a.SendAsync(HttpMethod.Post, "/api/groups", Body("COLLABORATION", null));
            old.StatusCode.Should().Be(HttpStatusCode.NotImplemented, "a BlueID before contract 1.84 has no such group");
            (await Error(old)).Should().Contain("awaiting_blueid");
        }
        finally
        {
            fx.BlueId.NoCollaborationGroups = false;
        }

        var created = await a.SendAsync(HttpMethod.Post, "/api/groups", Body("COLLABORATION", null));
        created.StatusCode.Should().Be(HttpStatusCode.OK);
        var group = await Json(created);
        group.GetProperty("allowGuests").GetBoolean().Should().BeFalse("guests are off unless chosen");
        var id = group.GetProperty("id").GetString()!;
        try
        {
            (await a.GetJsonAsync<JsonElement>("/api/groups?type=COLLABORATION&search=" + "Team%20" + tag)).GetProperty("groups").GetProperty("value").GetArrayLength().Should().Be(1);
            var refused = await a.SendAsync(HttpMethod.Post, $"/api/groups/{id}/members", new { type = "user", id = guest.Id });
            refused.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await Error(refused)).Should().Contain("group_guests_not_allowed");
            (await Error(await a.SendAsync(HttpMethod.Post, $"/api/groups/{id}/members", new { type = "group", id = Guid.NewGuid().ToString() }))).Should().Contain("group_nesting_not_allowed");
            (await a.SendAsync(HttpMethod.Patch, "/api/groups/" + id, new { allowGuests = true })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await a.SendAsync(HttpMethod.Post, $"/api/groups/{id}/members", new { type = "user", id = guest.Id })).IsSuccessStatusCode.Should().BeTrue();
            (await fx.AuditRowsAsync("group.update", id)).Should().Contain("allowGuests");

            fx.Mail.MailGroups[id] = new FakeProduct.FakeMailGroup { CopyToMembers = false };
            fx.Mail.GroupParts[id] = ("PROVISIONED", "https://mail.acme.test/shared/" + tag, []);
            fx.Chat.GroupParts[id] = ("PENDING", "javascript:alert(1)", []);
            var parts = (await a.GetJsonAsync<JsonElement>($"/api/groups/{id}/parts")).EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!, p => p.GetProperty("part"));
            parts["MAIL"].GetProperty("value").GetProperty("url").GetString().Should().Be("https://mail.acme.test/shared/" + tag);
            parts["CHAT"].GetProperty("value").GetProperty("state").GetString().Should().Be("PENDING");
            parts["CHAT"].GetProperty("value").GetProperty("url").ValueKind.Should().Be(JsonValueKind.Null, "only web addresses become links");
            parts["DRIVE"].GetProperty("state").GetString().Should().Be("NotFound", "BlueDrive has not opened its part");

            var mail = (await a.GetJsonAsync<JsonElement>($"/api/groups/{id}/mail")).GetProperty("value");
            var copied = await a.SendAsync(HttpMethod.Patch, $"/api/groups/{id}/mail", new { copyToMembers = true }, mail.GetProperty("etag").GetString());
            (await Json(copied)).GetProperty("copyToMembers").GetBoolean().Should().BeTrue();
            (await fx.AuditRowsAsync("group.mail.update", id)).Should().Contain("copyToMembers");
        }
        finally
        {
            Forget(id);
        }
    }

    [Fact]
    public async Task The_organization_keeps_guests_out_of_every_collaboration_group()
    {
        // docs/11 M-131, contract 1.89 (B-61).
        const string Url = "/api/settings/security/blueid/collaboration-groups";
        var tag = "org" + Guid.NewGuid().ToString("N")[..6];
        var guest = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + ".guest@partner.example", "Guest " + tag);
        guest.AccountType = "GUEST";
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Org " + tag, "COLLABORATION");
        group.AllowGuests = true;
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<JsonElement> SettingAsync() => (await a.GetJsonAsync<JsonElement>("/api/settings/security")).GetProperty("collaborationGroups");
        async Task<bool?> AccessAsync() => (await a.GetJsonAsync<JsonElement>("/api/groups/" + group.Id)).GetProperty("group").GetProperty("guestAccess").GetBoolean();
        fx.BlueId.NoCollaborationGroups = true;
        try
        {
            (await SettingAsync()).GetProperty("request").GetString().Should().Be("B-61", "a BlueID before contract 1.89 does not have it");
        }
        finally
        {
            fx.BlueId.NoCollaborationGroups = false;
        }

        try
        {
            (await SettingAsync()).GetProperty("value").GetProperty("guestsMayAccess").GetBoolean().Should().BeTrue();
            (await AccessAsync()).Should().BeTrue();
            (await a.SendAsync(HttpMethod.Put, Url, new { values = new { guestsMayAccess = false } })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await AccessAsync()).Should().BeFalse();
            (await Error(await a.SendAsync(HttpMethod.Post, $"/api/groups/{group.Id}/members", new { type = "user", id = guest.Id }))).Should().Contain("group_guests_not_allowed");
            (await fx.AuditCountAsync("policy.collaboration-groups.update", "collaboration-groups")).Should().BeGreaterThan(0);
            (await a.SendAsync(HttpMethod.Put, Url, new { values = new { guestsMayAccess = true } })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await a.SendAsync(HttpMethod.Post, $"/api/groups/{group.Id}/members", new { type = "user", id = guest.Id })).IsSuccessStatusCode.Should().BeTrue();
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/collaboration-groups", out _);
            foreach (var g in fx.BlueId.Data.Groups.Values) g.GuestAccess = true;
            Forget(group.Id);
        }
    }

    [Fact]
    public async Task Group_activity_joins_the_products_and_hides_names_when_the_organization_wants_it()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var busy = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Busy " + tag, "COLLABORATION");
        var quiet = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Quiet " + tag, "COLLABORATION");
        fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "List " + tag, "DISTRIBUTION");
        fx.Mail.GroupParts[busy.Id] = ("PROVISIONED", null, new() { ["mailReceived"] = 7, ["lastActivityDate"] = "2026-12-20" });
        fx.Mail.GroupParts[quiet.Id] = ("PROVISIONED", null, new() { ["mailReceived"] = 0, ["lastActivityDate"] = null });
        fx.Chat.GroupParts[busy.Id] = ("PROVISIONED", null, new() { ["channelMessages"] = 41, ["activeUsers"] = 3, ["lastActivityDate"] = "2026-12-24" });
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            (await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = false })).IsSuccessStatusCode.Should().BeTrue();
            (await a.GetAsync("/api/reports/group-activity?period=D8")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/group-activity?period=D90");
            var rows = d.GetProperty("groups").GetProperty("value").EnumerateArray().ToList();
            rows.Should().NotContain(r => r.GetProperty("displayName").GetString() == "List " + tag);
            var first = rows.Single(r => r.GetProperty("id").GetString() == busy.Id);
            first.GetProperty("lastActivity").GetString().Should().Be("2026-12-24", "the latest of the products");
            first.GetProperty("values").GetProperty("mailReceived").GetInt64().Should().Be(7);
            first.GetProperty("values").GetProperty("channelMessages").GetInt64().Should().Be(41);
            var second = rows.Single(r => r.GetProperty("id").GetString() == quiet.Id).GetProperty("values");
            second.GetProperty("mailReceived").GetInt64().Should().Be(0);
            second.TryGetProperty("channelMessages", out _).Should().BeFalse("BlueChat has nothing for that group: not the same as 0");
            d.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "DRIVE").GetProperty("data").GetProperty("code").GetString().Should().Be("report_not_found");

            var csv = await (await a.GetAsync("/api/reports/group-activity.csv?period=D90")).Content.ReadAsStringAsync();
            csv.Should().Contain("mailReceived,channelMessages,activeUsers").And.NotContain("storageUsed").And.Contain("Busy " + tag);

            (await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = true })).IsSuccessStatusCode.Should().BeTrue();
            var hidden = await (await a.GetAsync("/api/reports/group-activity?period=D90")).Content.ReadAsStringAsync();
            hidden.Should().NotContain("Busy " + tag).And.NotContain(busy.Id);
            (await (await a.GetAsync("/api/reports/MAIL/groupActivity?period=D90")).Content.ReadAsStringAsync()).Should().NotContain("Busy " + tag);
        }
        finally
        {
            await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = false });
            Forget(busy.Id);
            Forget(quiet.Id);
        }
    }

    private void Forget(string id)
    {
        fx.Mail.MailGroups.TryRemove(id, out _);
        foreach (var p in new[] { fx.Mail, fx.Chat, fx.Drive }) p.GroupParts.TryRemove(id, out _);
    }

    private static Task<string> Error(HttpResponseMessage r) => r.Content.ReadAsStringAsync();

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}
