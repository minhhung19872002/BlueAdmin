using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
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

    private FakeProduct.FakeSite Gone(string name, string tenant = BlueAdminFixture.TenantA)
    {
        var x = new FakeProduct.FakeSite { TenantId = tenant, Name = name, Alias = name.ToLowerInvariant().Replace(' ', '-'), Owners = [fx.GlobalAdmin.Id], DeletedAt = DateTimeOffset.UtcNow.AddDays(-3) };
        fx.Drive.Sites[x.Id] = x;
        return x;
    }

    [Fact]
    public async Task Deleted_sites_are_listed_found_and_restored_with_audit()
    {
        var tag = "gone" + Guid.NewGuid().ToString("N")[..6];
        var site = Gone("Team " + tag);
        var elsewhere = Gone("Far " + tag, BlueAdminFixture.TenantB);
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        var list = await b.GetJsonAsync<JsonElement>("/api/sites/deleted?search=" + tag);
        list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var row = list.GetProperty("sites").GetProperty("value").EnumerateArray().Single();
        row.GetProperty("site").GetProperty("name").GetString().Should().Be("Team " + tag);
        row.GetProperty("site").GetProperty("deletedAt").GetDateTimeOffset().Should().BeCloseTo(site.DeletedAt!.Value, TimeSpan.FromSeconds(1));
        row.GetProperty("owners")[0].GetProperty("displayName").GetString().Should().NotBeNullOrEmpty();
        (await b.GetJsonAsync<JsonElement>("/api/sites?search=" + tag)).GetProperty("sites").GetProperty("value").GetArrayLength().Should().Be(0);

        var none = (await b.GetJsonAsync<JsonElement>("/api/sites/deleted?search=nothing" + tag)).GetProperty("sites");
        none.GetProperty("state").GetString().Should().Be("Ok", "BlueDrive reads the parameter: there really is none");
        none.GetProperty("value").GetArrayLength().Should().Be(0);

        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.SendAsync(HttpMethod.Post, $"/api/sites/{site.Id}/restore")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await b.SendAsync(HttpMethod.Post, $"/api/sites/{elsewhere.Id}/restore")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var restored = await b.SendAsync(HttpMethod.Post, $"/api/sites/{site.Id}/restore");
        restored.StatusCode.Should().Be(HttpStatusCode.OK, await restored.Content.ReadAsStringAsync());
        (await Json(restored)).GetProperty("site").GetProperty("deletedAt").ValueKind.Should().Be(JsonValueKind.Null);
        site.Deleted.Should().BeFalse();
        elsewhere.Deleted.Should().BeTrue();
        var again = await b.SendAsync(HttpMethod.Post, $"/api/sites/{site.Id}/restore");
        again.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await Json(again)).GetProperty("code").GetString().Should().Be("site_not_found");
        (await fx.AuditCountAsync("site.restore", site.Id)).Should().Be(1);

        var audit = await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=site.restore");
        audit.GetRawText().Should().Contain("Team " + tag, "the row says which site it was");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_BlueDrive_without_deleted_sites_says_so_and_never_shows_an_empty_list(bool anySites)
    {
        var tag = "old" + Guid.NewGuid().ToString("N")[..6];
        var site = Gone("Team " + tag);
        if (anySites) site.Deleted = false;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Drive.HasDeletedSites = false;
        try
        {
            // It ignores the parameter: the active sites come back, or nothing for this search.
            var sites = (await b.GetJsonAsync<JsonElement>("/api/sites/deleted?search=" + tag)).GetProperty("sites");
            sites.GetProperty("state").GetString().Should().Be("Unsupported");
            sites.TryGetProperty("value", out var value).Should().Be(value.ValueKind == JsonValueKind.Null);
            var restore = await b.SendAsync(HttpMethod.Post, $"/api/sites/{site.Id}/restore");
            restore.StatusCode.Should().Be(HttpStatusCode.NotImplemented);
            (await Json(restore)).GetProperty("code").GetString().Should().Be("unsupported_by_source");
            (await fx.AuditCountAsync("site.restore", site.Id)).Should().Be(0, "it never left for BlueDrive");
        }
        finally
        {
            fx.Drive.HasDeletedSites = true;
            fx.Drive.Sites.TryRemove(site.Id, out _);
        }
    }

    [Fact]
    public async Task Deleted_sites_of_a_BlueDrive_that_fails_are_unavailable()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Drive.Mode = FakeProductMode.Broken;
        try
        {
            (await b.GetJsonAsync<JsonElement>("/api/sites/deleted")).GetProperty("sites").GetProperty("state").GetString().Should().Be("Unavailable");
        }
        finally
        {
            fx.Drive.Mode = FakeProductMode.Normal;
        }
    }
}
