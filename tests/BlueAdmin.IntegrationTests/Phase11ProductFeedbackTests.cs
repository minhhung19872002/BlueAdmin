using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Product feedback (inventory A-103): what people sent from inside the products (contract 11.1), merged newest first.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ProductFeedbackTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Survey_scores_are_added_up_and_too_few_answers_give_no_score()
    {
        // docs/11 M-290, contract 10.5.
        var tid = BlueAdminFixture.TenantA;
        fx.Mail.Nps[tid] = [(0, "search", 6, 2, 2), (1, "calendar", 1, 0, 3), (20, null, 8, 1, 1), (60, "search", 100, 0, 0)];
        fx.Chat.Nps[tid] = [(2, "calls", 0, 0, 10)];
        try
        {
            using var a = await fx.SignInAsync(fx.BlueId.Data.AddUser(tid, "nps-" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Nps reader", "GLOBAL_ADMIN"));
            (await a.GetAsync("/api/health/feedback/nps?period=D180")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.GetAsync("/api/health/feedback/nps?service=NONE")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/health/feedback/nps?period=D30");
            d.GetProperty("total").GetProperty("responses").GetInt32().Should().Be(34);
            d.GetProperty("total").GetProperty("score").GetInt32().Should().Be(-3, "15 promote and 16 detract of 34");
            var products = d.GetProperty("products").EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!);
            products["MAIL"].GetProperty("result").GetProperty("score").GetInt32().Should().Be(38, "15 promote, 6 detract of 24");
            products["CHAT"].GetProperty("result").GetProperty("score").GetInt32().Should().Be(-100);
            products["DRIVE"].GetProperty("data").GetProperty("code").GetString().Should().Be("report_not_found");
            products["DRIVE"].GetProperty("result").ValueKind.Should().Be(JsonValueKind.Null);
            var weeks = d.GetProperty("weeks").EnumerateArray().ToList();
            weeks.Should().HaveCount(4);
            weeks[^1].GetProperty("result").GetProperty("responses").GetInt32().Should().Be(24);
            var topics = d.GetProperty("topics").EnumerateArray().ToList();
            topics.Select(t => t.GetProperty("topic").GetString()).Should().Equal("calls", "search", "calendar");
            var few = topics[^1].GetProperty("result");
            few.GetProperty("responses").GetInt32().Should().Be(4);
            few.GetProperty("score").ValueKind.Should().Be(JsonValueKind.Null);
            few.GetProperty("detractors").ValueKind.Should().Be(JsonValueKind.Null, "four people are too few to say how they answered");
        }
        finally
        {
            fx.Mail.Nps.TryRemove(tid, out _);
            fx.Chat.Nps.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Merges_feedback_newest_first_and_hides_who_sent_it_unless_they_allowed_contact()
    {
        var tid = BlueAdminFixture.TenantA;
        var now = DateTimeOffset.UtcNow;
        var who = fx.PlainUser.Id;
        fx.Mail.Feedback[tid] = [("m1", now.AddHours(-1), "PROBLEM", 1, "Mail problem", false, who), ("m2", now.AddHours(-5), "PRAISE", 9, "Mail praise", true, who),
            ("m3", now.AddHours(-7), "PROBLEM", null, "Mail old", true, who), ("m-old", now.AddDays(-40), "SUGGESTION", 3, "Too old", true, who)];
        fx.Chat.Feedback[tid] = [("c1", now.AddHours(-3), "SUGGESTION", 4, "Chat idea", true, who)];
        // Another admin each time: product answers are cached per admin for a few minutes.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var reader = fx.BlueId.Data.AddUser(tid, $"reader-{tag}@acme.test", "Reader", "GLOBAL_ADMIN");
        var admin = fx.BlueId.Data.AddUser(tid, $"feedback-{tag}@acme.test", "Feedback admin", "GLOBAL_ADMIN");
        try
        {
            using (var reports = await fx.SignInAsync(fx.HelpdeskAdmin))
            {
                (await reports.GetAsync("/api/health/feedback")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using var a = await fx.SignInAsync(admin);
            (await a.GetAsync("/api/health/feedback?kind=ANGRY")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.GetAsync($"/api/health/feedback?from={Uri.EscapeDataString(now.AddDays(-91).ToString("O"))}&to={Uri.EscapeDataString(now.ToString("O"))}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.GetAsync("/api/health/feedback?cursor=2")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a cursor belongs to one product");

            var d = await a.GetJsonAsync<JsonElement>("/api/health/feedback");
            var items = d.GetProperty("items").EnumerateArray().ToList();
            items.Select(x => x.GetProperty("item").GetProperty("text").GetString()).Should().Equal("Mail problem", "Chat idea", "Mail praise");
            items[0].GetProperty("item").GetProperty("user").ValueKind.Should().Be(JsonValueKind.Null, "the person did not allow contact");
            items[1].GetProperty("item").GetProperty("user").GetProperty("id").GetString().Should().Be(who);
            items[2].GetProperty("item").GetProperty("rating").ValueKind.Should().Be(JsonValueKind.Null, "9 is not a rating");
            d.GetProperty("cursors").GetProperty("MAIL").GetString().Should().Be("2");
            d.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("system").GetString() == "DRIVE").GetProperty("state").GetString().Should().Be("NotFound");

            var more = await a.GetJsonAsync<JsonElement>("/api/health/feedback?service=MAIL&cursor=2");
            more.GetProperty("items").EnumerateArray().Single().GetProperty("item").GetProperty("text").GetString().Should().Be("Mail old");

            var mailOnly = await a.GetJsonAsync<JsonElement>("/api/health/feedback?service=MAIL");
            mailOnly.GetProperty("sources").EnumerateArray().Select(s => s.GetProperty("system").GetString()).Should().Equal("MAIL");
            var csv = await a.Client.GetStringAsync("/api/health/feedback/export");
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(5, "the header and every page of both products");
            csv.Should().Contain("Mail old").And.Contain("Chat idea").And.NotContain("Too old");
            csv.Split("\r\n").Single(l => l.Contains("Mail problem", StringComparison.Ordinal)).Should().EndWith(",", "the person did not allow contact");
            (await a.GetAsync("/api/health/feedback/export?service=DRIVE")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);

            using var r = await fx.SignInAsync(reader);
            var problems = await r.GetJsonAsync<JsonElement>("/api/health/feedback?kind=PROBLEM");
            problems.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("item").GetProperty("kind").GetString()).Should().OnlyContain(k => k == "PROBLEM");
        }
        finally
        {
            fx.Mail.Feedback.TryRemove(tid, out _);
            fx.Chat.Feedback.TryRemove(tid, out _);
            fx.BlueId.Data.Users.TryRemove(reader.Id, out _);
            fx.BlueId.Data.Users.TryRemove(admin.Id, out _);
        }
    }
}
