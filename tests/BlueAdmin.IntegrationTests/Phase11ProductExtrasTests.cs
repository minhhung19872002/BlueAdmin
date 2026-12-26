using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// What BlueMail gained after contract 1.0 (P-MAIL-19 to 24, docs/05 5.4, 5.5, 9.2, 10.5): an older BlueMail stays as it is, a newer one is used by what it answers.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ProductExtrasTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    private static async Task<string?> CodeAsync(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();
    private static JsonElement Field(JsonElement doc, string key) => doc.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == key);
    private static IEnumerable<string?> Keys(JsonElement doc) => doc.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString());

    private FakeProduct.FakeContact Contact(string name, string email)
    {
        var c = new FakeProduct.FakeContact { TenantId = BlueAdminFixture.TenantA };
        c.Fields["displayName"] = JsonSerializer.SerializeToElement(name);
        c.Fields["email"] = JsonSerializer.SerializeToElement(email);
        fx.Mail.Contacts[c.Id] = c;
        return c;
    }

    [Fact]
    public async Task Who_else_may_use_a_mailbox_is_changed_on_the_card_and_a_refused_name_changes_nothing()
    {
        var owner = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("own") + "@acme.test", "Mailbox Owner");
        var helper = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("help") + "@acme.test", "Mail Helper");
        using var b = await fx.SignInAsync(fx.GlobalAdmin, reauth: true);
        var url = $"/api/users/{owner.Id}/cards/MAIL";
        var old = (await b.GetJsonAsync<JsonElement>(url)).GetProperty("card").GetProperty("value");
        Keys(old).Should().Contain("quotaGb").And.NotContain(["fullAccess", "webAccess"], "an older BlueMail has no such fields");
        (await b.SendAsync(HttpMethod.Patch, url, new { values = new { fullAccess = new[] { helper.Id } } }, old.GetProperty("etag").GetString())).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        fx.Mail.Extended = true;
        try
        {
            var doc = (await b.GetJsonAsync<JsonElement>(url)).GetProperty("card").GetProperty("value");
            Keys(doc).Should().Contain(["fullAccess", "sendAs", "sendOnBehalf", "webAccess", "showInAddressList"]).And.NotContain("saveSentAs", "that is for shared mailboxes");
            var saved = await b.SendAsync(HttpMethod.Patch, url, new { values = new { fullAccess = new[] { helper.Id }, sendAs = new[] { helper.Id }, webAccess = false } }, doc.GetProperty("etag").GetString());
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            var after = await Json(saved);
            Field(after, "fullAccess").GetProperty("value").EnumerateArray().Single().GetProperty("displayName").GetString().Should().Be("Mail Helper");
            Field(after, "webAccess").GetProperty("value").GetBoolean().Should().BeFalse();

            var self = await b.SendAsync(HttpMethod.Patch, url, new { values = new { sendAs = new[] { owner.Id }, webAccess = true } }, after.GetProperty("etag").GetString());
            self.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Json(self)).GetProperty("field").GetString().Should().Be("sendAs");
            Field((await b.GetJsonAsync<JsonElement>(url)).GetProperty("card").GetProperty("value"), "webAccess").GetProperty("value").GetBoolean().Should().BeFalse();

            var shared = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("shared") + "@acme.test", "Shared Mailbox");
            shared.AccountType = "RESOURCE";
            var card = (await b.GetJsonAsync<JsonElement>($"/api/users/{shared.Id}/cards/MAIL")).GetProperty("card").GetProperty("value");
            Keys(card).Should().Contain(["fullAccess", "autoReplyEnabled", "autoReplyMessage", "saveSentAs", "saveSentOnBehalf"]).And.NotContain("webAccess");
        }
        finally
        {
            fx.Mail.Extended = false;
        }
    }

    [Fact]
    public async Task A_group_lets_outside_senders_in_and_has_mail_contacts_as_members()
    {
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Dealers"), "DISTRIBUTION");
        group.Mail = Unique("dealers") + "@acme.test";
        var (first, second) = (Contact("Dealer One", "one@dealer.example"), Contact("Dealer Two", "two@dealer.example"));
        var foreign = new FakeProduct.FakeContact { TenantId = "elsewhere" };
        fx.Mail.Contacts[foreign.Id] = foreign;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var url = $"/api/groups/{group.Id}/mail";
        (await b.GetJsonAsync<JsonElement>(url)).GetProperty("state").GetString().Should().Be("Unsupported", "an older BlueMail has no such address");

        fx.Mail.Extended = true;
        try
        {
            var unknown = await b.GetJsonAsync<JsonElement>(url);
            (unknown.GetProperty("state").GetString(), unknown.GetProperty("code").GetString()).Should().Be(("NotFound", "group_not_found"));

            var mail = fx.Mail.GroupMail[group.Id] = new FakeProduct.FakeGroupMail { Contacts = [first.Id] };
            mail.Others.Add("typed@partner.example");
            var before = (await b.GetJsonAsync<JsonElement>(url)).GetProperty("value");
            before.GetProperty("allowExternalSenders").GetBoolean().Should().BeFalse();
            before.GetProperty("otherExternalMembers")[0].GetString().Should().Be("typed@partner.example");
            var etag = before.GetProperty("etag").GetString();

            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { allowExternalSenders = true }))).Should().Be("if_match_required");
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { }, etag))).Should().Be("no_changes");
            var many = Enumerable.Range(0, 501).Select(i => "c" + i);
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { contacts = many }, etag))).Should().Be("group_contacts_limit");
            var wrong = await b.SendAsync(HttpMethod.Patch, url, new { allowExternalSenders = true, contacts = new[] { foreign.Id } }, etag);
            (await Json(wrong)).GetProperty("field").GetString().Should().Be("contacts");
            mail.AllowExternalSenders.Should().BeFalse("a refused save changes nothing");

            var saved = await b.SendAsync(HttpMethod.Patch, url, new { allowExternalSenders = true, contacts = new[] { second.Id } }, etag);
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            var after = await Json(saved);
            after.GetProperty("contacts").EnumerateArray().Single().GetProperty("email").GetString().Should().Be("two@dealer.example");
            after.GetProperty("etag").GetString().Should().NotBe(etag);
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { allowExternalSenders = false }, etag))).Should().Be("etag_mismatch");

            var row = JsonDocument.Parse(await fx.AuditRowsAsync("group.mail.update", group.Id)).RootElement.EnumerateArray()
                .Select(r => r.ToString()).Single(r => r.Contains("contactsAdded", StringComparison.Ordinal) && !r.Contains("field_invalid", StringComparison.Ordinal));
            row.Should().Contain(group.DisplayName).And.Contain("contactsRemoved");

            // BlueMail lets only its own admins and the global admin in; someone who manages groups only is told so by BlueAdmin.
            var groupsAdmin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("ga") + "@acme.test", "Groups Admin", "GROUPS_ADMIN");
            using var g = await fx.SignInAsync(groupsAdmin);
            (await g.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await g.SendAsync(HttpMethod.Patch, url, new { allowExternalSenders = false }, etag)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.Mail.Extended = false;
        }
    }

    [Fact]
    public async Task Calendar_sharing_and_the_email_apps_report_appear_once_BlueMail_has_them()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin, reauth: true);
        const string settings = "/api/settings/services/MAIL";
        (await b.GetJsonAsync<JsonElement>(settings)).ToString().Should().NotContain("calendarExternalSharing");
        (await b.GetJsonAsync<JsonElement>("/api/reports")).ToString().Should().NotContain("emailApps");

        fx.Mail.Extended = true;
        try
        {
            await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA, "MAIL");
            var doc = (await b.GetJsonAsync<JsonElement>(settings)).GetProperty("settings").GetProperty("value");
            Field(doc, "calendarExternalSharing").GetProperty("value").GetString().Should().Be("FREE_BUSY");
            var saved = await b.SendAsync(HttpMethod.Patch, settings, new { values = new { calendarExternalSharing = "OFF" } }, doc.GetProperty("etag").GetString());
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            Field(await Json(saved), "calendarExternalSharing").GetProperty("value").GetString().Should().Be("OFF");
            (await b.GetJsonAsync<JsonElement>("/api/settings/security")).ToString().Should().Contain("calendarExternalSharing", "it is tagged security");

            (await b.GetJsonAsync<JsonElement>("/api/reports")).ToString().Should().Contain("emailApps");
            var report = (await b.GetJsonAsync<JsonElement>("/api/reports/MAIL/emailApps?period=D7")).ToString();
            report.Should().Contain("\"web\":21").And.Contain("\"web\":null", "days before it was measured are empty, not zero");
            var csv = await (await b.GetAsync("/api/reports/MAIL/emailApps.csv?period=D7")).Content.ReadAsStringAsync();
            csv.Should().Contain(",21,6,4").And.Contain(",,,");
        }
        finally
        {
            fx.Mail.Extended = false;
            fx.Mail.Settings.Remove("calendarExternalSharing", out _);
            await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA, "MAIL");
        }
    }

    [Fact]
    public async Task Without_BlueOffice_there_is_no_add_ins_page()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        (await b.GetJsonAsync<JsonElement>("/api/me")).ToString().Should().NotContain("settings.addins");
    }
}
