using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Admins whose role covers only some organizational units (docs/11 M-146; BlueID contract 1.42, B-32).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11UnitAdminsTests(BlueAdminFixture fx)
{
    private sealed record Setup(FakeUser Admin, FakeUser Inside, FakeUser Below, FakeUser Outside, string Tag);

    private Setup Arrange(string role)
    {
        var tag = "ua" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var unit = new FakeOrgUnit { TenantId = BlueAdminFixture.TenantA, Name = "Sales " + tag };
        var child = new FakeOrgUnit { TenantId = BlueAdminFixture.TenantA, ParentId = unit.Id, Name = "Hanoi " + tag };
        data.OrgUnits[unit.Id] = unit;
        data.OrgUnits[child.Id] = child;
        FakeUser Add(string suffix, string? unitId)
        {
            var u = data.AddUser(BlueAdminFixture.TenantA, $"{tag}{suffix}@acme.test", $"{tag} {suffix}");
            u.OrgUnitId = unitId;
            return u;
        }
        var admin = Add("admin", null);
        admin.ScopedAdminRoles.Add((role, unit.Id));
        return new Setup(admin, Add("inside", unit.Id), Add("below", child.Id), Add("outside", null), tag);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task A_unit_user_admin_manages_only_the_people_of_the_unit_and_those_below()
    {
        var s = Arrange("USER_ADMIN");
        using var b = await fx.SignInAsync(s.Admin);
        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("isTenantAdmin").GetBoolean().Should().BeFalse();
        me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Equal(["SignedIn"], "a unit role gives nothing tenant-wide");
        me.GetProperty("units")[0].GetProperty("name").GetString().Should().Be("Sales " + s.Tag);
        me.GetProperty("units")[0].GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().BeEquivalentTo("UsersRead", "UsersWrite", "GroupsRead", "GroupsWrite");
        var nav = me.GetProperty("navigation").EnumerateArray().ToList();
        nav.Select(n => n.GetProperty("key").GetString()).Should().Equal("users", "teams");
        nav.SelectMany(n => n.GetProperty("children").EnumerateArray()).Select(c => c.GetProperty("key").GetString()).Should().Equal("users.active", "groups.active", "groups.deleted");

        var list = await b.GetJsonAsync<JsonElement>("/api/users?search=" + s.Tag);
        list.GetProperty("users").GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().BeEquivalentTo(s.Inside.Id, s.Below.Id);
        var search = await b.GetJsonAsync<JsonElement>("/api/search?q=" + s.Tag);
        search.GetProperty("users").GetProperty("value").GetArrayLength().Should().Be(2);
        search.GetProperty("groups").GetProperty("value").GetArrayLength().Should().Be(0);
        (await (await b.GetAsync("/api/users/export?search=" + s.Tag)).Content.ReadAsStringAsync()).Should().Contain(s.Below.Upn).And.NotContain(s.Outside.Upn);

        s.Inside.Photo = s.Outside.Photo = (BlueAdminFixture.Png, "image/png");
        (await b.GetAsync($"/api/users/{s.Inside.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await b.GetAsync($"/api/users/{s.Outside.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{s.Outside.Id}/photo")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Edit with the etag of the panel, a stale one refused, and a field cleared.
        s.Below.Department = "Old";
        var detail = await b.GetJsonAsync<JsonElement>("/api/users/" + s.Below.Id);
        detail.GetProperty("roles").GetProperty("ok").GetBoolean().Should().BeFalse("roles are a tenant-wide matter");
        var etag = detail.GetProperty("eTag").GetString()!;
        var edited = await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Below.Id, new { jobTitle = "Lead", department = (string?)null }, etag);
        edited.StatusCode.Should().Be(HttpStatusCode.OK, await edited.Content.ReadAsStringAsync());
        s.Below.JobTitle.Should().Be("Lead");
        s.Below.Department.Should().BeNull();
        (await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Below.Id, new { jobTitle = "Late" }, etag)).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        (await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Below.Id, new { orgUnitId = (string?)null }, (await Json(edited)).GetProperty("eTag").GetString())).StatusCode
            .Should().Be(HttpStatusCode.Forbidden, "moving people between units is tenant-wide");
        (await fx.AuditCountAsync("user.update", s.Below.Id)).Should().Be(1);

        (await b.SendAsync(HttpMethod.Post, $"/api/users/{s.Inside.Id}/block")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        s.Inside.AccountEnabled.Should().BeFalse();

        // Nobody outside the units, whatever the call.
        (await b.GetAsync("/api/users/" + s.Outside.Id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Outside.Id, new { jobTitle = "X" }, s.Outside.ETag)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{s.Outside.Id}/block")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{s.Outside.Id}/reset-password", new { mustChange = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Delete, "/api/users/" + s.Outside.Id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (s.Outside.AccountEnabled, s.Outside.DeletedAt, s.Outside.AdminSetPassword).Should().Be((true, null, null));

        // In bulk each person is checked on their own, in the background with the same scope.
        var op = await Json(await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "delete", userIds = new[] { s.Below.Id, s.Outside.Id } }));
        var opId = op.GetProperty("id").GetString();
        JsonElement state = default;
        for (var i = 0; i < 60; i++)
        {
            state = await b.GetJsonAsync<JsonElement>("/api/operations/" + opId);
            if (state.GetProperty("finishedAt").ValueKind != JsonValueKind.Null) break;
            await Task.Delay(250);
        }
        state.GetProperty("state").GetString().Should().Be("PartiallySucceeded");
        s.Below.DeletedAt.Should().NotBeNull();
        s.Outside.DeletedAt.Should().BeNull();

        // Everything that is not about the people of the units stays closed.
        foreach (var path in new[] { "/api/home", "/api/users/guests", "/api/users/deleted", "/api/users/templates", "/api/users/filters", "/api/groups/policy", "/api/groups/ownerless-policy", "/api/roles", "/api/org-units", "/api/domains", "/api/billing" })
        {
            (await b.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden, path);
        }
        (await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "assignLicense", sku = "mail.standard", userIds = new[] { s.Inside.Id } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_unit_user_admin_adds_people_to_their_units_only()
    {
        // BlueID contract 1.43 (B-35).
        var s = Arrange("USER_ADMIN");
        using var b = await fx.SignInAsync(s.Admin);
        (await b.GetJsonAsync<JsonElement>("/api/users/capabilities")).GetProperty("create").GetProperty("available").GetBoolean().Should().BeTrue();
        var units = await b.GetJsonAsync<JsonElement>("/api/users/units");
        units.GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().BeEquivalentTo(s.Inside.OrgUnitId, s.Below.OrgUnitId);

        var other = new FakeOrgUnit { TenantId = BlueAdminFixture.TenantA, Name = "Other " + s.Tag };
        fx.BlueId.Data.OrgUnits[other.Id] = other;
        async Task<(HttpStatusCode Status, JsonElement Body)> CreateAsync(string name, string? unit, string[]? licenses = null, string[]? roles = null)
        {
            var r = await b.SendAsync(HttpMethod.Post, "/api/users", new
            {
                userNameLocalPart = s.Tag + name, domain = "acme.test", displayName = "New " + name, orgUnitId = unit, licenses, roles, jobTitle = "Seller", office = "Hue",
                password = new { mode = "auto", forceChange = true },
            });
            return (r.StatusCode, await Json(r));
        }

        foreach (var unit in new[] { null, other.Id })
        {
            var refused = await CreateAsync("x", unit);
            refused.Status.Should().Be(HttpStatusCode.Forbidden);
            refused.Body.GetProperty("code").GetString().Should().Be("org_unit_outside_scope");
        }
        (await CreateAsync("x", s.Inside.OrgUnitId, licenses: ["mail.standard"])).Status.Should().Be(HttpStatusCode.Forbidden, "licenses are given for the whole organization");
        (await CreateAsync("x", s.Inside.OrgUnitId, roles: ["HELPDESK_ADMIN"])).Status.Should().Be(HttpStatusCode.Forbidden);
        fx.BlueId.Data.Users.Values.Should().NotContain(u => u.Upn == s.Tag + "x@acme.test");

        var made = await CreateAsync("n", s.Below.OrgUnitId);
        made.Status.Should().Be(HttpStatusCode.Created, made.Body.ToString());
        made.Body.GetProperty("password").GetString().Should().NotBeNullOrEmpty();
        made.Body.GetProperty("steps").EnumerateArray().Select(x => x.GetProperty("step").GetString() + x.GetProperty("state").GetString()).Should().Equal("accountOk", "profileOk", "passwordOk");
        var person = fx.BlueId.Data.Users.Values.Single(u => u.Upn == s.Tag + "n@acme.test");
        (person.OrgUnitId, person.JobTitle, person.Office).Should().Be((s.Below.OrgUnitId, "Seller", "Hue"));
        (await fx.AuditCountAsync("user.create", person.Upn)).Should().Be(1);
        person.AdminSetPassword.Should().Be(made.Body.GetProperty("password").GetString());
        var typed = await b.SendAsync(HttpMethod.Post, "/api/users", new
        {
            userNameLocalPart = s.Tag + "t", domain = "acme.test", displayName = "Typed", orgUnitId = s.Below.OrgUnitId, password = new { mode = "manual", value = "Quiet-Harbour-58", forceChange = false },
        });
        typed.StatusCode.Should().Be(HttpStatusCode.Created);
        fx.BlueId.Data.Users.Values.Single(u => u.Upn == s.Tag + "t@acme.test").AdminSetPassword.Should().Be("Quiet-Harbour-58");
        (await CreateAsync("n", s.Below.OrgUnitId)).Body.GetProperty("code").GetString().Should().Be("upn_taken");
    }

    [Theory]
    [InlineData("USER_ADMIN")]
    [InlineData("GROUPS_ADMIN")]
    public async Task A_unit_admin_manages_only_the_groups_of_the_unit(string role)
    {
        // docs/11 M-144 (BlueID contract 1.48, B-40).
        var s = Arrange(role);
        var data = fx.BlueId.Data;
        var ours = data.AddGroup(BlueAdminFixture.TenantA, s.Tag + " ours", "SECURITY", "ASSIGNED");
        var theirs = data.AddGroup(BlueAdminFixture.TenantA, s.Tag + " theirs", "SECURITY", "ASSIGNED");
        async Task<List<string?>> Seen(AdminBrowser x) => (await x.GetJsonAsync<JsonElement>("/api/groups?search=" + s.Tag)).GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).ToList();

        // The whole organization's admin puts a group in the unit.
        using var global = await fx.SignInAsync(fx.GlobalAdmin);
        var unitPath = "/api/org-units/" + s.Inside.OrgUnitId;
        (await global.SendAsync(HttpMethod.Post, unitPath + "/groups", new { add = new[] { ours.Id, theirs.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await global.SendAsync(HttpMethod.Post, unitPath + "/groups", new { remove = new[] { theirs.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (ours.OrgUnitId, theirs.OrgUnitId).Should().Be((s.Inside.OrgUnitId, null));
        (await global.GetJsonAsync<JsonElement>(unitPath)).GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(ours.Id);
        (await fx.AuditCountAsync("group.orgUnit.set", theirs.Id)).Should().Be(2);

        using var b = await fx.SignInAsync(s.Admin);
        (await Seen(b)).Should().Equal(ours.Id);
        var detail = await b.GetJsonAsync<JsonElement>("/api/groups/" + ours.Id);
        detail.GetProperty("orgUnitName").GetString().Should().Be("Sales " + s.Tag);
        detail.GetProperty("capabilities").GetProperty("edit").GetProperty("available").GetBoolean().Should().BeTrue();
        detail.GetProperty("capabilities").GetProperty("licenses").GetProperty("available").GetBoolean().Should().BeFalse();
        (await b.GetAsync("/api/groups/" + theirs.Id)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Patch, "/api/groups/" + theirs.Id, new { displayName = "X" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{ours.Id}/members", new { type = "user", id = s.Below.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{ours.Id}/members", new { type = "user", id = s.Outside.Id })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{ours.Id}/owners", new { userId = s.Outside.Id })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        ours.Members.Select(m => m.Id).Should().Equal(s.Below.Id);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{ours.Id}/licenses", new { sku = "mail.standard" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Post, unitPath + "/groups", new { add = new[] { theirs.Id } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await b.GetJsonAsync<JsonElement>("/api/groups/units")).GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().BeEquivalentTo(s.Inside.OrgUnitId, s.Below.OrgUnitId);
        data.HideUnitTree = true;
        try
        {
            (await b.GetJsonAsync<JsonElement>("/api/groups/units")).GetProperty("value").EnumerateArray().Select(u => u.GetProperty("name").GetString()).Should().Equal(["Sales " + s.Tag], "the role names its own unit");
            (await b.GetJsonAsync<JsonElement>("/api/groups/" + ours.Id)).GetProperty("orgUnitName").GetString().Should().Be("Sales " + s.Tag);
        }
        finally
        {
            data.HideUnitTree = false;
        }
        async Task<(HttpStatusCode Status, JsonElement Body)> CreateAsync(string? unit, string membership = "ASSIGNED")
        {
            var r = await b.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = s.Tag + " new", type = "SECURITY", membership, dynamicRule = membership == "DYNAMIC" ? "department eq \"Sales\"" : null, orgUnitId = unit });
            return (r.StatusCode, await Json(r));
        }
        (await CreateAsync(null)).Body.GetProperty("code").GetString().Should().Be("org_unit_outside_scope");
        (await CreateAsync(s.Below.OrgUnitId, "DYNAMIC")).Body.GetProperty("code").GetString().Should().Be("group_rule_tenant_wide");
        var made = await CreateAsync(s.Below.OrgUnitId);
        made.Status.Should().Be(HttpStatusCode.OK, made.Body.ToString());
        var id = made.Body.GetProperty("id").GetString()!;
        data.Groups[id].OrgUnitId.Should().Be(s.Below.OrgUnitId);

        (await b.SendAsync(HttpMethod.Delete, "/api/groups/" + id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.GetJsonAsync<JsonElement>("/api/groups/deleted")).GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(id);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/restore")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Seen(b)).Should().BeEquivalentTo(ours.Id, id);
    }

    [Fact]
    public async Task A_unit_helpdesk_admin_resets_passwords_but_does_not_edit_and_sees_only_their_own_operations()
    {
        var s = Arrange("HELPDESK_ADMIN");
        using var b = await fx.SignInAsync(s.Admin);
        var calls = fx.BlueId.AdminAccessCalls;
        var caps = await b.GetJsonAsync<JsonElement>("/api/users/capabilities");
        caps.GetProperty("resetPassword").GetProperty("available").GetBoolean().Should().BeTrue();
        caps.GetProperty("edit").GetProperty("available").GetBoolean().Should().BeFalse();
        var reset = await b.SendAsync(HttpMethod.Post, $"/api/users/{s.Inside.Id}/reset-password", new { mustChange = true });
        reset.StatusCode.Should().Be(HttpStatusCode.OK, await reset.Content.ReadAsStringAsync());
        s.Inside.AdminSetPassword.Should().NotBeNull();
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{s.Inside.Id}/block")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Delete, "/api/users/" + s.Inside.Id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (fx.BlueId.AdminAccessCalls - calls).Should().BeLessThanOrEqualTo(1, "the answer is kept for two minutes");

        using var global = await fx.SignInAsync(fx.GlobalAdmin);
        var op = await Json(await global.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "block", userIds = new[] { s.Below.Id } }));
        (await b.GetAsync("/api/operations/" + op.GetProperty("id").GetString())).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task A_tenant_reader_with_a_unit_role_reads_everyone_and_writes_in_the_unit_only()
    {
        var s = Arrange("USER_ADMIN");
        s.Admin.AdminRoles.Add("GLOBAL_READER");
        using var b = await fx.SignInAsync(s.Admin);
        var list = await b.GetJsonAsync<JsonElement>("/api/users?search=" + s.Tag);
        list.GetProperty("users").GetProperty("value").GetArrayLength().Should().Be(4);
        var etag = (await b.GetJsonAsync<JsonElement>("/api/users/" + s.Inside.Id)).GetProperty("eTag").GetString();
        (await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Inside.Id, new { jobTitle = "Lead" }, etag!.Replace("W/", "", StringComparison.Ordinal).Trim('"'))).StatusCode.Should().Be(HttpStatusCode.OK, "the same tag, written plain as /admin/v1 may answer it");
        (await b.SendAsync(HttpMethod.Patch, "/api/users/" + s.Outside.Id, new { jobTitle = "X" }, s.Outside.ETag)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        s.Outside.JobTitle.Should().BeNull();
    }

    [Fact]
    public async Task Someone_without_any_role_still_gets_nothing()
    {
        var plain = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "plain" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Plain");
        using var b = await fx.SignInAsync(plain);
        (await b.GetJsonAsync<JsonElement>("/api/me")).GetProperty("units").ValueKind.Should().Be(JsonValueKind.Null);
        (await b.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.GetAsync("/api/search?q=plain")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
