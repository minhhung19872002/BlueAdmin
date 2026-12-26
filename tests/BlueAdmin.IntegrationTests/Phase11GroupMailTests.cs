using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>The mail side of a group at BlueMail (P-MAIL-22; docs/11 M-110, M-118, M-120).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11GroupMailTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Outside_senders_and_contacts_of_a_group_are_changed_at_BlueMail()
    {
        var tag = "gm" + Guid.NewGuid().ToString("N")[..6];
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var contact = await Json(await a.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "Partner " + tag, email = tag + "@partner.example" }));
        var contactId = contact.GetProperty("id").GetString()!;
        var group = await Json(await a.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = "List " + tag, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = tag, domain = "acme.test" }));
        var id = group.GetProperty("id").GetString()!;
        var path = $"/api/groups/{id}/mail";
        (await a.GetJsonAsync<JsonElement>(path)).GetProperty("state").GetString().Should().Be("NotFound", "BlueMail keeps nothing for it yet");

        fx.Mail.MailGroups[id] = new FakeProduct.FakeMailGroup();
        try
        {
            var mail = (await a.GetJsonAsync<JsonElement>(path)).GetProperty("value");
            mail.GetProperty("allowExternalSenders").GetBoolean().Should().BeFalse();
            var etag = mail.GetProperty("etag").GetString()!;
            (await a.SendAsync(HttpMethod.Patch, path, new { allowExternalSenders = true })).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
            (await a.SendAsync(HttpMethod.Patch, path, new { }, etag)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var changed = await a.SendAsync(HttpMethod.Patch, path, new { allowExternalSenders = true, contacts = new[] { contactId } }, etag);
            changed.StatusCode.Should().Be(HttpStatusCode.OK);
            (await Json(changed)).GetProperty("contacts")[0].GetProperty("email").GetString().Should().Be(tag + "@partner.example");
            fx.Mail.MailGroups[id].AllowExternalSenders.Should().BeTrue();
            (await fx.AuditRowsAsync("group.mail.update", id)).Should().Contain("allowExternalSenders").And.MatchRegex("contactsAdded\": ?\"1").And.MatchRegex("contactsRemoved\": ?\"0");
            (await a.SendAsync(HttpMethod.Patch, path, new { contacts = Array.Empty<string>() }, etag)).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed, "someone changed it in between");

            using var billing = await fx.SignInAsync(fx.BillingAdmin);
            (await billing.SendAsync(HttpMethod.Patch, path, new { allowExternalSenders = false }, etag)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.Mail.MailGroups.TryRemove(id, out _);
        }
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
        return doc.RootElement.Clone();
    }
}
