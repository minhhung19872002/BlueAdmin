using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase3GroupsRolesTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Groups_list_filters_by_type_at_BlueID_and_names_pending_requests()
    {
        var tag = Unique("Grp");
        var sec = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Security");
        var dist = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Distribution", "DISTRIBUTION");
        var dyn = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Dynamic", membership: "DYNAMIC");
        fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantB, tag + " Other tenant");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var all = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}");
        all.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().BeEquivalentTo([sec.Id, dist.Id, dyn.Id]);
        var onlyDist = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}&type=DISTRIBUTION");
        onlyDist.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(dist.Id);
        var onlyDyn = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}&type=DYNAMIC");
        onlyDyn.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(dyn.Id);
        all.GetProperty("capabilities").GetProperty("create").GetProperty("available").GetBoolean().Should().BeTrue("POST /admin/v1/groups (contract 1.23, B-14)");
        all.GetProperty("capabilities").GetProperty("restore").GetProperty("awaitingRequest").GetString().Should().Be("B-19");
        all.GetProperty("capabilities").GetProperty("members").GetProperty("available").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Groups_are_created_edited_given_owners_and_licences_and_deleted_through_BlueID_admin_api()
    {
        var name = Unique("Sales ");
        var owner = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("own") + "@acme.test", "Group Owner");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var bad = await b.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = name, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = "sales", domain = "unknown.test" });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(bad)).GetProperty("code").GetString().Should().Be("domain_not_verified");
        var local = Unique("sales");
        var created = await b.SendAsync(HttpMethod.Post, "/api/groups",
            new { displayName = name, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = local, domain = "acme.test", description = "Sales team", visibility = "PRIVATE" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var id = (await Json(created)).GetProperty("id").GetString()!;
        var g = fx.BlueId.Data.Groups[id];
        g.Mail.Should().Be(local + "@acme.test");
        g.Visibility.Should().Be("PRIVATE");

        (await b.SendAsync(HttpMethod.Patch, $"/api/groups/{id}", new { displayName = name + " EU", description = "" })).StatusCode.Should().Be(HttpStatusCode.OK);
        g.DisplayName.Should().Be(name + " EU");
        g.Description.Should().BeNull();
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/owners", new { userId = owner.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        g.Owners.Should().Equal(owner.Id);

        var assigned = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/licenses", new { sku = "mail.standard" });
        assigned.StatusCode.Should().Be(HttpStatusCode.OK, await assigned.Content.ReadAsStringAsync());
        (await Json(assigned)).EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.standard");
        var detail = await b.GetJsonAsync<JsonElement>($"/api/groups/{id}");
        detail.GetProperty("licenses").GetProperty("value").EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.standard");
        detail.GetProperty("owners").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("id").GetString()).Should().Equal(owner.Id);
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}/licenses/mail.standard")).StatusCode.Should().Be(HttpStatusCode.OK);
        g.Licenses.Should().BeEmpty();
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}/owners/{owner.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/groups/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.Data.Groups.Should().NotContainKey(id);

        foreach (var action in new[] { "group.update", "group.owner.add", "group.owner.remove", "group.license.assign", "group.license.remove", "group.delete" })
            (await fx.AuditCountAsync(action, id)).Should().Be(1, action);
        (await fx.AuditCountAsync("group.create", local + "@acme.test")).Should().Be(1);
    }

    [Fact]
    public async Task Members_are_added_and_removed_through_BlueID_and_audited()
    {
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Members"));
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("m") + "@acme.test", "Member");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = u.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var detail = await b.GetJsonAsync<JsonElement>($"/api/groups/{g.Id}");
        detail.GetProperty("members").GetProperty("value").EnumerateArray().Select(m => m.GetProperty("id").GetString()).Should().Equal(u.Id);

        var again = await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = u.Id });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(again)).GetProperty("code").GetString().Should().Be("member_exists");

        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{g.Id}/members/{u.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        g.Members.Should().BeEmpty();
    }

    [Fact]
    public async Task Dynamic_group_membership_cannot_be_edited()
    {
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Dyn"), membership: "DYNAMIC");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = fx.PlainUser.Id });
        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(r)).GetProperty("code").GetString().Should().Be("group_is_dynamic");
    }

    [Fact]
    public async Task Group_of_other_tenant_is_not_found_and_readers_cannot_write()
    {
        var other = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantB, Unique("Foreign"));
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await b.GetAsync($"/api/groups/{other.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var mine = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Mine"));
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{mine.Id}/members", new { type = "user", id = fx.PlainUser.Id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Resource_accounts_are_created_through_BlueID_admin_api()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var local = Unique("room");
        var r = await b.SendAsync(HttpMethod.Post, "/api/resources", new { kind = "ROOM", userNameLocalPart = local, domain = "acme.test", displayName = "Room 5", capacity = 12 });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        fx.BlueId.Data.Users.Values.Should().ContainSingle(u => u.Upn == local + "@acme.test" && u.AccountType == "RESOURCE" && u.ResourceKind == "ROOM");
        (await fx.AuditCountAsync("resource.create", local + "@acme.test")).Should().Be(1);
        var bad = await b.SendAsync(HttpMethod.Post, "/api/resources", new { kind = "ROOM", userNameLocalPart = "x", domain = "acme.test", displayName = "R", capacity = 0 });
        (await Json(bad)).GetProperty("code").GetString().Should().Be("capacity_invalid");
    }

    [Fact]
    public async Task Roles_page_lists_catalog_and_my_roles_and_waits_for_holders()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var roles = await b.GetJsonAsync<JsonElement>("/api/roles");
        roles.GetProperty("myRoles").EnumerateArray().Select(x => x.GetString()).Should().Equal("GLOBAL_ADMIN");
        var global = roles.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "GLOBAL_ADMIN");
        global.GetProperty("privileged").GetBoolean().Should().BeTrue();
        global.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Contain("UsersWrite");
        global.GetProperty("holders").GetProperty("request").GetString().Should().Be("B-10");
        roles.GetProperty("assign").GetProperty("awaitingRequest").GetString().Should().Be("B-10");

        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.GetAsync("/api/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
