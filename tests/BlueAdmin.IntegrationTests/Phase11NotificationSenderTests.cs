using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>Organization profile › email notifications from your domain (A-068, admin contract 9.1, P-MAIL-16).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11NotificationSenderTests(BlueAdminFixture fx)
{
    private async Task<bool> SendAsync(string to)
    {
        using var scope = fx.App.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOrgMailer>().SendAsync(BlueAdminFixture.TenantA, [to], "Digest", "Body", CancellationToken.None);
    }

    [Fact]
    public async Task Notifications_come_from_the_organizations_verified_domain_through_BlueMail_and_fall_back_to_the_platform()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            var dto = await a.GetJsonAsync<JsonElement>("/api/settings/notification-sender");
            dto.GetProperty("address").ValueKind.Should().Be(JsonValueKind.Null);
            dto.GetProperty("mailConfigured").GetBoolean().Should().BeTrue();
            dto.GetProperty("domains").GetProperty("value").EnumerateArray().Select(x => x.GetString()).Should().Contain("acme.test");

            var other = await a.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = "alerts@other.example" });
            other.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await other.Content.ReadAsStringAsync()).Should().Contain("sender_domain_unverified");
            (await a.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = "has space@acme.test" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var set = await a.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = "Alerts@acme.test", displayName = "Acme IT" });
            set.StatusCode.Should().Be(HttpStatusCode.OK, await set.Content.ReadAsStringAsync());
            (await fx.AuditCountAsync("setting.notificationSender.update", "notificationSender")).Should().BeGreaterThan(0);

            (await SendAsync("first@example.org")).Should().BeTrue();
            fx.Mail.NotificationMails.Should().Contain(m => m.Tid == BlueAdminFixture.TenantA && m.From == "alerts@acme.test" && m.Name == "Acme IT" && m.To.Contains("first@example.org"));
            fx.Emails.To("first@example.org").Should().BeEmpty("BlueMail sent it, not the platform's relay");
            (await fx.AuditCountAsync("notification.mail.send", "alerts@acme.test")).Should().BeGreaterThan(0);
            var after = await a.GetJsonAsync<JsonElement>("/api/settings/notification-sender");
            after.GetProperty("lastOk").GetBoolean().Should().BeTrue();

            // "Send a test to me": the same path, to the admin's own address, audited.
            var test = await a.SendAsync(HttpMethod.Post, "/api/settings/notification-sender/test");
            test.StatusCode.Should().Be(HttpStatusCode.OK, await test.Content.ReadAsStringAsync());
            fx.Mail.NotificationMails.Should().Contain(m => m.From == "alerts@acme.test" && m.To.Contains(fx.GlobalAdmin.Upn) && m.Subject.Contains("Test notification"));
            (await fx.AuditCountAsync("setting.notificationSender.test", "notificationSender")).Should().BeGreaterThan(0);

            // A test that neither BlueMail nor the platform's relay sends is an error, not "Test sent".
            fx.Mail.TakesNotifications = false;
            fx.Emails.Refuses = "Test notification";
            try
            {
                var refused = await a.SendAsync(HttpMethod.Post, "/api/settings/notification-sender/test");
                refused.StatusCode.Should().Be(HttpStatusCode.BadGateway);
                (await refused.Content.ReadAsStringAsync()).Should().Contain("email_failed");
            }
            finally
            {
                fx.Emails.Refuses = null;
            }

            // BlueMail without the endpoint yet: the mail still goes, from the platform's address, and the page says why.
            fx.Mail.TakesNotifications = false;
            (await SendAsync("second@example.org")).Should().BeTrue();
            fx.Emails.To("second@example.org").Should().ContainSingle();
            var failed = await a.GetJsonAsync<JsonElement>("/api/settings/notification-sender");
            failed.GetProperty("lastOk").GetBoolean().Should().BeFalse();
            failed.GetProperty("lastError").GetString().Should().Be("not_provided");

            using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
            {
                (await helpdesk.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = (string?)null })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }

            (await a.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = (string?)null })).StatusCode.Should().Be(HttpStatusCode.OK);
            fx.Mail.TakesNotifications = true;
            var before = fx.Mail.NotificationMails.Count;
            (await SendAsync("third@example.org")).Should().BeTrue();
            fx.Mail.NotificationMails.Count.Should().Be(before, "without an address of its own the platform's relay sends");
            fx.Emails.To("third@example.org").Should().ContainSingle();
        }
        finally
        {
            fx.Mail.TakesNotifications = true;
            await a.SendAsync(HttpMethod.Put, "/api/settings/notification-sender", new { address = (string?)null });
        }
    }
}
