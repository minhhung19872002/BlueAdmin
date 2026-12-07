using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>BlueDrive sites (P-DRIVE-12, inventory A-027).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11SitesTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Sites_are_listed_added_changed_and_deleted_at_BlueDrive_with_owner_names_and_audit()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = "site" + Guid.NewGuid().ToString("N")[..6];
        var owner = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Owner " + tag);

        (await b.SendAsync(HttpMethod.Post, "/api/sites", new { name = "Team " + tag, owners = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var unknown = await b.SendAsync(HttpMethod.Post, "/api/sites", new { name = "Team " + tag, owners = new[] { "nobody" } });
        (await Json(unknown)).GetProperty("code").GetString().Should().Be("user_not_found");
        var created = await b.SendAsync(HttpMethod.Post, "/api/sites", new { name = "Team " + tag, owners = new[] { owner.Id } });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var c = await Json(created);
        var id = c.GetProperty("site").GetProperty("id").GetString()!;
        c.GetProperty("owners")[0].GetProperty("displayName").GetString().Should().Be("Owner " + tag);

        var list = await b.GetJsonAsync<JsonElement>("/api/sites?search=" + tag);
        list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var row = list.GetProperty("sites").GetProperty("value").EnumerateArray().Single();
        var etag = row.GetProperty("site").GetProperty("etag").GetString();

        (await b.SendAsync(HttpMethod.Patch, $"/api/sites/{id}", new { externalSharing = "EVERYONE" }, ifMatch: etag)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Patch, $"/api/sites/{id}", new { externalSharing = "ANYONE" })).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        var updated = await b.SendAsync(HttpMethod.Patch, $"/api/sites/{id}", new { externalSharing = "EXISTING_GUESTS", storageQuotaBytes = 50L * 1024 * 1024 * 1024, owners = new[] { owner.Id, fx.GlobalAdmin.Id } }, ifMatch: etag);
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        fx.Drive.Sites[id].ExternalSharing.Should().Be("EXISTING_GUESTS");
        fx.Drive.Sites[id].Owners.Should().Equal(owner.Id, fx.GlobalAdmin.Id);
        (await Json(await b.SendAsync(HttpMethod.Patch, $"/api/sites/{id}", new { name = "Old" }, ifMatch: etag))).GetProperty("code").GetString().Should().Be("etag_mismatch");

        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.GetJsonAsync<JsonElement>("/api/sites")).GetProperty("canEdit").GetBoolean().Should().BeFalse();
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await b.SendAsync(HttpMethod.Delete, $"/api/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.Drive.Sites[id].Deleted.Should().BeTrue();
        (await b.SendAsync(HttpMethod.Delete, $"/api/sites/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.AuditCountAsync("site.create", "Team " + tag)).Should().Be(2, "BlueDrive refused the unknown owner, then the site was made");
        (await fx.AuditCountAsync("site.update", id)).Should().Be(2, "one change, one stale version; the bad value and the missing If-Match never left");
        (await fx.AuditCountAsync("site.delete", id)).Should().Be(1);
    }
}
