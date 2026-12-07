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

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.GetAsync("/api/reports/adoption")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }
}
