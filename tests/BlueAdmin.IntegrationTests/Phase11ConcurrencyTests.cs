using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Infrastructure.Operations;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Several admins at once, the same request twice, and products that answer slowly or stop answering. Every request really runs in parallel.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ConcurrencyTests(BlueAdminFixture fx)
{
    private const int Rounds = 5;

    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static Dictionary<string, string> En(string text) => new() { ["en"] = text };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;

    private static async Task<string?> CodeAsync(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private static Task<HttpResponseMessage[]> AllAsync(IEnumerable<Func<Task<HttpResponseMessage>>> sends) => Task.WhenAll(sends.Select(s => Task.Run(s)));

    private static async Task AllOkAsync(IEnumerable<HttpResponseMessage> answers)
    {
        foreach (var r in answers) r.IsSuccessStatusCode.Should().BeTrue($"{r.RequestMessage?.Method} {r.RequestMessage?.RequestUri} answered {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
    }

    private static Task<HttpResponseMessage> PostAsync(AdminBrowser b, string url, object body, string? key = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) };
        req.Headers.Add("X-BA-CSRF", b.Csrf);
        if (key is not null) req.Headers.Add("Idempotency-Key", key);
        return b.Client.SendAsync(req);
    }

    private async Task<JsonElement> EndAsync(AdminBrowser b, string id)
    {
        for (var i = 0; i < 300; i++)
        {
            var op = await b.GetJsonAsync<JsonElement>("/api/operations/" + id);
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) return op;
            await Task.Delay(100);
        }
        throw new TimeoutException("operation " + id);
    }

    private static string Id(JsonElement e) => e.GetProperty("id").GetString()!;

    /// <summary>An organization of its own with three global admins.</summary>
    private async Task WithAdminsAsync(Func<string, AdminBrowser[], Task> run)
    {
        var tenant = "tenant-" + Tag();
        fx.BlueId.Data.AddTenant(tenant, "Several", tenant + ".test");
        var admins = Enumerable.Range(0, 3).Select(i => fx.BlueId.Data.AddUser(tenant, $"admin{i}@{tenant}.test", "Admin " + i, "GLOBAL_ADMIN")).ToList();
        var browsers = new List<AdminBrowser>();
        try
        {
            foreach (var a in admins) browsers.Add(await fx.SignInAsync(a));
            await run(tenant, [.. browsers]);
        }
        finally
        {
            foreach (var b in browsers) b.Dispose();
            foreach (var u in fx.BlueId.Data.Users.Values.Where(u => u.TenantId == tenant).ToList()) fx.BlueId.Data.Users.TryRemove(u.Id, out _);
            foreach (var g in fx.BlueId.Data.Groups.Values.Where(g => g.TenantId == tenant).ToList()) fx.BlueId.Data.Groups.TryRemove(g.Id, out _);
            fx.BlueId.Data.Tenants.TryRemove(tenant, out _);
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                await db.OrgPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.UserPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.DigestPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
            });
        }
    }

    // ---------- settings of the organization ----------

    [Fact]
    public Task Different_settings_saved_at_once_are_all_kept_also_by_the_first_save() => WithAdminsAsync(async (tenant, b) =>
    {
        for (var round = 0; round < Rounds; round++)
        {
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.OrgPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync());
            var n = round;
            await AllOkAsync(await AllAsync([
                () => b[0].SendAsync(HttpMethod.Put, "/api/settings/idle-timeout", new { minutes = 15 }),
                () => b[1].SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = false }),
                () => b[2].SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { adoptionScore = false }),
                () => b[0].SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles = new[] { new { name = "Wiki", url = "https://wiki.example" } } }),
                () => b[1].SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 3, note = "note " + n, weeks = 0 }),
                () => b[2].SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations = new[] { new { name = "Office", subnets = new[] { "10.1.0.0/16" } } } }),
                () => PostAsync(b[0], "/api/users/templates", new { name = "Template" }),
                () => PostAsync(b[1], "/api/users/filters", new { name = "Filter", view = "active" }),
            ]));
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                var row = await db.OrgPrefs.AsNoTracking().SingleAsync(o => o.TenantId == tenant);
                (row.IdleTimeoutMinutes, row.ReportPrivacy.ConcealNames, row.ReportPrivacy.AdoptionScore, row.OwnerlessGroups.MembersToNotify).Should().Be((15, false, false, 3));
                (row.LauncherTiles.Count, row.NetworkLocations.Count, row.UserTemplates.Count, row.UserFilters.Count).Should().Be((1, 1, 1, 1));
            });
        }
    });

    [Fact]
    public Task Templates_and_filters_that_several_admins_add_and_delete_at_once_are_all_kept() => WithAdminsAsync(async (_, b) =>
    {
        var gone = Id(await Json(await PostAsync(b[0], "/api/users/templates", new { name = "Old" })));
        await AllOkAsync(await AllAsync(Enumerable.Range(0, 12).SelectMany(i => new Func<Task<HttpResponseMessage>>[]
        {
            () => PostAsync(b[i % 3], "/api/users/templates", new { name = "Template " + i }),
            () => PostAsync(b[(i + 1) % 3], "/api/users/filters", new { name = "Filter " + i, view = "active" }),
        }).Append(() => b[2].SendAsync(HttpMethod.Delete, "/api/users/templates/" + gone))));
        var expected = Enumerable.Range(0, 12).ToList();
        async Task<IEnumerable<string>> Names(string what) => (await b[0].GetJsonAsync<JsonElement>("/api/users/" + what)).EnumerateArray().Select(x => x.GetProperty("name").GetString()!).ToList();
        (await Names("templates")).Should().BeEquivalentTo(expected.Select(i => "Template " + i));
        (await Names("filters")).Should().BeEquivalentTo(expected.Select(i => "Filter " + i));
    });

    [Fact]
    public Task Of_two_admins_who_edit_the_same_list_or_entry_the_second_is_told() => WithAdminsAsync(async (_, b) =>
    {
        async Task OneWinsAsync(Func<AdminBrowser, string, Task<HttpResponseMessage>> save, Func<Task<string>> version)
        {
            for (var round = 0; round < Rounds; round++)
            {
                var shown = await version();
                var answers = await AllAsync(b.Select<AdminBrowser, Func<Task<HttpResponseMessage>>>(x => () => save(x, shown)));
                answers.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(1);
                foreach (var refused in answers.Where(r => r.StatusCode != HttpStatusCode.OK))
                {
                    refused.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
                    (await CodeAsync(refused)).Should().Be("etag_mismatch");
                }
                // What the winner got back is the version to go on with.
                (await save(b[0], await version())).StatusCode.Should().Be(HttpStatusCode.OK);
            }
        }

        await OneWinsAsync((x, v) => x.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles = new[] { new { name = "Tile " + Tag(), url = "https://a.example" } } }, v),
            async () => (await b[0].GetJsonAsync<JsonElement>("/api/settings/profile")).GetProperty("tilesVersion").GetString()!);
        await OneWinsAsync((x, v) => x.SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations = new[] { new { name = "Office " + Tag() } } }, v),
            async () => (await b[0].GetJsonAsync<JsonElement>("/api/health/network/locations")).GetProperty("version").GetString()!);
        foreach (var what in new[] { "templates", "filters" })
        {
            var id = Id(await Json(await PostAsync(b[0], "/api/users/" + what, new { name = "Shared", view = "active" })));
            await OneWinsAsync((x, v) => x.SendAsync(HttpMethod.Put, $"/api/users/{what}/{id}", new { name = "Shared " + Tag(), view = "active" }, v),
                async () => (await b[0].GetJsonAsync<JsonElement>("/api/users/" + what)).EnumerateArray().Single(e => Id(e) == id).GetProperty("updatedAt").GetString()!);
        }
        object Message(string title) => new
        {
            title = En(title), body = En("Body"), buttonText = new Dictionary<string, string>(), products = new[] { "MAIL" }, groups = Array.Empty<object>(),
            startAt = DateTimeOffset.UtcNow, endAt = DateTimeOffset.UtcNow.AddDays(3), urgent = false,
        };
        var message = Id(await Json(await PostAsync(b[0], "/api/reports/messages", Message("First"))));
        await OneWinsAsync((x, v) => x.SendAsync(HttpMethod.Put, "/api/reports/messages/" + message, Message("By " + Tag()), v),
            async () => (await b[0].GetJsonAsync<JsonElement>("/api/reports/messages")).GetProperty("messages").EnumerateArray().Single(e => Id(e) == message).GetProperty("updatedAt").GetString()!);
    });

    [Fact]
    public Task First_priority_accounts_marked_at_once_go_into_one_group() => WithAdminsAsync(async (tenant, b) =>
    {
        var people = Enumerable.Range(0, 6).Select(i => fx.BlueId.Data.AddUser(tenant, $"p{i}@{tenant}.test", "P" + i).Id).ToList();
        await AllOkAsync(await AllAsync(people.Select<string, Func<Task<HttpResponseMessage>>>((p, i) => () => PostAsync(b[i % 3], "/api/users/priority", new { userIds = new[] { p }, add = true }))));
        var groups = fx.BlueId.Data.Groups.Values.Where(g => g.TenantId == tenant).ToList();
        groups.Should().ContainSingle();
        groups[0].Members.Select(m => m.Id).Should().BeEquivalentTo(people);
    });

    // ---------- an admin's own rows ----------

    [Fact]
    public Task An_admins_own_first_saves_in_two_tabs_never_fail() => WithAdminsAsync(async (tenant, b) =>
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var a = b[0];
        for (var round = 0; round < Rounds; round++)
        {
            var post = Id(await Json(await PostAsync(op, "/api/operator/posts", new { title = En("Post"), body = En("Body"), category = "StayInformed", audience = new[] { tenant } })));
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                await db.UserPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.DigestPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
            });
            await AllOkAsync(await AllAsync([
                () => a.SendAsync(HttpMethod.Put, "/api/me/prefs", new { locale = "en" }),
                () => a.SendAsync(HttpMethod.Put, "/api/me/prefs", new { simplifiedView = true }),
                () => a.SendAsync(HttpMethod.Put, "/api/me/prefs", new { navPinnedOnly = true }),
                () => a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Daily", incidentEmails = false }),
                () => a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Daily", incidentEmails = false }),
                () => a.GetAsync("/api/messages/" + post),
                () => a.GetAsync("/api/messages/" + post),
                () => a.SendAsync(HttpMethod.Put, $"/api/messages/{post}/feedback", new { helpful = true }),
                () => PostAsync(a, "/api/messages/state", new { ids = new[] { post }, favorite = true }),
            ]));
            var prefs = (await a.GetJsonAsync<JsonElement>("/api/me")).GetProperty("prefs");
            (prefs.GetProperty("simplifiedView").GetBoolean(), prefs.GetProperty("navPinnedOnly").GetBoolean(), prefs.GetProperty("locale").GetString()).Should().Be((true, true, "en"));
            await op.SendAsync(HttpMethod.Delete, "/api/operator/posts/" + post);
        }
    });

    // ---------- support, incidents, messages ----------

    [Fact]
    public async Task Answers_files_and_nudges_sent_at_once_are_all_in_the_request()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var op = await fx.SignInAsync(fx.Operator);
        var id = Id(await Json(await PostAsync(a, "/api/support/requests", new { title = "Together " + Tag(), description = "d", service = "MAIL", severity = "C", contact = new { name = "A", email = "a@acme.test" } })));
        HttpContent Text(int i)
        {
            var content = new ByteArrayContent("log"u8.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            return new MultipartFormDataContent { { content, "file", $"log{i}.txt" } };
        }
        await AllOkAsync(await AllAsync(Enumerable.Range(0, 5).SelectMany(i => new Func<Task<HttpResponseMessage>>[]
        {
            () => a.SendRawAsync(HttpMethod.Post, $"/api/support/requests/{id}/attachments", Text(i)),
            () => PostAsync(a, $"/api/support/requests/{id}/nudge", new { reason = "NoUpdate" }),
            () => PostAsync(a, $"/api/support/requests/{id}/messages", new { body = "customer " + i }),
            () => PostAsync(op, $"/api/operator/support/{id}/messages", new { body = "operator " + i, status = "InProgress" }),
        })));
        var r = await a.GetJsonAsync<JsonElement>("/api/support/requests/" + id);
        r.GetProperty("attachments").GetArrayLength().Should().Be(5);
        r.GetProperty("nudge").GetProperty("count").GetInt32().Should().Be(5);
        r.GetProperty("messages").GetArrayLength().Should().Be(10);
    }

    [Fact]
    public async Task Two_operators_who_take_the_same_request_do_not_both_have_it()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var second = fx.BlueId.Data.AddUser("tenant-platform", $"op{Tag()}@blue.test", "Second operator", BlueAdmin.Application.Security.AdminRoles.PlatformOperator);
        using var one = await fx.SignInAsync(fx.Operator);
        using var two = await fx.SignInAsync(second);
        try
        {
            for (var round = 0; round < Rounds; round++)
            {
                var created = await Json(await PostAsync(a, "/api/support/requests", new { title = "Take " + Tag(), description = "d", service = "MAIL", severity = "C", contact = new { name = "A", email = "a@acme.test" } }));
                var id = Id(created);
                var shown = created.GetProperty("createdAt").GetString();
                var answers = await AllAsync([
                    () => one.SendAsync(HttpMethod.Patch, "/api/operator/support/" + id, new { assignToMe = true }, shown),
                    () => two.SendAsync(HttpMethod.Patch, "/api/operator/support/" + id, new { assignToMe = true }, shown),
                ]);
                answers.Select(r => (int)r.StatusCode).Should().BeEquivalentTo([200, 412]);
            }
        }
        finally
        {
            fx.BlueId.Data.Users.TryRemove(second.Id, out _);
        }
    }

    [Fact]
    public async Task Incident_updates_posted_at_once_are_all_kept()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var id = Id(await Json(await PostAsync(op, "/api/operator/incidents", new { service = "MAIL", classification = "Incident", status = "Investigating", title = En("Many " + Tag()), impact = En("x"), affectedTenants = new[] { "nobody" } })));
        var answers = await AllAsync(Enumerable.Range(0, 8).Select<int, Func<Task<HttpResponseMessage>>>(i => () => PostAsync(op, $"/api/operator/incidents/{id}/updates", new { status = "Investigating", text = En("update " + i) })));
        await AllOkAsync(answers);
        (await Json(await PostAsync(op, $"/api/operator/incidents/{id}/updates", new { status = "Resolved", text = En("fixed") }))).GetProperty("updates").GetArrayLength().Should().Be(9);
    }

    [Fact]
    public Task Only_one_decision_on_an_organizational_message_counts() => WithAdminsAsync(async (tenant, b) =>
    {
        for (var round = 0; round < Rounds; round++)
        {
            var id = Id(await Json(await PostAsync(b[0], "/api/reports/messages", new
            {
                title = En("Decide"), body = En("Body"), buttonText = new Dictionary<string, string>(), products = new[] { "MAIL" }, groups = Array.Empty<object>(),
                startAt = DateTimeOffset.UtcNow, endAt = DateTimeOffset.UtcNow.AddDays(3), urgent = false,
            })));
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.OrgMessages.Where(m => m.Id == Guid.Parse(id)).ExecuteUpdateAsync(s => s.SetProperty(m => m.State, BlueAdmin.Domain.Messages.OrgMessageState.Pending)));
            var answers = await AllAsync([
                () => PostAsync(b[0], $"/api/reports/messages/{id}/reject", new { note = "no" }),
                () => PostAsync(b[1], $"/api/reports/messages/{id}/reject", new { note = "no, thanks" }),
                () => PostAsync(b[2], $"/api/reports/messages/{id}/reject", new { note = "never" }),
            ]);
            answers.Count(r => r.IsSuccessStatusCode).Should().Be(1);
            foreach (var r in answers.Where(r => !r.IsSuccessStatusCode)) (await CodeAsync(r)).Should().Be("org_message_state");
        }
    });

    // ---------- the same request twice ----------

    [Fact]
    public Task A_bulk_action_sent_twice_is_one_operation() => WithAdminsAsync(async (tenant, b) =>
    {
        fx.BlueId.UserActionDelay = TimeSpan.FromMilliseconds(150);
        try
        {
            for (var round = 0; round < Rounds; round++)
            {
                var people = Enumerable.Range(0, 3).Select(i => fx.BlueId.Data.AddUser(tenant, $"twice{Tag()}@{tenant}.test", "Twice").Id).ToList();
                var body = new { action = "block", userIds = people };
                // A double click has no key in common; a retry has.
                var key = round % 2 == 0 ? null : Tag();
                var answers = await AllAsync(Enumerable.Range(0, 4).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => PostAsync(b[0], "/api/users/bulk", body, key)));
                await AllOkAsync(answers);
                var ids = (await Task.WhenAll(answers.Select(Json))).Select(Id).Distinct().ToList();
                ids.Should().ContainSingle();
                (await EndAsync(b[0], ids[0])).GetProperty("state").GetString().Should().Be("Succeeded");
                foreach (var p in people) (await fx.AuditCountAsync("user.signin.block", p)).Should().Be(1);
                // The retry that comes after it ended finds it too; the same action asked again later is a new one.
                if (key is not null) Id(await Json(await PostAsync(b[0], "/api/users/bulk", body, key))).Should().Be(ids[0]);
                var again = Id(await Json(await PostAsync(b[0], "/api/users/bulk", body, Tag())));
                again.Should().NotBe(ids[0]);
                await EndAsync(b[0], again);
            }
        }
        finally
        {
            fx.BlueId.UserActionDelay = TimeSpan.Zero;
        }
    });

    [Fact]
    public Task An_import_sent_twice_makes_each_person_once_and_shows_no_failure() => WithAdminsAsync(async (tenant, b) =>
    {
        for (var round = 0; round < Rounds; round++)
        {
            var rows = Enumerable.Range(0, 4).Select(i => new { row = i + 2, userPrincipalName = $"imp{round}{i}@{tenant}.test", displayName = "Imported", licenses = Array.Empty<string>() }).ToArray();
            var key = Tag();
            var answers = await AllAsync(Enumerable.Range(0, 3).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => PostAsync(b[0], "/api/users/import", new { rows }, key)));
            await AllOkAsync(answers);
            var ids = (await Task.WhenAll(answers.Select(Json))).Select(Id).Distinct().ToList();
            ids.Should().ContainSingle();
            (await EndAsync(b[0], ids[0])).GetProperty("failed").GetInt32().Should().Be(0);
        }
    });

    [Fact]
    public Task A_person_is_offboarded_once_at_a_time_whoever_asks() => WithAdminsAsync(async (tenant, b) =>
    {
        fx.BlueId.UserActionDelay = TimeSpan.FromMilliseconds(500);
        try
        {
            for (var round = 0; round < Rounds; round++)
            {
                var leaver = fx.BlueId.Data.AddUser(tenant, $"leaver{round}@{tenant}.test", "Leaver");
                var url = $"/api/users/{leaver.Id}/offboarding";
                var body = new { directory = new[] { "revokeSessions", "blockSignIn" } };
                var mine = await AllAsync([() => PostAsync(b[0], url, body), () => PostAsync(b[0], url, body)]);
                await AllOkAsync(mine);
                var ids = (await Task.WhenAll(mine.Select(Json))).Select(Id).Distinct().ToList();
                ids.Should().ContainSingle();
                var other = await PostAsync(b[1], url, new { directory = new[] { "blockSignIn" } });
                other.StatusCode.Should().Be(HttpStatusCode.Conflict);
                (await CodeAsync(other)).Should().Be("operation_running");
                (await EndAsync(b[0], ids[0])).GetProperty("state").GetString().Should().Be("Succeeded");
                (await fx.AuditCountAsync("user.signin.block", leaver.Id)).Should().Be(1);
            }
        }
        finally
        {
            fx.BlueId.UserActionDelay = TimeSpan.Zero;
        }
    });

    [Fact]
    public async Task What_a_retried_request_makes_is_made_once()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var op = await fx.SignInAsync(fx.Operator);
        var support = Id(await Json(await PostAsync(a, "/api/support/requests", new { title = "Thread " + Tag(), description = "d", service = "MAIL", severity = "C", contact = new { name = "A", email = "a@acme.test" } })));
        var incident = Id(await Json(await PostAsync(op, "/api/operator/incidents", new { service = "MAIL", classification = "Incident", status = "Investigating", title = En("Once " + Tag()), impact = En("x"), affectedTenants = new[] { "nobody" } })));
        async Task<List<JsonElement>> ThreeTimesAsync(AdminBrowser b, string url, object body)
        {
            var key = Tag();
            var answers = await AllAsync(Enumerable.Range(0, 3).Select<int, Func<Task<HttpResponseMessage>>>(_ => () => PostAsync(b, url, body, key)));
            await AllOkAsync(answers);
            return [.. await Task.WhenAll(answers.Select(Json))];
        }

        for (var round = 0; round < Rounds; round++)
        {
            (await ThreeTimesAsync(a, "/api/support/requests", new { title = "Once", description = "d", service = "MAIL", severity = "C", contact = new { name = "A", email = "a@acme.test" } })).Select(Id).Distinct().Should().ContainSingle();
            (await ThreeTimesAsync(op, "/api/operator/incidents", new { service = "MAIL", classification = "Incident", status = "Resolved", title = En("Once"), impact = En("x"), affectedTenants = new[] { "nobody" } })).Select(Id).Distinct().Should().ContainSingle();
            (await ThreeTimesAsync(op, "/api/operator/posts", new { title = En("Once"), body = En("Body"), category = "StayInformed", audience = new[] { "nobody" } })).Select(Id).Distinct().Should().ContainSingle();
            (await ThreeTimesAsync(a, $"/api/support/requests/{support}/messages", new { body = "round " + round })).Select(r => r.GetProperty("messages").GetArrayLength()).Should().AllBeEquivalentTo(round + 1);
            (await ThreeTimesAsync(op, $"/api/operator/incidents/{incident}/updates", new { status = "Investigating", text = En("round " + round) })).Select(r => r.GetProperty("updates").GetArrayLength()).Should().AllBeEquivalentTo(round + 1);
        }
        await PostAsync(op, $"/api/operator/incidents/{incident}/updates", new { status = "Resolved", text = En("fixed") });
    }

    // ---------- slow and failing systems ----------

    [Fact]
    public Task When_BlueID_stops_answering_half_way_every_person_has_a_result_and_an_audit_row() => WithAdminsAsync(async (tenant, b) =>
    {
        var people = Enumerable.Range(0, 8).Select(i => fx.BlueId.Data.AddUser(tenant, $"half{i}@{tenant}.test", "Half " + i).Id).ToList();
        fx.BlueId.UserActionDelay = TimeSpan.FromMilliseconds(300);
        JsonElement op;
        try
        {
            var id = Id(await Json(await PostAsync(b[0], "/api/users/bulk", new { action = "block", userIds = people })));
            for (var i = 0; i < 100 && (await b[0].GetJsonAsync<JsonElement>("/api/operations/" + id)).GetProperty("done").GetInt32() < 3; i++) await Task.Delay(50);
            fx.BlueId.Down = true;
            op = await EndAsync(b[0], id);
        }
        finally
        {
            fx.BlueId.Down = false;
            fx.BlueId.UserActionDelay = TimeSpan.Zero;
        }
        op.GetProperty("state").GetString().Should().Be("PartiallySucceeded");
        var items = op.GetProperty("items").EnumerateArray().ToList();
        items.Select(i => i.GetProperty("key").GetString()).Should().Equal(people);
        var ok = items.TakeWhile(i => i.GetProperty("state").GetString() == "Succeeded").Count();
        ok.Should().BeInRange(3, 7);
        items.Skip(ok).Should().OnlyContain(i => i.GetProperty("state").GetString() == "Failed" && i.GetProperty("code").GetString() != null);
        (op.GetProperty("done").GetInt32(), op.GetProperty("failed").GetInt32()).Should().Be((8, 8 - ok));
        foreach (var p in people) (await fx.AuditCountAsync("user.signin.block", p)).Should().Be(1);
    });

    // ---------- several processes ----------

    private sealed class BreakableScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public volatile bool Broken;

        public IServiceScope CreateScope() => Broken ? throw new InvalidOperationException("the database is away") : inner.CreateScope();
    }

    private static readonly AdminSnapshot Who = new("lease", BlueAdminFixture.TenantA, null, null, null, new HashSet<string>(), "en", "UTC", null, null, false, null, null, null);

    private async Task<Guid> AddOperationAsync(OperationState state)
    {
        var op = new Operation { TenantId = BlueAdminFixture.TenantA, CreatedBy = "lease", StartedBy = "lease", Kind = "user.bulk.block", State = state, Total = 1, Items = [new OperationItem { Key = "k", Label = "l" }] };
        await fx.RunJobAsync<BlueAdminDbContext>(async db => { db.Operations.Add(op); await db.SaveChangesAsync(); });
        return op.Id;
    }

    private async Task<OperationState> StateAsync(Guid id)
    {
        var state = OperationState.Queued;
        await fx.RunJobAsync<BlueAdminDbContext>(async db => state = (await db.Operations.AsNoTracking().SingleAsync(o => o.Id == id)).State);
        return state;
    }

    private OperationQueue Process(IServiceScopeFactory? scopes = null) =>
        new(scopes ?? fx.App.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<OperationQueue>.Instance) { Beat = TimeSpan.FromMilliseconds(200), Lease = TimeSpan.FromSeconds(2) };

    [Fact]
    public async Task Another_process_that_starts_leaves_a_running_operation_alone_and_ends_the_one_whose_process_is_gone()
    {
        var alive = await AddOperationAsync(OperationState.Running);
        var gone = await AddOperationAsync(OperationState.Running);
        using var first = Process();
        await first.StartAsync(CancellationToken.None);
        var end = new TaskCompletionSource();
        first.Enqueue(alive, Who, (_, _, _) => end.Task);
        using var second = Process();
        await second.StartAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromSeconds(4));
        (await StateAsync(alive)).Should().Be(OperationState.Running, "its process still says so");
        (await StateAsync(gone)).Should().Be(OperationState.Interrupted);
        await second.StopAsync(CancellationToken.None);
        end.SetResult();
        await first.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task A_process_that_stops_says_what_it_leaves()
    {
        var id = await AddOperationAsync(OperationState.Running);
        using var queue = Process();
        await queue.StartAsync(CancellationToken.None);
        queue.Enqueue(id, Who, (_, _, ct) => Task.Delay(Timeout.Infinite, ct));
        await Task.Delay(500);
        await queue.StopAsync(CancellationToken.None);
        (await StateAsync(id)).Should().Be(OperationState.Interrupted);
    }

    [Fact]
    public async Task An_operation_whose_end_could_not_be_saved_does_not_stay_running()
    {
        var scopes = new BreakableScopes(fx.App.Services.GetRequiredService<IServiceScopeFactory>());
        using var queue = Process(scopes);
        await queue.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        var id = await AddOperationAsync(OperationState.Running);
        queue.Enqueue(id, Who, (_, _, _) => { scopes.Broken = true; throw new InvalidOperationException("the database is away"); });
        await Task.Delay(1000);
        (await StateAsync(id)).Should().Be(OperationState.Running);
        scopes.Broken = false;
        await Task.Delay(TimeSpan.FromSeconds(4));
        (await StateAsync(id)).Should().Be(OperationState.Interrupted);
        await queue.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task An_unexpected_trouble_with_one_item_is_its_result_and_the_others_get_theirs()
    {
        var before = AmbientAdmin.Current;
        AmbientAdmin.Current = Who;
        try
        {
            using var scope = fx.App.Services.CreateScope();
            var sp = scope.ServiceProvider;
            var items = Enumerable.Range(0, 4).Select(i => new OperationItem { Key = "item" + i, Label = "Item " + i }).ToList();
            var (op, _) = await OperationRunner.StartAsync(sp.GetRequiredService<IBlueAdminDb>(), sp.GetRequiredService<ICurrentAdmin>(), sp.GetRequiredService<IOperationQueue>(), sp.GetRequiredService<ICurrentSessionId>(),
                "user.bulk.block", items, new Dictionary<string, string> { ["test"] = Tag() },
                (_, _, item, _) =>
                {
                    item.State = item.Key == "item1" ? throw new InvalidOperationException("not foreseen") : "Succeeded";
                    return Task.CompletedTask;
                }, CancellationToken.None);
            for (var i = 0; i < 100 && await StateAsync(op.Id) is OperationState.Queued or OperationState.Running; i++) await Task.Delay(100);
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                var row = await db.Operations.AsNoTracking().SingleAsync(o => o.Id == op.Id);
                row.State.Should().Be(OperationState.PartiallySucceeded);
                row.Items.Select(i => i.State).Should().Equal("Succeeded", "Failed", "Succeeded", "Succeeded");
                row.Items[1].Code.Should().Be("internal_error");
            });
        }
        finally
        {
            AmbientAdmin.Current = before;
        }
    }

    // ---------- times with an offset ----------

    [Fact]
    public async Task Times_with_an_offset_are_taken_as_the_instants_they_are()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var at = new DateTimeOffset(2026, 3, 4, 9, 30, 0, TimeSpan.FromHours(7));
        var incident = await PostAsync(op, "/api/operator/incidents", new { service = "MAIL", classification = "Advisory", status = "Resolved", title = En("Offset"), impact = En("x"), affectedTenants = new[] { "nobody" }, startAt = at, publishAt = at });
        await AllOkAsync([incident]);
        (await Json(incident)).GetProperty("startAt").GetDateTimeOffset().Should().Be(at);
        var post = await PostAsync(op, "/api/operator/posts", new { title = En("Offset"), body = En("Body"), category = "PlanForChange", audience = new[] { "nobody" }, publishedAt = at, actBy = at.AddDays(30), rolloutStartAt = at, rolloutEndAt = at.AddDays(9) });
        await AllOkAsync([post]);
        (await Json(post)).GetProperty("publishedAt").GetDateTimeOffset().Should().Be(at);
        var range = "from=" + Uri.EscapeDataString(DateTimeOffset.UtcNow.AddDays(-2).ToOffset(TimeSpan.FromHours(7)).ToString("O")) + "&to=" + Uri.EscapeDataString(DateTimeOffset.UtcNow.AddHours(1).ToOffset(TimeSpan.FromHours(-5)).ToString("O"));
        await AllOkAsync([await a.GetAsync("/api/audit/actions?" + range), await a.GetAsync("/api/health/feedback?" + range), await a.GetAsync("/api/audit/search?" + range)]);
    }
}
