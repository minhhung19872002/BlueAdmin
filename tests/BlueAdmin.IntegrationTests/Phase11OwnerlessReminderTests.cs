using System.Net;
using System.Text.Json;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Weekly emails about groups nobody owns (docs/11 M-133, D25).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11OwnerlessReminderTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Each_member_gets_a_link_of_their_own_and_who_declined_leaves_the_place_to_the_next()
    {
        var tag = "claim" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var people = Enumerable.Range(1, 4).Select(i => data.AddUser(BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"{tag} {i}")).ToList();
        var group = data.AddGroup(BlueAdminFixture.TenantA, tag + " team");
        group.Members.AddRange(people.Select(p => ("user", p.Id)));
        var dynamic = data.AddGroup(BlueAdminFixture.TenantA, tag + " dynamic", membership: "DYNAMIC");
        dynamic.Members.Add(("user", people[3].Id));
        data.OwnerClaimsDeclined[group.Id + "/" + people[0].Id] = 1;
        string Link(FakeUserRef p) => $"owner-claim?code={group.Id}.{p.Id}";
        List<string> Bodies(FakeUserRef p) => fx.Emails.To(p.Upn).Select(m => m.Body).ToList();
        FakeUserRef Ref(int i) => new(people[i].Id, people[i].Upn);
        var now = DateTimeOffset.UtcNow;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            (await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 3 })).EnsureSuccessStatusCode();
            await fx.RunJobAsync<OwnerlessReminderJob>(j => j.RunAsync(now, default));
            Bodies(Ref(0)).Should().BeEmpty("they declined lately");
            foreach (var i in new[] { 1, 2 }) Bodies(Ref(i)).Should().ContainSingle().Which.Should().Contain(Link(Ref(i))).And.NotContain(Link(Ref(3 - i)));
            Bodies(Ref(3)).Should().ContainSingle("the dynamic group only").Which.Should().NotContain("owner-claim", "BlueID gives no links for a dynamic group").And.Contain(dynamic.DisplayName);

            // Everyone else declines: nobody is asked, and the week is not used up.
            foreach (var p in people) data.OwnerClaimsDeclined[group.Id + "/" + p.Id] = 1;
            await fx.RunJobAsync<OwnerlessReminderJob>(j => j.RunAsync(now.AddDays(7), default));
            Bodies(Ref(1)).Should().HaveCount(1);

            // A BlueID before contract 1.53 has no links: the email asks for an answer to the admins, as before.
            data.OwnerClaimsSupported = false;
            await fx.RunJobAsync<OwnerlessReminderJob>(j => j.RunAsync(now.AddDays(8), default));
            Bodies(Ref(0)).Should().ContainSingle().Which.Should().NotContain("owner-claim").And.Contain(group.DisplayName);
        }
        finally
        {
            data.OwnerClaimsSupported = true;
            group.Owners.Add(fx.UserAdmin.Id);
            dynamic.Owners.Add(fx.UserAdmin.Id);
            await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 0 });
        }
    }

    private sealed record FakeUserRef(string Id, string Upn);

    [Fact]
    public async Task A_group_nobody_owns_gets_one_email_a_week_until_it_has_an_owner_or_the_weeks_are_over()
    {
        var tag = "weekly" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var member = data.AddUser(BlueAdminFixture.TenantA, tag + "1@acme.test", tag + " One");
        var other = data.AddUser(BlueAdminFixture.TenantA, tag + "2@acme.test", tag + " Two");
        var hidden = data.AddGroup(BlueAdminFixture.TenantA, tag + " private");
        hidden.Visibility = "PRIVATE";
        hidden.Members.Add(("user", member.Id));
        var adopted = data.AddGroup(BlueAdminFixture.TenantA, tag + " adopted");
        adopted.Members.Add(("user", other.Id));
        int To(string upn) => fx.Emails.To(upn).Count();
        var now = DateTimeOffset.UtcNow;
        Task Run(double days) => fx.RunJobAsync<OwnerlessReminderJob>(j => j.RunAsync(now.AddDays(days), default));

        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            await Run(0);
            To(member.Upn).Should().Be(0, "weekly emails are off until an admin turns them on");

            (await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 13 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 2 })).EnsureSuccessStatusCode();
            (await b.GetJsonAsync<JsonElement>("/api/groups/ownerless-policy")).GetProperty("weeks").GetInt32().Should().Be(2);

            await Run(0);
            await Run(1);
            To(member.Upn).Should().Be(1, "one a week, and the app token sees private groups");
            To(other.Upn).Should().Be(1);
            fx.Emails.To(member.Upn).Single().Body.Should().Contain(hidden.DisplayName).And.Contain(fx.GlobalAdmin.DisplayName).And.Contain($"owner-claim?code={hidden.Id}.{member.Id}");
            (await fx.AuditCountAsync("group.ownerClaims.issue", hidden.Id)).Should().Be(1);

            adopted.Owners.Add(fx.UserAdmin.Id);
            await Run(7);
            To(member.Upn).Should().Be(2);
            To(other.Upn).Should().Be(1, "the group has an owner now");

            // Saving the policy keeps the count; after two weeks the group is left alone.
            (await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 1, weeks = 2 })).EnsureSuccessStatusCode();
            await Run(14);
            To(member.Upn).Should().Be(2);

            // Ownerless again: it starts over.
            adopted.Owners.Clear();
            await Run(21);
            To(other.Upn).Should().Be(2);

            var rows = (await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=group.ownerless.notify")).GetProperty("items").EnumerateArray().ToList();
            rows.Should().Contain(r => r.GetProperty("actorSub").GetString() == "system" && r.GetProperty("details").GetProperty("schedule").GetString() == "weekly");
        }
        finally
        {
            hidden.Owners.Add(fx.UserAdmin.Id);
            adopted.Owners.Add(fx.UserAdmin.Id);
            await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 0 });
        }
    }
}
