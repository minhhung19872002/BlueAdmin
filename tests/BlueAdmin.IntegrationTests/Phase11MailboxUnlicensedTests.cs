using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>"Unlicensed users with mailboxes" (docs/11 M-056): BlueMail's mailboxes against BlueID's licences.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11MailboxUnlicensedTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task People_who_kept_a_mailbox_without_a_mail_licence_are_listed_and_exported()
    {
        var tag = "mbx" + Guid.NewGuid().ToString("N")[..6];
        FakeUser Add(string suffix, bool mailbox, params string[] licences)
        {
            var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + suffix + "@acme.test", tag + " " + suffix);
            u.Licenses.AddRange(licences);
            if (mailbox) fx.Mail.Mailboxes.Add(u.Id);
            return u;
        }
        var left = Add("a-left", true);
        var chatOnly = Add("b-chat", true, "chat.standard");
        Add("c-licensed", true, "mail.standard");
        Add("d-never", false);

        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var list = await b.GetJsonAsync<JsonElement>("/api/users?view=mailboxUnlicensed&search=" + tag);
        list.GetProperty("users").GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString())
            .Should().Equal([left.Id, chatOnly.Id], "another product's licence does not cover the mailbox");
        list.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
        try
        {
            // BlueID leaves the licensed person out itself (contract 1.90, B-62); an older one hands out everyone, with the same list in the end.
            async Task<(int People, int HandedOut)> ReadAsync()
            {
                var before = fx.BlueId.UsersHandedOut;
                var again = await b.GetJsonAsync<JsonElement>("/api/users?view=mailboxUnlicensed&search=" + tag);
                return (again.GetProperty("users").GetProperty("value").GetArrayLength(), fx.BlueId.UsersHandedOut - before);
            }
            (await ReadAsync()).Should().Be((2, 3));
            fx.BlueId.Before190 = true;
            (await ReadAsync()).Should().Be((2, 4));
        }
        finally
        {
            fx.BlueId.Before190 = false;
        }
        (await b.Client.GetStringAsync("/api/users/export?view=mailboxUnlicensed&columns=userPrincipalName&search=" + tag)).Should().Contain(left.Upn).And.NotContain("c-licensed");

        // BlueMail refuses an admin without its role: the page names BlueMail, not BlueID, and never shows an empty "all good" list.
        using var users = await fx.SignInAsync(fx.UserAdmin);
        var refused = (await users.GetJsonAsync<JsonElement>("/api/users?view=mailboxUnlicensed&search=" + tag)).GetProperty("users");
        refused.GetProperty("system").GetString().Should().Be("MAIL");
        refused.GetProperty("state").GetString().Should().NotBe("Ok");
        (await users.SendAsync(HttpMethod.Get, "/api/users/export?view=mailboxUnlicensed")).StatusCode.Should().NotBe(HttpStatusCode.OK);
    }
}
