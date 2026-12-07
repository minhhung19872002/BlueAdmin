using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Pronouns and name pronunciation (inventory A-065, BlueID 1.30 B-24): a tenant policy, then fields on each profile.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ProfileFieldsTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    [Fact]
    public async Task Pronouns_are_editable_only_while_the_policy_allows_them_and_turning_off_erases_them()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "pron" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Pronoun Person");
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            async Task<string> ETag() => (await a.GetJsonAsync<JsonElement>($"/api/users/{u.Id}")).GetProperty("eTag").GetString()!;
            var off = await a.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { pronouns = "she/her" }, await ETag());
            off.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Json(off)).GetProperty("code").GetString().Should().Be("profile_field_disabled");

            (await a.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/profile-fields", new { values = new { pronouns = true, namePronunciation = true } }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            var security = await a.GetJsonAsync<JsonElement>("/api/settings/security");
            security.GetProperty("profileFields").GetProperty("value").GetProperty("pronouns").GetBoolean().Should().BeTrue();

            (await a.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { pronouns = new string('x', 41) }, await ETag())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var ok = await a.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { pronouns = " she/her ", namePronunciation = "PRO-noun" }, await ETag());
            ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
            (await Json(ok)).GetProperty("user").GetProperty("pronouns").GetString().Should().Be("she/her");
            (await a.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { namePronunciation = "" }, await ETag())).StatusCode.Should().Be(HttpStatusCode.OK);
            u.NamePronunciation.Should().BeNull("an empty value clears the field");

            (await a.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/profile-fields", new { values = new { pronouns = false } })).StatusCode.Should().Be(HttpStatusCode.OK);
            u.Pronouns.Should().BeNull("turning the field off erases everyone's value (BlueID D69)");
            (await fx.AuditCountAsync("policy.profile-fields.update", "profile-fields")).Should().BeGreaterThan(0);
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/profile-fields", out _);
        }
    }
}
