using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Answers as BlueChat and BlueDrive give them (docs/05: 3.1, 4, 5.1, 6.2, 10.2, 11), where they differ from the short form of BlueMail.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11RealProductShapesTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string Iso(DateTimeOffset t) => Uri.EscapeDataString(t.UtcDateTime.ToString("O"));

    [Theory]
    [InlineData("CHAT")]
    [InlineData("DRIVE")]
    public async Task A_refused_field_in_a_list_of_errors_is_named_with_its_reason(string product)
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("list") + "@acme.test", "List User");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var etag = (await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/{product}")).GetProperty("card").GetProperty("value").GetProperty("etag").GetString();
        var card = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/{product}", new { values = new { quotaGb = 5000 } }, etag);
        card.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(card)).GetProperty("field").GetString().Should().Be("quotaGb");
        (await Json(card)).GetProperty("code").GetString().Should().Be("field_invalid");

        var settings = await b.GetJsonAsync<JsonElement>("/api/settings/services/" + product);
        var refused = await b.SendAsync(HttpMethod.Patch, "/api/settings/services/" + product, new { values = new { quotaGb = 5000 } },
            settings.GetProperty("settings").GetProperty("value").GetProperty("etag").GetString());
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(refused)).GetProperty("field").GetString().Should().Be("quotaGb");
        (await Json(refused)).GetProperty("code").GetString().Should().Be("field_invalid");
    }

    [Fact]
    public async Task An_offboarding_parameter_named_by_the_steps_place_is_shown_on_its_step()
    {
        var leaver = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("place") + "@acme.test", "Place Leaver");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        object Input(Dictionary<string, object> parameters) => new { directory = Array.Empty<string>(), products = new[] { new { product = "DRIVE", steps = new[] { new { id = "keepData", parameters } } } } };

        var missing = (await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", Input([])))).EnumerateArray().Single();
        missing.GetProperty("status").GetString().Should().Be("WOULD_FAIL");
        missing.GetProperty("code").GetString().Should().Be("field_required");
        missing.GetProperty("field").GetString().Should().Be("keepData.grantTo");

        var run = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding", Input(new() { ["grantTo"] = leaver.Id }));
        run.StatusCode.Should().Be(HttpStatusCode.Accepted, await run.Content.ReadAsStringAsync());
        var id = (await Json(run)).GetProperty("id").GetString();
        JsonElement op = default;
        for (var i = 0; i < 100; i++)
        {
            op = await b.GetJsonAsync<JsonElement>($"/api/operations/{id}");
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
            await Task.Delay(100);
        }
        var item = op.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("code").GetString().Should().Be("field_invalid");
        item.GetProperty("field").GetString().Should().Be("keepData.grantTo");
    }

    [Fact]
    public async Task A_guest_the_product_does_not_know_is_not_called_deleted()
    {
        var guest = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("guest") + "@partner.test", "Partner Guest");
        guest.AccountType = "GUEST";
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var card = await b.GetAsync($"/api/users/{guest.Id}/cards/DRIVE");
        card.StatusCode.Should().Be(HttpStatusCode.OK, "the person exists; only BlueDrive does not know them");
        (await Json(card)).GetProperty("card").GetProperty("state").GetString().Should().Be("NotFound");

        // Somebody BlueID does not know either is still gone.
        (await b.GetAsync("/api/users/no-such-person/cards/DRIVE")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Someone_without_an_address_keeps_their_name_in_the_report_file()
    {
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("noaddr") + "@acme.test", Unique("Nameless "));
        fx.Drive.WithoutAddress.Add(person.Id);
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var conceal = (await b.GetJsonAsync<JsonElement>("/api/settings/profile")).GetProperty("concealNames").GetBoolean();
        (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = false })).IsSuccessStatusCode.Should().BeTrue();
        try
        {
            var csv = await (await b.GetAsync("/api/reports/DRIVE/usage.csv?period=D7")).Content.ReadAsStringAsync();
            csv.Should().Contain(person.DisplayName);
        }
        finally
        {
            await b.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = conceal });
        }
    }

    [Fact]
    public async Task Entries_of_the_system_are_not_shown_for_one_person()
    {
        var never = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("never") + "@acme.test", "Never Signed In");
        var tag = Unique("sys");
        var entry = new FakeProduct.FakeAuditEntry("x" + tag, DateTimeOffset.UtcNow.AddMinutes(-5), "chat.retention.run", tag, BySystem: true);
        fx.Chat.AuditLog.Add(entry);
        try
        {
            using var b = await fx.SignInAsync(fx.GlobalAdmin);
            var range = $"from={Iso(DateTimeOffset.UtcNow.AddHours(-1))}&to={Iso(DateTimeOffset.UtcNow.AddMinutes(1))}&services=CHAT&q={tag}";
            (await b.GetJsonAsync<JsonElement>("/api/audit/search?" + range)).GetProperty("items").GetArrayLength().Should().Be(1);
            (await b.GetJsonAsync<JsonElement>($"/api/audit/search?{range}&actor={never.Id}")).GetProperty("items").GetArrayLength().Should().Be(0);
        }
        finally
        {
            fx.Chat.AuditLog.Remove(entry);
        }
    }

    [Fact]
    public async Task An_action_on_the_whole_organization_opens_the_products_own_page()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var rec = (await b.GetJsonAsync<JsonElement>("/api/home")).GetProperty("recommendations").EnumerateArray()
            .Single(r => r.GetProperty("code").GetString() == "DRIVE_TENANT_STORAGE_NEAR_LIMIT");
        rec.GetProperty("path").ValueKind.Should().Be(JsonValueKind.Null, "BlueAdmin's organization profile has nothing about storage");
        rec.GetProperty("url").GetString().Should().EndWith("/admin/storage-stats");
    }

    [Fact]
    public async Task A_site_name_longer_than_BlueDrive_takes_is_stopped_here()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = Unique("long");
        var name = tag + new string('x', 256 - tag.Length);
        var refused = await b.SendAsync(HttpMethod.Post, "/api/sites", new { name, owners = new[] { fx.GlobalAdmin.Id } });
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await fx.AuditCountAsync("site.create", name)).Should().Be(0, "it never left for BlueDrive");
    }
}
