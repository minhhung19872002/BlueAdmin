using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>What BlueID's contract (docs/05 of BlueID, OpenAPI admin-v1) really takes and answers, where BlueAdmin once assumed otherwise.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11BlueIdContractTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonSerializer.Deserialize<JsonElement>(await r.Content.ReadAsStringAsync());

    private FakeOrgUnit NewUnit()
    {
        var unit = new FakeOrgUnit { Id = Guid.NewGuid().ToString("D"), TenantId = BlueAdminFixture.TenantA, Name = Unique("Unit ") };
        fx.BlueId.Data.OrgUnits[unit.Id] = unit;
        return unit;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_new_person_keeps_every_field_of_the_wizard(bool before190)
    {
        // Contract 8.4: POST /directory/v1/users has no manager or unit, and before 1.90 no office, phone or country.
        var unit = NewUnit();
        fx.BlueId.Before190 = before190;
        try
        {
            using var b = await fx.SignInAsync(fx.UserAdmin);
            var name = Unique("full");
            var r = await b.SendAsync(HttpMethod.Post, "/api/users", new
            {
                userNameLocalPart = name, domain = "acme.test", displayName = "Full Fields", givenName = "Full", jobTitle = "Engineer", office = "Floor 3", mobilePhone = "+84 900 000 001",
                usageLocation = "VN", managerId = fx.GlobalAdmin.Id, orgUnitId = unit.Id, password = new { mode = "auto", forceChange = true },
            });
            r.StatusCode.Should().BeOneOf([HttpStatusCode.OK, HttpStatusCode.Created], await r.Content.ReadAsStringAsync());
            var steps = (await Json(r)).GetProperty("steps").EnumerateArray().ToDictionary(s => s.GetProperty("step").GetString()!, s => s.GetProperty("state").GetString());
            steps.Should().Contain("profile", "Ok").And.Contain("manager", "Ok").And.Contain("orgUnit", "Ok");
            var u = fx.BlueId.Data.ByUpn(name + "@acme.test");
            new[] { u.GivenName, u.JobTitle, u.Office, u.MobilePhone, u.UsageLocation, u.ManagerId, u.OrgUnitId }.Should()
                .Equal("Full", "Engineer", "Floor 3", "+84 900 000 001", "VN", fx.GlobalAdmin.Id, unit.Id);

            var wrong = await b.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = Unique("bad"), domain = "acme.test", displayName = "Bad", usageLocation = "Vietnam" });
            wrong.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Json(wrong)).GetProperty("code").GetString().Should().Be("location_invalid");

            // One write is enough when BlueID took it all.
            var updates = (await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=user.update")).GetProperty("items").EnumerateArray().Count(i => i.GetProperty("targetId").GetString() == u.Id);
            updates.Should().Be(before190 ? 1 : 0);
        }
        finally
        {
            fx.BlueId.Before190 = false;
            fx.BlueId.Data.OrgUnits.TryRemove(unit.Id, out _);
        }
    }

    [Fact]
    public async Task An_imported_person_keeps_office_phone_and_country()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var upn = Unique("impf") + "@acme.test";
        var csv = "userPrincipalName,displayName,office,mobilePhone,usageLocation\r\n" + upn + ",Imported,Floor 5,+84 900 000 002,vn\r\n" + Unique("x") + "@acme.test,Wrong,,,Vietnam\r\n";
        var v = await Json(await b.SendAsync(HttpMethod.Post, "/api/users/import/validate", new { csv }));
        v.GetProperty("issues").EnumerateArray().Select(i => (i.GetProperty("row").GetInt32(), i.GetProperty("field").GetString(), i.GetProperty("code").GetString()))
            .Should().Equal((3, "usageLocation", "location_invalid"));
        var started = await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows = v.GetProperty("rows").EnumerateArray().Take(1).ToArray() });
        started.StatusCode.Should().Be(HttpStatusCode.Accepted, await started.Content.ReadAsStringAsync());
        var id = (await Json(started)).GetProperty("id").GetString();
        var state = "";
        for (var i = 0; i < 100 && state is not ("Succeeded" or "Failed" or "PartiallySucceeded"); i++)
        {
            await Task.Delay(100);
            state = (await b.GetJsonAsync<JsonElement>("/api/operations/" + id)).GetProperty("state").GetString()!;
        }
        state.Should().Be("Succeeded");
        var u = fx.BlueId.Data.ByUpn(upn);
        new[] { u.Office, u.MobilePhone, u.UsageLocation }.Should().Equal("Floor 5", "+84 900 000 002", "VN");
    }

    [Fact]
    public async Task Clearing_a_profile_field_clears_it_at_BlueID()
    {
        // BlueID reads null as "not given"; "" clears (contract 8.7, B-35).
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("clear") + "@acme.test", "Clear Me");
        (u.JobTitle, u.Office, u.MobilePhone) = ("Old title", "Old office", "+84 1");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.SendAsync(HttpMethod.Patch, "/api/users/" + u.Id, new { jobTitle = (string?)null, office = "", mobilePhone = " " }, u.ETag);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        new[] { u.JobTitle, u.Office, u.MobilePhone }.Should().OnlyContain(v => v == null);
    }

    [Fact]
    public async Task Clearing_a_group_description_clears_it_at_BlueID()
    {
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("described"));
        g.Description = "Old text";
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var r = await b.SendAsync(HttpMethod.Patch, "/api/groups/" + g.Id, new { description = "" });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        g.Description.Should().BeNull();
    }

    [Fact]
    public async Task Manager_and_unit_change_through_their_own_calls()
    {
        // Contract 8.7: PUT /admin/v1/users/{id}/manager and /org-unit; PATCH has neither.
        var unit = NewUnit();
        try
        {
            var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("mgr") + "@acme.test", "Managed");
            using var b = await fx.SignInAsync(fx.UserAdmin);
            var set = await b.SendAsync(HttpMethod.Patch, "/api/users/" + u.Id, new { managerId = fx.GlobalAdmin.Id, orgUnitId = unit.Id, jobTitle = "Lead" }, u.ETag);
            set.StatusCode.Should().Be(HttpStatusCode.OK, await set.Content.ReadAsStringAsync());
            new[] { u.ManagerId, u.OrgUnitId, u.JobTitle }.Should().Equal(fx.GlobalAdmin.Id, unit.Id, "Lead");
            (await fx.AuditCountAsync("user.manager.set", u.Id)).Should().Be(1);

            var stale = await b.SendAsync(HttpMethod.Patch, "/api/users/" + u.Id, new { managerId = (string?)null }, "W/\"old\"");
            stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
            u.ManagerId.Should().Be(fx.GlobalAdmin.Id);

            var cleared = await b.SendAsync(HttpMethod.Patch, "/api/users/" + u.Id, new { managerId = (string?)null, orgUnitId = (string?)null }, u.ETag);
            cleared.StatusCode.Should().Be(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync());
            new[] { u.ManagerId, u.OrgUnitId }.Should().OnlyContain(v => v == null);
        }
        finally
        {
            fx.BlueId.Data.OrgUnits.TryRemove(unit.Id, out _);
        }
    }

    [Fact]
    public async Task Units_are_made_by_a_global_admin_and_filled_by_a_user_admin()
    {
        // BlueID roles: directory.org_units.write is the global administrator's; moving a person takes directory.users.write.
        var unit = NewUnit();
        try
        {
            var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("inunit") + "@acme.test", "In Unit");
            using var b = await fx.SignInAsync(fx.UserAdmin);
            (await b.GetJsonAsync<JsonElement>("/api/org-units")).GetProperty("canEdit").GetBoolean().Should().BeFalse();
            var detail = await b.GetJsonAsync<JsonElement>("/api/org-units/" + unit.Id);
            detail.GetProperty("canEdit").GetBoolean().Should().BeFalse();
            detail.GetProperty("canEditMembers").GetBoolean().Should().BeTrue();
            (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{unit.Id}/members", new { add = new[] { person.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            person.OrgUnitId.Should().Be(unit.Id);
        }
        finally
        {
            fx.BlueId.Data.OrgUnits.TryRemove(unit.Id, out _);
        }
    }

    [Theory]
    [InlineData("SECURITY_READER", "/api/settings/security", "/api/audit/search")]
    [InlineData("AUDIT_READER", "/api/audit/search", null)]
    public async Task BlueIDs_read_only_roles_get_in_and_change_nothing(string role, string page, string? other)
    {
        var reader = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("reader") + "@acme.test", "Reader", role);
        using var b = await fx.SignInAsync(reader);
        foreach (var url in new[] { page, other }.OfType<string>()) (await b.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK, url);
        (await b.GetJsonAsync<JsonElement>("/api/audit/search")).GetProperty("sources").EnumerateArray().Single(x => x.GetProperty("service").GetString() == "ID")
            .GetProperty("source").GetProperty("ok").GetBoolean().Should().BeTrue("BlueID lets the role read its log");
        (await b.GetAsync("/api/users")).StatusCode.Should().Be(role == "SECURITY_READER" ? HttpStatusCode.OK : HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/password", new { values = new { minLength = 14 } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
