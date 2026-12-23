using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Custom themes for groups (docs/11 M-237, BlueID contract 1.51).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11OrgThemesTests(BlueAdminFixture fx)
{
    private const string Url = "/api/settings/profile/themes";
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Themes_are_added_ordered_changed_and_deleted()
    {
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        tenant.Themes.Clear();
        var tag = Guid.NewGuid().ToString("N")[..6];
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Theme " + tag, "SECURITY", "ASSIGNED");
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        Task<HttpResponseMessage> Add(string name, string color = "#0B4F2A", params string[] groups) => admin.SendAsync(HttpMethod.Post, Url, new { name, accentColor = color, groupIds = groups });
        try
        {
            (await Add(" ", groups: group.Id)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Add("A", "green", group.Id)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Add("A")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a theme is for at least one group");
            tenant.Themes.Should().BeEmpty();

            var first = (await Json(await Add("A" + tag, groups: group.Id))).GetProperty("id").GetString()!;
            var second = (await Json(await Add("B" + tag, groups: group.Id))).GetProperty("id").GetString()!;
            (await Add("a" + tag, groups: group.Id)).StatusCode.Should().Be(HttpStatusCode.Conflict);

            (await admin.SendAsync(HttpMethod.Put, Url + "/order", new { ids = new[] { second } })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "every theme has a place");
            (await admin.SendAsync(HttpMethod.Put, Url + "/order", new { ids = new[] { second, first } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await admin.SendAsync(HttpMethod.Put, $"{Url}/{first}", new { name = "A" + tag, accentColor = "#112233", groupIds = new[] { group.Id } })).StatusCode.Should().Be(HttpStatusCode.OK);
            var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
            (await admin.SendAsync(HttpMethod.Put, $"{Url}/{first}/logo", new { image = "AAAA" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await admin.SendAsync(HttpMethod.Put, $"{Url}/{first}/background", new { image = png })).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await admin.SendAsync(HttpMethod.Put, $"{Url}/{first}/logo-dark", new { image = png })).StatusCode.Should().Be(HttpStatusCode.NoContent);

            var list = (await admin.GetJsonAsync<JsonElement>(Url)).GetProperty("value").EnumerateArray().ToList();
            list.Select(x => x.GetProperty("id").GetString()).Should().Equal(second, first);
            list[1].GetProperty("accentColor").GetString().Should().Be("#112233");
            list[1].GetProperty("hasDarkLogo").GetBoolean().Should().BeTrue();
            list[1].GetProperty("groups")[0].GetProperty("displayName").GetString().Should().Be("Theme " + tag);

            (await admin.SendAsync(HttpMethod.Delete, $"{Url}/{first}/logo-dark")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await admin.SendAsync(HttpMethod.Delete, $"{Url}/{first}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            tenant.Themes.Should().ContainSingle(x => x.Id == second);
            foreach (var (action, target) in new[] { ("org.theme.create", "A" + tag), ("org.theme.update", first), ("org.theme.logo-dark.set", first), ("org.theme.logo-dark.remove", first), ("org.theme.delete", first) })
                (await fx.AuditCountAsync(action, target)).Should().BeGreaterThan(0, action);

            using var other = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await other.SendAsync(HttpMethod.Delete, $"{Url}/{second}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            tenant.Themes.Clear();
        }
    }

    [Fact]
    public async Task An_older_BlueID_has_no_themes_yet()
    {
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        tenant.ThemesSupported = false;
        try
        {
            var themes = await admin.GetJsonAsync<JsonElement>(Url);
            themes.GetProperty("ok").GetBoolean().Should().BeFalse();
            themes.GetProperty("request").GetString().Should().Be("B-43");
        }
        finally
        {
            tenant.ThemesSupported = true;
        }
    }
}
