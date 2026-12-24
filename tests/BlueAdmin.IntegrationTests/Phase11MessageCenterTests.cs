using System.Net;
using System.Text.Json;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>What the Microsoft 365 message center and service health pages show that BlueAdmin did not (docs/11 M-276…M-285, 2026-12-25).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11MessageCenterTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static Dictionary<string, string> En(string text) => new() { ["en"] = text };

    [Fact]
    public async Task Posts_say_where_a_rollout_stands_and_sort_by_a_column()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var tag = Unique("Rollout ");
        var now = DateTimeOffset.UtcNow;
        async Task<HttpResponseMessage> Send(string suffix, DateTimeOffset? start, DateTimeOffset? end, DateTimeOffset? actBy = null) =>
            await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new { title = En(tag + suffix), body = En("Body"), category = "PlanForChange", tags = new[] { "NEW_FEATURE" }, actBy, rolloutStartAt = start, rolloutEndAt = end });
        (await Send("a", now.AddDays(2), now.AddDays(9), now.AddDays(20))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Send("b", now.AddDays(-2), now.AddDays(9))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Send("c", now.AddDays(-9), now.AddDays(-2), now.AddDays(5))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Send("d", null, null)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(await Send("e", now, now.AddDays(-1)))).GetProperty("code").GetString().Should().Be("rollout_invalid");
        (await Json(await Send("e", null, now))).GetProperty("code").GetString().Should().Be("rollout_invalid");

        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<List<JsonElement>> List(string query) => (await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(tag)}&{query}")).GetProperty("items").EnumerateArray().ToList();
        string Order(IEnumerable<JsonElement> rows) => string.Concat(rows.Select(r => r.GetProperty("title").GetString()![^1]));
        var rows = await List("sort=title");
        Order(rows).Should().Be("abcd");
        rows.Select(r => r.GetProperty("rollout").GetString()).Should().Equal("Scheduled", "RollingOut", "Launched", null);
        rows.Should().OnlyContain(r => r.GetProperty("relevance").ValueKind == JsonValueKind.Null, "nobody asked for it");
        Order(await List("sort=title&descending=true")).Should().Be("dcba");
        Order(await List("sort=actBy")).Should().StartWith("ca", "posts without a date come last");
        Order(await List("sort=actBy&descending=true")).Should().StartWith("ac", "posts without a date come last here too");
        Order(await List("sort=rollout")).Should().Be("abcd");
        (await a.GetAsync("/api/messages?sort=body")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await List("withRelevance=true")).Should().OnlyContain(r => r.GetProperty("relevance").GetString() == "medium", "posts about the whole platform");
    }

    [Fact]
    public async Task Major_updates_and_data_privacy_posts_are_emailed_once_and_a_share_can_copy_its_sender()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        using var a = await fx.SignInAsync(fx.UserAdmin);
        var box = Unique("notices") + "@acme.test";
        var tag = Unique("Notice ");
        async Task<string> Post(string suffix, params string[] tags) => (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/posts",
            new { title = En(tag + suffix), body = En("Body"), category = "PlanForChange", tags }))).GetProperty("id").GetString()!;
        await Post("before", "MAJOR_UPDATE");
        var prefs = await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", extraEmails = new[] { box }, incidentEmails = false, majorUpdateEmails = true });
        prefs.StatusCode.Should().Be(HttpStatusCode.OK, await prefs.Content.ReadAsStringAsync());
        try
        {
            var major = await Post("major", "MAJOR_UPDATE", "USER_IMPACT");
            await Post("privacy", "DATA_PRIVACY");
            await Post("plain", "FEATURE_UPDATE");
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            var mail = fx.Emails.To(box).Should().ContainSingle(m => m.Subject.Contains(tag, StringComparison.Ordinal), "one post is a major update since the switch was turned on").Subject;
            mail.Subject.Should().Contain("major").And.Contain("Major update");
            mail.Body.Should().Contain("/messages/" + major);
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            fx.Emails.To(box).Count(m => m.Subject.Contains(tag, StringComparison.Ordinal)).Should().Be(1, "a post is sent once");

            // Service health saves its own settings without touching these.
            var kept = await Json(await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", extraEmails = new[] { box }, incidentEmails = false }));
            kept.GetProperty("majorUpdateEmails").GetBoolean().Should().BeTrue();
            kept.GetProperty("dataPrivacyEmails").GetBoolean().Should().BeFalse();

            var own = kept.GetProperty("email").GetString()!;
            (await a.SendAsync(HttpMethod.Post, $"/api/messages/{major}/share", new { emails = new[] { "colleague@acme.test" }, copyToMe = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            fx.Emails.To(own).Should().Contain(m => m.Subject.Contains(tag + "major", StringComparison.Ordinal));
        }
        finally
        {
            await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false, majorUpdateEmails = false, dataPrivacyEmails = false });
        }
    }

    [Fact]
    public async Task Incidents_say_whose_side_the_cause_is_on_and_a_false_positive_is_over()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var created = await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
        {
            service = "MAIL", classification = "Advisory", origin = "Organization", status = "InvestigationSuspended",
            title = En(Unique("Connector ")), impact = En("Your connector refuses mail."), affectedTenants = new[] { BlueAdminFixture.TenantA },
        });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var id = (await Json(created)).GetProperty("id").GetString();
        async Task<JsonElement?> Find(string list) => (await a.GetJsonAsync<JsonElement>("/api/health")).GetProperty(list).EnumerateArray().Where(i => i.GetProperty("id").GetString() == id).Select(i => (JsonElement?)i).SingleOrDefault();
        var open = await Find("open");
        open.Should().NotBeNull("a suspended investigation still waits for an answer");
        open!.Value.GetProperty("origin").GetString().Should().Be("Organization");
        (await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{id}/updates", new { status = "ExtendedRecovery", text = En("Mail flows again, the backlog takes a while.") })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Find("open")).Should().NotBeNull();
        (await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{id}/updates", new { status = "FalsePositive", text = En("There was no problem.") })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Find("open")).Should().BeNull();
        (await Find("history"))!.Value.GetProperty("endAt").ValueKind.Should().Be(JsonValueKind.String);
    }
}
