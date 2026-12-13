using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// Custom app-launcher tiles reach every member (A-062/A-068, BUG-002): a Blue product's server exchanges the member's token for
/// BlueAdmin's <c>launcher.read</c> (BlueID contract 1.38, 3.5) and reads the tiles of the token's organisation.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11LauncherTests(BlueAdminFixture fx)
{
    private HttpClient Bearer(string? token)
    {
        var c = new HttpClient(fx.Server.CreateHandler()) { BaseAddress = new Uri("https://localhost") };
        if (token is not null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    [Fact]
    public async Task A_member_of_the_organisation_gets_its_custom_tiles_through_a_launcher_token()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var tiles = new[]
        {
            new { name = "Intranet", url = "https://intranet.acme.test", description = (string?)"News and forms", iconUrl = (string?)"https://intranet.acme.test/icon.png" },
            new { name = "Wiki", url = "https://wiki.acme.test", description = (string?)null, iconUrl = (string?)null },
        };
        (await admin.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles })).StatusCode.Should().Be(HttpStatusCode.OK);
        try
        {
            using var product = Bearer(fx.BlueId.LauncherToken(fx.PlainUser));
            var r = await product.GetAsync("/api/launcher/tiles");
            r.StatusCode.Should().Be(HttpStatusCode.OK);
            r.Headers.CacheControl!.Private.Should().BeTrue();
            r.Headers.CacheControl.MaxAge.Should().Be(TimeSpan.FromHours(1));
            var body = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("items");
            body.GetArrayLength().Should().Be(2);
            body[0].GetProperty("name").GetString().Should().Be("Intranet");
            body[0].GetProperty("url").GetString().Should().Be("https://intranet.acme.test");
            body[0].GetProperty("description").GetString().Should().Be("News and forms");
            body[0].GetProperty("iconUrl").GetString().Should().Be("https://intranet.acme.test/icon.png");
            body[1].GetProperty("name").GetString().Should().Be("Wiki");

            // Another organisation's member sees its own (none), never these.
            using var other = Bearer(fx.BlueId.LauncherToken(fx.OtherTenantAdmin));
            var o = JsonDocument.Parse(await (await other.GetAsync("/api/launcher/tiles")).Content.ReadAsStringAsync()).RootElement;
            o.GetProperty("items").GetArrayLength().Should().Be(0);
        }
        finally
        {
            await admin.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles = Array.Empty<object>() });
        }
    }

    [Fact]
    public async Task Only_a_launcher_token_opens_the_tiles_and_it_opens_nothing_else()
    {
        using (var none = Bearer(null))
        {
            (await none.GetAsync("/api/launcher/tiles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        using (var forged = Bearer(fx.BlueId.LauncherToken(fx.PlainUser)[..^4] + "AAAA"))
        {
            (await forged.GetAsync("/api/launcher/tiles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        // A web session is not a launcher token: the tiles are for products' servers.
        using (var web = await fx.SignInAsync(fx.GlobalAdmin))
        {
            (await web.GetAsync("/api/launcher/tiles")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        // Tokens for BlueAdmin with another scope, and a guest's, are refused.
        foreach (var token in new[] { fx.BlueId.ScriptToken(fx.GlobalAdmin), fx.BlueId.LauncherToken(fx.PlainUser, scope: "admin.center"), fx.BlueId.LauncherToken(fx.PlainUser, acct: "guest") })
        {
            using var c = Bearer(token);
            (await c.GetAsync("/api/launcher/tiles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        // The launcher token of even a global admin opens no admin endpoint.
        using var launcher = Bearer(fx.BlueId.LauncherToken(fx.GlobalAdmin));
        foreach (var path in new[] { "/api/me", "/api/users", "/api/settings/profile" })
        {
            (await launcher.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized, path);
        }
        (await launcher.SendAsync(new HttpRequestMessage(HttpMethod.Put, "/api/settings/profile/prefs") { Content = JsonContent.Create(new { tiles = Array.Empty<object>() }) }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
