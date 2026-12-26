using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Administrative units: BlueID's organisational units (inventory A-032).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11OrgUnitsTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Units_are_created_moved_given_people_and_scoped_admins_then_deleted_at_BlueID()
    {
        var tag = "ou" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "p@acme.test", tag + " Person");
        var helper = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "h@acme.test", tag + " Helper");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        var north = await Json(await b.SendAsync(HttpMethod.Post, "/api/org-units", new { name = "North " + tag }));
        var northId = north.GetProperty("id").GetString()!;
        var created = await b.SendAsync(HttpMethod.Post, "/api/org-units", new { name = "Hanoi " + tag, parentId = northId });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var hanoi = await Json(created);
        var hanoiId = hanoi.GetProperty("id").GetString()!;
        hanoi.GetProperty("path").GetString().Should().Be($"North {tag} › Hanoi {tag}");
        (await b.SendAsync(HttpMethod.Post, "/api/org-units", new { name = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/org-units", new { name = "Hanoi " + tag, parentId = northId })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // A unit cannot go under one of its own units (BlueID refuses).
        (await b.SendAsync(HttpMethod.Patch, $"/api/org-units/{northId}", new { parentId = hanoiId })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        var moved = await b.SendAsync(HttpMethod.Patch, $"/api/org-units/{hanoiId}", new { name = "Ha Noi " + tag, moveToRoot = true });
        moved.StatusCode.Should().Be(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync());
        (await Json(moved)).GetProperty("path").GetString().Should().Be("Ha Noi " + tag);

        (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{hanoiId}/members", new { add = new[] { person.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.OrgUnitId.Should().Be(hanoiId);
        // Removing from a unit the person has left meanwhile does not take them out of the one they are in.
        (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{northId}/members", new { remove = new[] { person.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.OrgUnitId.Should().Be(hanoiId);
        (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{hanoiId}/admins", new { role = "GLOBAL_ADMIN", userId = helper.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{hanoiId}/admins", new { role = "HELPDESK_ADMIN", userId = helper.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        helper.ScopedAdminRoles.Should().Equal(("HELPDESK_ADMIN", hanoiId));
        helper.AdminRoles.Should().BeEmpty("a unit role is not a tenant-wide role");

        var detail = await b.GetJsonAsync<JsonElement>($"/api/org-units/{hanoiId}");
        detail.GetProperty("members").GetProperty("value").EnumerateArray().Select(m => m.GetProperty("id").GetString()).Should().Equal(person.Id);
        var admin = detail.GetProperty("admins").GetProperty("value").EnumerateArray().Single();
        admin.GetProperty("role").GetString().Should().Be("HELPDESK_ADMIN");
        detail.GetProperty("scopableRoles").EnumerateArray().Select(x => x.GetString()).Should().Contain("HELPDESK_ADMIN").And.NotContain("GLOBAL_ADMIN");

        using (var reader = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await reader.GetAsync("/api/org-units")).StatusCode.Should().Be(HttpStatusCode.Forbidden, "helpdesk admins do not read roles");
        }
        using (var userAdmin = await fx.SignInAsync(fx.UserAdmin))
        {
            var list = await userAdmin.GetJsonAsync<JsonElement>("/api/org-units");
            list.GetProperty("canEdit").GetBoolean().Should().BeFalse("BlueID lets a global admin alone make and change units");
            (await userAdmin.SendAsync(HttpMethod.Post, $"/api/org-units/{hanoiId}/admins", new { role = "HELPDESK_ADMIN", userId = person.Id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Not empty → BlueID refuses; emptied → deleted.
        (await b.SendAsync(HttpMethod.Delete, $"/api/org-units/{hanoiId}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await b.SendAsync(HttpMethod.Delete, $"/api/roles/assignments/{admin.GetProperty("assignmentId").GetString()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Post, $"/api/org-units/{hanoiId}/members", new { remove = new[] { person.Id } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.OrgUnitId.Should().BeNull();
        (await b.SendAsync(HttpMethod.Delete, $"/api/org-units/{hanoiId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Delete, $"/api/org-units/{northId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.GetJsonAsync<JsonElement>("/api/org-units")).GetProperty("units").GetProperty("value").EnumerateArray().Should().NotContain(u => u.GetProperty("id").GetString() == hanoiId);
        (await fx.AuditCountAsync("orgUnit.update", hanoiId)).Should().BeGreaterThanOrEqualTo(1);
        (await fx.AuditCountAsync("orgUnit.delete", hanoiId)).Should().Be(2, "the refused delete is audited too (D3)");
        (await fx.AuditCountAsync("user.orgUnit.set", person.Id)).Should().Be(2);
    }
}
