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

    /// <summary>A-019 "Add multiple contacts" and "Export": rows are created one by one at BlueMail, a refused row does not stop the others, and the export reads back.</summary>
    [Fact]
    public async Task Adds_multiple_contacts_from_a_CSV_and_exports_them()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = "imp" + Guid.NewGuid().ToString("N")[..6];
        var csv = "\uFEFFdisplayName,email,company,phone,hiddenFromDirectory\r\n"
            + $"Ann {tag},ann.{tag}@partner.example,\"Partner, Inc\",'+84123456,false\r\n"
            + $"Ann again {tag},ann.{tag}@partner.example,,,\r\n"
            + $"No address {tag},,,,\r\n"
            + $"Hidden {tag},hidden.{tag}@partner.example,,,true\r\n";
        var before = await fx.AuditCountAsync("contact.import", "csv");
        var imported = await b.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv });
        imported.StatusCode.Should().Be(HttpStatusCode.OK, await imported.Content.ReadAsStringAsync());
        var result = await Json(imported);
        result.GetProperty("added").GetInt32().Should().Be(2);
        result.GetProperty("failed").GetInt32().Should().Be(2);
        var rows = result.GetProperty("rows").EnumerateArray().ToList();
        rows[1].GetProperty("code").GetString().Should().Be("contact_email_taken", "BlueMail's own rule comes back per row");
        rows[2].GetProperty("code").GetString().Should().Be("field_required");
        rows[2].GetProperty("field").GetString().Should().Be("email");
        (await fx.AuditCountAsync("contact.import", "csv")).Should().Be(before + 1);

        var ann = fx.Mail.Contacts.Values.Single(c => c.Fields["email"].GetString() == $"ann.{tag}@partner.example");
        ann.Fields["phone"].GetString().Should().Be("+84123456", "the export's guard against formulas is undone on import");
        ann.Fields["company"].GetString().Should().Be("Partner, Inc");
        fx.Mail.Contacts.Values.Single(c => c.Fields["email"].GetString() == $"hidden.{tag}@partner.example").Fields["hiddenFromDirectory"].GetBoolean().Should().BeTrue();

        var export = await b.GetAsync("/api/contacts/export?search=" + tag);
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        var bytes = await export.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal(new byte[] { 0xEF, 0xBB, 0xBF }, "a BOM so spreadsheet tools read Vietnamese text");
        var text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        text.Should().StartWith("displayName,email,");
        text.Should().Contain($"Ann {tag},ann.{tag}@partner.example,,,\"Partner, Inc\",,'+84123456,false,");
        text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(3, "a header and the two contacts added");

        // The export imports as it was: the same addresses are now taken.
        var again = await Json(await b.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv = text }));
        again.GetProperty("added").GetInt32().Should().Be(0);
        again.GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("code").GetString()).Should().AllBe("contact_email_taken");

        (await Json(await b.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv = "name,email\r\nX,x@y.example" }))).GetProperty("code").GetString().Should().Be("csv_column_unknown");
        (await b.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv = "displayName,email\r\n" + string.Concat(Enumerable.Range(0, 201).Select(i => $"P{i},p{i}@x.example\r\n")) }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var reader = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await reader.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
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
