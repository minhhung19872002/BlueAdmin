using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Priority accounts, kept as the members of one private group at BlueID (docs/11 M-074, D22).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11PriorityAccountsTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static IEnumerable<string?> Ids(JsonElement dto) => dto.GetProperty("userIds").GetProperty("value").EnumerateArray().Select(x => x.GetString());

    [Fact]
    public async Task People_are_marked_through_a_private_group_listed_exported_and_unmarked()
    {
        var tag = "prio" + Guid.NewGuid().ToString("N")[..6];
        var first = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "a@acme.test", tag + " Anna");
        var second = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "b@acme.test", tag + " Binh");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var marked = await b.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { second.Id, first.Id }, add = true });
        marked.StatusCode.Should().Be(HttpStatusCode.OK, await marked.Content.ReadAsStringAsync());
        Ids(await Json(marked)).Should().Contain([first.Id, second.Id]);
        var group = fx.BlueId.Data.Groups.Values.Single(g => g.Members.Any(m => m.Id == first.Id));
        (group.Type, group.Visibility, group.DisplayName).Should().Be(("SECURITY", "PRIVATE", "Priority accounts"));

        var list = await b.GetJsonAsync<JsonElement>("/api/users?view=priority&search=" + tag);
        list.GetProperty("users").GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).Should().Equal(first.Id, second.Id);
        (await b.Client.GetStringAsync("/api/users/export?view=priority&columns=userPrincipalName&search=" + tag)).Should().Contain(first.Upn).And.Contain(second.Upn);

        // Marking again asks BlueID for nothing; taking one mark off leaves the other.
        var before = await fx.AuditCountAsync("group.member.add", group.Id);
        (await b.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { first.Id }, add = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await fx.AuditCountAsync("group.member.add", group.Id)).Should().Be(before);
        Ids(await Json(await b.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { first.Id }, add = false }))).Should().Contain(second.Id).And.NotContain(first.Id);

        // Someone deleted the group at BlueID: nobody is marked, and the next mark makes a new group.
        fx.BlueId.Data.Groups.TryRemove(group.Id, out _).Should().BeTrue();
        Ids(await b.GetJsonAsync<JsonElement>("/api/users/priority")).Should().BeEmpty();
        Ids(await Json(await b.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { first.Id }, add = true }))).Should().Equal(first.Id);
    }

    [Fact]
    public async Task The_mark_is_limited_and_needs_the_right_role()
    {
        var tag = "plim" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", tag);
        var extra = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "x@acme.test", tag + " extra");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        async Task<string?> CodeAsync(object body) => (await Json(await b.SendAsync(HttpMethod.Post, "/api/users/priority", body))).GetProperty("code").GetString();

        (await CodeAsync(new { userIds = Array.Empty<string>(), add = true })).Should().Be("users_required");
        (await CodeAsync(new { userIds = Enumerable.Range(0, 51).Select(i => "u" + i), add = true })).Should().Be("too_many_priority_users");
        (await b.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { person.Id }, add = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var group = fx.BlueId.Data.Groups.Values.Single(g => g.Members.Any(m => m.Id == person.Id));
        var filler = Enumerable.Range(0, 250 - group.Members.Count).Select(i => ("user", $"filler{i}")).ToList();
        group.Members.AddRange(filler);
        (await CodeAsync(new { userIds = new[] { extra.Id }, add = true })).Should().Be("priority_accounts_full");
        // 250 ids are asked for in several short filters.
        (await b.GetJsonAsync<JsonElement>("/api/users?view=priority&search=" + tag)).GetProperty("users").GetProperty("value").GetArrayLength().Should().Be(1);
        group.Members.RemoveAll(filler.Contains);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/users/priority", new { userIds = new[] { extra.Id }, add = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await helpdesk.GetJsonAsync<JsonElement>("/api/users/priority")).GetProperty("canEdit").GetBoolean().Should().BeFalse();
    }
}
