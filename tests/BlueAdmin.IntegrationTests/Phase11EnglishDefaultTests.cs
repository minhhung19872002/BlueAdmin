using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>English is the default language: an admin whose BlueID profile (or tenant) says Vietnamese still gets English until
/// they pick a language in settings; Vietnamese stays a choice.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11EnglishDefaultTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Admin_gets_english_until_they_choose_another_language()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var admin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, $"en-default-{tag}@acme.test", "Quản Trị " + tag, "GLOBAL_ADMIN");
        admin.Locale = "vi";
        admin.TimeZone = "Asia/Ho_Chi_Minh";
        using var b = await fx.SignInAsync(admin);

        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("locale").GetString().Should().Be("en");
        me.GetProperty("prefs").GetProperty("locale").ValueKind.Should().Be(JsonValueKind.Null);

        var chosen = await b.SendAsync(HttpMethod.Put, "/api/me/prefs",
            new { homeLayout = Array.Empty<object>(), pinnedNav = Array.Empty<string>(), simplifiedView = false, locale = "vi", timeZone = "Asia/Ho_Chi_Minh" });
        chosen.EnsureSuccessStatusCode();
        (await b.GetJsonAsync<JsonElement>("/api/me")).GetProperty("locale").GetString().Should().Be("vi");

        var back = await b.SendAsync(HttpMethod.Put, "/api/me/prefs",
            new { homeLayout = Array.Empty<object>(), pinnedNav = Array.Empty<string>(), simplifiedView = false, locale = "en", timeZone = "Asia/Ho_Chi_Minh" });
        back.EnsureSuccessStatusCode();
        (await b.GetJsonAsync<JsonElement>("/api/me")).GetProperty("locale").GetString().Should().Be("en");
    }
}
