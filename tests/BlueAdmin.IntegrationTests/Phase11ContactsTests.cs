using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Organisation mail contacts at BlueMail (P-MAIL-12, inventory A-019).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ContactsTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Contacts_are_listed_added_edited_and_deleted_at_BlueMail_with_audit()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = "ct" + Guid.NewGuid().ToString("N")[..6];
        var email = tag + "@Partner.example";

        var created = await b.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "Partner " + tag, email, company = "Partner Co" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var c = await Json(created);
        var id = c.GetProperty("id").GetString()!;
        c.GetProperty("email").GetString().Should().Be(email.ToLowerInvariant());
        fx.Mail.Contacts.Should().ContainKey(id);

        // BlueMail's own rules come back with their codes.
        var taken = await b.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "Again", email });
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(taken)).GetProperty("code").GetString().Should().Be("contact_email_taken");
        var internalDomain = await b.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "Inside", email = tag + "@acme.test" });
        (await Json(internalDomain)).GetProperty("code").GetString().Should().Be("email_internal_domain");
        (await b.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "No address" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/contacts", new { displayName = "X", email = "x@y.example", mailbox = "nope" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var list = await b.GetJsonAsync<JsonElement>("/api/contacts?search=" + tag);
        list.GetProperty("contacts").GetProperty("state").GetString().Should().Be("Ok");
        list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var row = list.GetProperty("contacts").GetProperty("value").EnumerateArray().Single();
        var etag = row.GetProperty("etag").GetString()!;

        (await b.SendAsync(HttpMethod.Patch, $"/api/contacts/{id}", new { jobTitle = "Buyer" })).StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        var updated = await b.SendAsync(HttpMethod.Patch, $"/api/contacts/{id}", new { jobTitle = "Buyer", company = (string?)null, hiddenFromDirectory = true }, ifMatch: etag);
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        var u = await Json(updated);
        u.GetProperty("jobTitle").GetString().Should().Be("Buyer");
        u.GetProperty("company").ValueKind.Should().Be(JsonValueKind.Null);
        u.GetProperty("hiddenFromDirectory").GetBoolean().Should().BeTrue();
        var stale = await b.SendAsync(HttpMethod.Patch, $"/api/contacts/{id}", new { jobTitle = "Old" }, ifMatch: etag);
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        (await Json(stale)).GetProperty("code").GetString().Should().Be("etag_mismatch");

        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.GetJsonAsync<JsonElement>("/api/contacts")).GetProperty("canEdit").GetBoolean().Should().BeFalse();
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/contacts/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        (await b.SendAsync(HttpMethod.Delete, $"/api/contacts/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.Mail.Contacts.Should().NotContainKey(id);
        (await b.SendAsync(HttpMethod.Delete, $"/api/contacts/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await fx.AuditCountAsync("contact.create", email.ToLowerInvariant())).Should().BeGreaterThanOrEqualTo(1);
        // The missing If-Match never left BlueAdmin; the stale one did, and a failed write is audited too (D3).
        (await fx.AuditCountAsync("contact.update", id)).Should().Be(2);
        (await fx.AuditCountAsync("contact.delete", id)).Should().Be(1);
    }
}
