using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Features.Operator;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Support;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.IntegrationTests;

/// <summary>A list that shows only its first entries says there are more; an import without row numbers works.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ListLimitsTests(BlueAdminFixture fx)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<(List<JsonElement> Items, bool More)> ListAsync(AdminBrowser b, string url)
    {
        var r = await b.GetAsync(url);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return ((await Json(r)).EnumerateArray().ToList(), r.Headers.TryGetValues("X-BA-More", out var v) && v.Single() == "true");
    }

    private async Task WithTenantAsync(Func<string, FakeUser, Task> run)
    {
        var tenant = "tenant-" + Tag();
        fx.BlueId.Data.AddTenant(tenant, "Limits", tenant + ".test");
        var admin = fx.BlueId.Data.AddUser(tenant, "admin@" + tenant + ".test", "Limits Admin", "GLOBAL_ADMIN");
        try
        {
            await run(tenant, admin);
        }
        finally
        {
            foreach (var u in fx.BlueId.Data.Users.Values.Where(u => u.Upn.EndsWith("@" + tenant + ".test", StringComparison.Ordinal)).ToList()) fx.BlueId.Data.Users.TryRemove(u.Id, out _);
            fx.BlueId.Data.Tenants.TryRemove(tenant, out _);
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.SupportRequests.Where(x => x.TenantId == tenant).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public Task Support_requests_past_the_list_are_said_and_the_desks_filters_find_them() => WithTenantAsync(async (tenant, admin) =>
    {
        var now = DateTimeOffset.UtcNow;
        SupportRequest Request(int i, DateTimeOffset due) => new() { TenantId = tenant, CreatedBy = admin.Id, Number = $"L-{tenant}-{i}", Title = $"Limit {tenant} {i}", Service = "MAIL", ResponseDueAt = due };
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.SupportRequests.AddRange(Enumerable.Range(0, DeskQuery.Max).Select(i => Request(i, now.AddDays(1))));
            await db.SaveChangesAsync();
        });
        using var b = await fx.SignInAsync(admin);
        using var op = await fx.SignInAsync(fx.Operator);
        var desk = "/api/operator/support?q=" + tenant;
        foreach (var (who, url) in new[] { (b, "/api/support/requests"), (op, desk) })
        {
            var full = await ListAsync(who, url);
            (full.Items.Count, full.More).Should().Be((DeskQuery.Max, false), url + ": exactly as many as fit");
        }

        // One more, last on the desk: due last, nudged; the others were answered in time.
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            var last = Request(DeskQuery.Max, now.AddDays(2));
            last.Nudges = [new SupportNudge { Step = NudgeStep.Nudged, At = now, By = admin.Id, Reason = "NoUpdate" }];
            db.SupportRequests.Add(last);
            await db.SaveChangesAsync();
        });
        foreach (var (who, url) in new[] { (b, "/api/support/requests"), (op, desk) })
        {
            var cut = await ListAsync(who, url);
            (cut.Items.Count, cut.More).Should().Be((DeskQuery.Max, true), url);
        }

        var nudged = await ListAsync(op, desk + "&nudged=true");
        (nudged.Items.Single().GetProperty("number").GetString(), nudged.More).Should().Be(($"L-{tenant}-{DeskQuery.Max}", false));

        // Overdue: only the one still waiting for its first answer, behind more than a list of answered ones that were due before it.
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            await db.SupportRequests.Where(x => x.TenantId == tenant && x.ResponseDueAt < now.AddDays(1.5)).ExecuteUpdateAsync(s => s.SetProperty(x => x.ResponseDueAt, now.AddDays(-2)).SetProperty(x => x.FirstResponseAt, now.AddDays(-3)));
            await db.SupportRequests.Where(x => x.TenantId == tenant && x.FirstResponseAt == null).ExecuteUpdateAsync(s => s.SetProperty(x => x.ResponseDueAt, now.AddDays(-1)));
        });
        (await ListAsync(op, desk + "&overdue=true")).Items.Single().GetProperty("overdue").GetBoolean().Should().BeTrue();

        (await ListAsync(op, desk + "&status=closed")).Items.Should().BeEmpty("the Closed tab of the desk");
        await fx.RunJobAsync<BlueAdminDbContext>(db => db.SupportRequests.Where(x => x.Number == $"L-{tenant}-7").ExecuteUpdateAsync(s => s.SetProperty(x => x.Status, SupportStatus.Resolved)));
        (await ListAsync(op, desk + "&status=closed")).Items.Should().ContainSingle();
    });

    [Fact]
    public async Task Posts_past_the_operators_list_are_said()
    {
        var by = "limits-" + Tag();
        using var op = await fx.SignInAsync(fx.Operator);
        try
        {
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                // Old, so the feeds of other tests stay as they are.
                db.Posts.AddRange(Enumerable.Range(0, ListOperatorPosts.Max + 1).Select(i => new Post
                {
                    CreatedBy = by, PublishedAt = DateTimeOffset.UtcNow.AddYears(-3).AddMinutes(-i), Audience = [by],
                    Title = new LocalizedText(new Dictionary<string, string> { ["en"] = by }), Body = new LocalizedText(new Dictionary<string, string> { ["en"] = "Body" }),
                }));
                await db.SaveChangesAsync();
            });
            var cut = await ListAsync(op, "/api/operator/posts");
            (cut.Items.Count, cut.More).Should().Be((ListOperatorPosts.Max, true));
        }
        finally
        {
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.Posts.Where(p => p.CreatedBy == by).ExecuteDeleteAsync());
        }
    }

    [Fact]
    public Task People_holding_a_role_past_the_list_are_said() => WithTenantAsync(async (tenant, admin) =>
    {
        for (var i = 0; i < ListUsers.MaxRoleHolders; i++) fx.BlueId.Data.AddUser(tenant, $"h{i:D4}@{tenant}.test", $"Holder {i:D4}", "HELPDESK_ADMIN");
        using var b = await fx.SignInAsync(admin);
        const string Url = "/api/users?view=admins&role=HELPDESK_ADMIN&count=true";
        var full = await b.GetJsonAsync<JsonElement>(Url);
        (full.GetProperty("users").GetProperty("value").GetArrayLength(), full.GetProperty("more").GetBoolean(), full.GetProperty("count").GetInt64())
            .Should().Be((ListUsers.MaxRoleHolders, false, ListUsers.MaxRoleHolders));

        fx.BlueId.Data.AddUser(tenant, $"last@{tenant}.test", "Last holder", "HELPDESK_ADMIN");
        await fx.ForgetAnswersAsync(tenant);
        var cut = await b.GetJsonAsync<JsonElement>(Url);
        cut.GetProperty("users").GetProperty("value").GetArrayLength().Should().Be(ListUsers.MaxRoleHolders);
        cut.GetProperty("more").GetBoolean().Should().BeTrue();
        cut.GetProperty("count").ValueKind.Should().Be(JsonValueKind.Null, "the number of people shown is not the number there are");
    });

    [Fact]
    public async Task An_import_without_row_numbers_creates_every_person()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var tag = "norow" + Tag();
        object Row(string n) => new { userPrincipalName = $"{tag}{n}@acme.test", displayName = "No row " + n, licenses = Array.Empty<string>() };
        var started = await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows = new[] { Row("a"), Row("b") } });
        started.StatusCode.Should().Be(HttpStatusCode.Accepted, await started.Content.ReadAsStringAsync());
        var id = (await Json(started)).GetProperty("id").GetString();
        JsonElement op;
        var until = DateTime.UtcNow.AddSeconds(20);
        do
        {
            await Task.Delay(100);
            op = await b.GetJsonAsync<JsonElement>("/api/operations/" + id);
        }
        while (op.GetProperty("state").GetString() is "Queued" or "Pending" or "Running" && DateTime.UtcNow < until);
        op.GetProperty("state").GetString().Should().Be("Succeeded", op.GetRawText());
        op.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("key").GetString()).Should().Equal("2", "3");
        fx.BlueId.Data.Users.Values.Count(u => u.Upn.StartsWith(tag, StringComparison.Ordinal)).Should().Be(2);
    }

    [Theory]
    [InlineData("{\"rows\":null}")]
    [InlineData("{\"rows\":[]}")]
    [InlineData("{\"rows\":[null]}")]
    [InlineData("{\"rows\":[{\"row\":2}]}")]
    [InlineData("{\"rows\":[{\"row\":2,\"userPrincipalName\":\"x@acme.test\",\"displayName\":\"X\"}]}")]
    public async Task An_import_with_incomplete_rows_is_refused(string body)
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        foreach (var path in new[] { "/api/users/import", "/api/users/import/validate" })
        {
            var r = await b.SendRawAsync(HttpMethod.Post, path, new StringContent(body, System.Text.Encoding.UTF8, "application/json"));
            r.StatusCode.Should().Be(HttpStatusCode.BadRequest, path + " " + await r.Content.ReadAsStringAsync());
        }
    }
}
