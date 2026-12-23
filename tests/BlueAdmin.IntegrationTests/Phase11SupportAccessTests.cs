using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Support access (docs/11 M-231, BlueID contract 1.47): the organization approves the platform's support sessions first.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11SupportAccessTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task A_support_session_waits_for_the_organization_when_it_asks_for_that()
    {
        var tag = "Session " + Guid.NewGuid().ToString("N")[..6];
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        using var op = await fx.SignInAsync(fx.Operator);
        var created = await admin.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title = tag, description = "Please look", service = "MAIL", severity = "C", contact = new { name = "Admin", email = "admin@acme.test", preferredLanguage = "en" },
        });
        created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
        var ticket = await Json(created);
        var path = "/api/operator/support/" + ticket.GetProperty("id").GetString();
        Task<HttpResponseMessage> Open(int minutes = 30) => op.SendAsync(HttpMethod.Post, path + "/support-session", new { userId = fx.HelpdeskAdmin.Id, reason = "Check the mailbox", minutes });
        async Task<List<JsonElement>> Waiting() => (await op.GetJsonAsync<JsonElement>(path + "/session-requests")).GetProperty("value").EnumerateArray().ToList();
        try
        {
            (await admin.GetJsonAsync<JsonElement>("/api/settings/support-access")).GetProperty("approvalRequired").GetProperty("value").GetBoolean().Should().BeFalse();
            (await Json(await Open())).GetProperty("url").GetString().Should().StartWith(fx.BlueId.Issuer + "support/", "nothing changed for an organization that does not ask");
            (await Open(121)).StatusCode.Should().Be(HttpStatusCode.BadRequest, "BlueID allows 5 to 120 minutes");

            using (var other = await fx.SignInAsync(fx.HelpdeskAdmin))
            {
                (await other.SendAsync(HttpMethod.Put, "/api/settings/support-access", new { approvalRequired = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            var on = await admin.SendAsync(HttpMethod.Put, "/api/settings/support-access", new { approvalRequired = true });
            (await Json(on)).GetProperty("approvalRequired").GetProperty("value").GetBoolean().Should().BeTrue();

            var asked = await Json(await Open());
            asked.GetProperty("url").ValueKind.Should().Be(JsonValueKind.Null);
            var id = asked.GetProperty("request").GetProperty("id").GetString()!;
            (await Waiting()).Should().ContainSingle(r => r.GetProperty("id").GetString() == id);
            var early = await op.SendAsync(HttpMethod.Post, $"{path}/session-requests/{id}/start");
            (await Json(early)).GetProperty("code").GetString().Should().Be("support_request_not_approved");

            var seen = (await admin.GetJsonAsync<JsonElement>("/api/settings/support-access")).GetProperty("requests").GetProperty("value").EnumerateArray().Single(r => r.GetProperty("id").GetString() == id);
            seen.GetProperty("reason").GetString().Should().Be(ticket.GetProperty("number").GetString() + ": Check the mailbox");
            (await admin.SendAsync(HttpMethod.Post, $"/api/settings/support-access/requests/{id}/approve")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Json(await admin.SendAsync(HttpMethod.Post, $"/api/settings/support-access/requests/{id}/deny"))).GetProperty("code").GetString().Should().Be("support_request_decided");

            (await Json(await op.SendAsync(HttpMethod.Post, $"{path}/session-requests/{id}/start"))).GetProperty("url").GetString().Should().StartWith(fx.BlueId.Issuer + "support/");
            (await Json(await op.SendAsync(HttpMethod.Post, $"{path}/session-requests/{id}/start"))).GetProperty("code").GetString().Should().Be("support_request_used");
            (await admin.GetAsync(path + "/session-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await fx.AuditCountAsync("support.access.approve", id)).Should().Be(1);
            (await fx.AuditCountAsync("support.session.start", id)).Should().Be(3, "the refused attempts are on record too");
        }
        finally
        {
            fx.BlueId.Data.SupportApproval.TryRemove(BlueAdminFixture.TenantA, out _);
        }
    }
}
