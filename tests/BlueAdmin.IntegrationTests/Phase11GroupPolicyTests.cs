using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Group naming and expiry at BlueID (contract 1.28, B-22; inventory A-023).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11GroupPolicyTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private static object Policy(string prefix, string[] words, bool expiry, int days, string appliesTo = "ALL", string[]? groups = null) => new
    {
        naming = new { prefix, suffix = "", blockedWords = words },
        expiration = new { enabled = expiry, days, appliesTo, groupIds = groups ?? [] },
    };

    [Fact]
    public async Task The_policy_names_new_groups_blocks_words_and_groups_are_renewed()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var read = await b.GetAsync("/api/groups/policy");
        var etag = read.Headers.ETag?.Tag;
        etag.Should().NotBeNull();
        var dto = await Json(read);
        dto.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        dto.GetProperty("policy").GetProperty("value").GetProperty("expiration").GetProperty("days").GetInt32().Should().Be(365);

        (await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("GRP-", [], false, 365))).StatusCode.Should().Be((HttpStatusCode)428);
        var bad = await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("GRP-", [], true, 10), ifMatch: etag);
        (await Json(bad)).GetProperty("field").GetString().Should().Be("expiration.days");
        (await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("GRP-", [], true, 365, "GROUPS"), ifMatch: etag)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var saved = await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("GRP-", ["payroll secret"], true, 180), ifMatch: etag);
        saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
        var newTag = saved.Headers.ETag?.Tag;
        newTag.Should().NotBe(etag);
        (await Json(await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("X-", [], false, 365), ifMatch: etag))).GetProperty("code").GetString().Should().Be("etag_mismatch");
        (await fx.AuditCountAsync("policy.groups.update", "groups")).Should().BeGreaterThan(0);

        var tag = Guid.NewGuid().ToString("N")[..6];
        var blocked = await b.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = "The Payroll Secret " + tag, type = "SECURITY", membership = "ASSIGNED" });
        var blockedBody = await Json(blocked);
        blockedBody.GetProperty("code").GetString().Should().Be("group_name_blocked");
        blockedBody.GetProperty("field").GetString().Should().Be("displayName");
        var created = await b.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = "Sales " + tag, type = "SECURITY", membership = "ASSIGNED" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var group = await Json(created);
        group.GetProperty("displayName").GetString().Should().Be("GRP-Sales " + tag);
        var id = group.GetProperty("id").GetString()!;

        var exp = await b.GetJsonAsync<JsonElement>($"/api/groups/{id}/expiration");
        exp.GetProperty("value").GetProperty("covered").GetBoolean().Should().BeTrue();
        exp.GetProperty("value").GetProperty("expiresAt").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.UtcNow.AddDays(170));
        var renewed = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/renew", new { displayName = "GRP-Sales " + tag });
        renewed.StatusCode.Should().Be(HttpStatusCode.OK, await renewed.Content.ReadAsStringAsync());
        (await Json(renewed)).GetProperty("renewedAt").ValueKind.Should().Be(JsonValueKind.String);
        (await fx.AuditCountAsync("group.renew", id)).Should().Be(1);

        // A groups admin reads the policy and renews groups, but the policy is changed by global or security admins (BlueID policies.write).
        using (var users = await fx.SignInAsync(fx.UserAdmin))
        {
            (await users.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("", [], false, 365), ifMatch: newTag)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // Back to the default so other tests name groups freely.
        var reset = await b.SendAsync(HttpMethod.Put, "/api/groups/policy", Policy("", [], false, 365), ifMatch: newTag);
        reset.StatusCode.Should().Be(HttpStatusCode.OK, await reset.Content.ReadAsStringAsync());
    }
}
