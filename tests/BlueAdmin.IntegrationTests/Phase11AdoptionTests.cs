using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Adoption score (inventory A-082): the products' <c>adoption</c> reports (contract 10.3) merged per category.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11AdoptionTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Counts_each_person_once_per_category_across_products_and_pages()
    {
        var tid = BlueAdminFixture.TenantA;
        fx.Mail.Adoption[tid] = (["communication"], new()
        {
            ["u1"] = new() { ["communication"] = 2 }, ["u2"] = new() { ["communication"] = 0 }, ["u4"] = new() { ["communication"] = 5 },
        });
        fx.Chat.Adoption[tid] = (["communication", "meetings", "teamwork", "mobility"], new()
        {
            ["u1"] = new() { ["mobility"] = 1 }, ["u2"] = new() { ["communication"] = 1 }, ["u3"] = new() { ["meetings"] = 4 },
            ["u4"] = new() { ["communication"] = 3 },
        });
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.GetAsync("/api/reports/adoption?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D30");
            var people = d.GetProperty("people").GetProperty("value").GetInt32();
            people.Should().BeGreaterThan(3);
            var cats = d.GetProperty("categories").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!);
            cats["communication"].GetProperty("activeUsers").GetInt32().Should().Be(3, "u1, u2, u4 — u4 counted once though both products saw them");
            cats["meetings"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            cats["mobility"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            cats["teamwork"].GetProperty("measured").GetBoolean().Should().BeTrue();
            cats["teamwork"].GetProperty("percent").GetDouble().Should().Be(0);
            cats["contentCollaboration"].GetProperty("measured").GetBoolean().Should().BeFalse("BlueDrive does not provide the report yet");
            cats["contentCollaboration"].GetProperty("percent").ValueKind.Should().Be(JsonValueKind.Null);
            cats["communication"].GetProperty("percent").GetDouble().Should().Be(Math.Round(300.0 / people, 1));
            var expected = Math.Round(new[] { 3, 1, 0, 1 }.Average(n => Math.Round(n * 100.0 / people, 1)), 0);
            d.GetProperty("score").GetDouble().Should().Be(expected);
            var drive = d.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("system").GetString() == "DRIVE");
            drive.GetProperty("code").GetString().Should().Be("report_not_found");

            // Technology experience (contract 10.4): BlueChat measures by default, the others do not provide the report.
            var exp = d.GetProperty("experience");
            exp.GetProperty("sessions").GetInt64().Should().Be(600);
            exp.GetProperty("poorSessions").GetInt64().Should().Be(30);
            exp.GetProperty("goodPercent").GetDouble().Should().Be(95);
            exp.GetProperty("products").EnumerateArray().Select(x => x.GetString()).Should().Equal("BlueChat");
            exp.GetProperty("sources").GetArrayLength().Should().Be(0, "a product without the report is not a failure");

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.GetAsync("/api/reports/adoption")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Mail.Experience.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Sums_connection_quality_across_products_and_clamps_bad_numbers()
    {
        var tid = BlueAdminFixture.TenantA;
        // Mail now measures too (contract 10.4); its second day claims more poor sessions than sessions and is clamped.
        fx.Mail.Experience[tid] = [(10, 2), (5, 9), (-3, -1)];
        fx.Chat.Experience[tid] = [(0, 0)];
        // Product reports are cached per admin for five minutes: each step reads as a new admin.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var first = fx.BlueId.Data.AddUser(tid, $"reports-{tag}-1@acme.test", "Reports 1", "GLOBAL_ADMIN");
        var second = fx.BlueId.Data.AddUser(tid, $"reports-{tag}-2@acme.test", "Reports 2", "GLOBAL_ADMIN");
        try
        {
            using var a = await fx.SignInAsync(first);
            var exp = (await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7")).GetProperty("experience");
            exp.GetProperty("sessions").GetInt64().Should().Be(15);
            exp.GetProperty("poorSessions").GetInt64().Should().Be(7);
            exp.GetProperty("goodPercent").GetDouble().Should().Be(Math.Round(100 - 700.0 / 15, 1));
            exp.GetProperty("products").EnumerateArray().Select(x => x.GetString()).Should().BeEquivalentTo(["BlueMail", "BlueChat"]);

            fx.Mail.Experience[tid] = [];
            using var b = await fx.SignInAsync(second);
            var none = (await b.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7")).GetProperty("experience");
            none.GetProperty("goodPercent").ValueKind.Should().Be(JsonValueKind.Null, "no product measured a session");
        }
        finally
        {
            fx.Mail.Experience.TryRemove(tid, out _);
            fx.Chat.Experience.TryRemove(tid, out _);
            fx.BlueId.Data.Users.TryRemove(first.Id, out _);
            fx.BlueId.Data.Users.TryRemove(second.Id, out _);
        }
    }
}
