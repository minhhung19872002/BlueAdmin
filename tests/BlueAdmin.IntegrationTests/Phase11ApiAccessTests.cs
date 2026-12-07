using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Admin API for scripts (inventory A-009): the OpenAPI description of /api.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ApiAccessTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task OpenAPI_describes_the_admin_api_to_signed_in_admins_only()
    {
        using (var anon = fx.Anonymous())
        {
            (await anon.GetAsync("/api/openapi.json")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var a = await fx.SignInAsync(fx.UserAdmin);
        var r = await a.GetAsync("/api/openapi.json");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        doc.GetProperty("openapi").GetString().Should().StartWith("3.1");
        doc.GetProperty("info").GetProperty("title").GetString().Should().Be("BlueAdmin API");
        var paths = doc.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain("/api/users").And.Contain("/api/groups").And.Contain("/api/support/requests");
        paths.Should().OnlyContain(p => p.StartsWith("/api/"), "sign-in, events and jobs are not part of the admin API");
        paths.Should().NotContain("/api/openapi.json");
    }
}
