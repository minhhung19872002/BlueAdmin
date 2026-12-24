using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Connection quality per office (docs/11 M-291 to M-293; contract 10.4 with groupBy=network).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11NetworkQualityTests(BlueAdminFixture fx)
{
    private static NetworkLocation Office(string name, params string[] egress) => new() { Id = Guid.NewGuid(), Name = name, EgressRanges = [.. egress] };

    [Fact]
    public void A_network_belongs_to_the_office_that_holds_it_or_the_only_one_inside_it()
    {
        var wide = Office("Wide", "203.0.0.0/16");
        var narrow = Office("Narrow", "203.0.113.0/24");
        var small = Office("Small", "198.51.100.8/29");
        var first = Office("First", "192.0.2.16/28");
        var second = Office("Second", "192.0.2.32/28");
        var six = Office("Six", "2001:db8:1::/56");
        NetworkLocation[] all = [wide, narrow, small, first, second, six];
        NetworkLocationRules.OfficeOfNetwork("203.0.113.0/24", all).Should().Be(narrow, "the narrowest range wins");
        NetworkLocationRules.OfficeOfNetwork("203.0.7.0/24", all).Should().Be(wide);
        NetworkLocationRules.OfficeOfNetwork("198.51.100.0/24", all).Should().Be(small);
        NetworkLocationRules.OfficeOfNetwork("192.0.2.0/24", all).Should().BeNull("two offices share it");
        NetworkLocationRules.OfficeOfNetwork("2001:db8:1::/48", all).Should().Be(six);
        NetworkLocationRules.OfficeOfNetwork("nonsense", all).Should().BeNull();
        NetworkLocationRules.OfficeOfNetwork(null, all).Should().BeNull();
    }

    [Fact]
    public async Task Sessions_are_counted_per_office_and_the_rest_stays_visible()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Chat.ExperienceByNetwork[BlueAdminFixture.TenantA] = [("203.0.113.0/24", 40, 6), ("203.0.113.0/24", 10, 20), ("198.51.100.0/24", 7, 0), (null, 3, 1)];
        try
        {
            (await admin.SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations = new[] { new { name = "HQ", egressRanges = new[] { "203.0.113.0/24" } } } })).EnsureSuccessStatusCode();
            var q = await admin.GetJsonAsync<JsonElement>("/api/health/network/quality?period=D30");
            q.GetProperty("sessions").GetInt64().Should().Be(60);
            q.GetProperty("poorSessions").GetInt64().Should().Be(17, "a row never counts more poor sessions than sessions");
            var hq = q.GetProperty("offices").EnumerateArray().Single();
            hq.GetProperty("sessions").GetInt64().Should().Be(50);
            hq.GetProperty("poorSessions").GetInt64().Should().Be(16);
            hq.GetProperty("days").GetArrayLength().Should().Be(1);
            q.GetProperty("networks").EnumerateArray().Single().GetProperty("network").GetString().Should().Be("198.51.100.0/24");
            q.GetProperty("unknown").GetProperty("sessions").GetInt64().Should().Be(3);
            q.GetProperty("products").EnumerateArray().Select(p => p.GetString()).Should().Equal("BlueChat");
            q.GetProperty("sources").GetArrayLength().Should().Be(0, "products that do not measure by range are not failures");
            (await admin.GetAsync("/api/health/network/quality?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
            (await other.GetJsonAsync<JsonElement>("/api/health/network/quality?period=D30")).GetProperty("offices").GetArrayLength().Should().Be(0);
        }
        finally
        {
            fx.Chat.ExperienceByNetwork.TryRemove(BlueAdminFixture.TenantA, out _);
            await admin.SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations = Array.Empty<object>() });
        }
    }
}
