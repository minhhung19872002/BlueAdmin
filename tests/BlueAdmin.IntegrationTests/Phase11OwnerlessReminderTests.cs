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
            fx.Emails.To(member.Upn).Single().Body.Should().Contain(hidden.DisplayName).And.Contain(fx.GlobalAdmin.DisplayName);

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
