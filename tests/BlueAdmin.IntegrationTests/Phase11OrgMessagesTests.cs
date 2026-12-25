using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>Organizational messages (docs/11 M-273, M-274): written, approved, shown to the right people, counted.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11OrgMessagesTests(BlueAdminFixture fx)
{
    private const string Path = "/api/reports/messages";

    private HttpClient Product(FakeUser member, string acct = "member")
    {
        var c = new HttpClient(fx.Server.CreateHandler()) { BaseAddress = new Uri("https://localhost") };
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fx.BlueId.LauncherToken(member, acct: acct));
        return c;
    }

    private async Task DbAsync(Func<BlueAdminDbContext, Task> work)
    {
        await using var scope = fx.App.Services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>());
    }

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task<List<string>> FeedAsync(HttpClient c, string product = "MAIL", string locale = "en")
    {
        var r = await c.GetAsync($"/api/launcher/messages?product={product}&locale={locale}");
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        r.Headers.CacheControl!.Private.Should().BeTrue();
        return (await Json(r)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("title").GetString()!).ToList();
    }

    private static Dictionary<string, object?> Draft(string title, object[]? groups = null) => new()
    {
        ["title"] = new { en = title, vi = title + " vi" }, ["body"] = new { en = "Body", vi = "Than" }, ["buttonText"] = new { en = "Open", vi = "Mo" }, ["buttonUrl"] = "https://intranet.acme.test/news",
        ["products"] = new[] { "MAIL", "DRIVE" }, ["groups"] = groups ?? [], ["startAt"] = DateTimeOffset.UtcNow.AddMinutes(-5), ["endAt"] = DateTimeOffset.UtcNow.AddDays(3), ["urgent"] = false,
    };

    private static async Task<string> CreateAsync(AdminBrowser b, object draft)
    {
        var r = await b.SendAsync(HttpMethod.Post, Path, draft);
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        return (await Json(r)).GetProperty("id").GetString()!;
    }

    private static async Task<JsonElement> OneAsync(AdminBrowser b, string id) =>
        (await b.GetJsonAsync<JsonElement>(Path)).GetProperty("messages").EnumerateArray().Single(m => m.GetProperty("id").GetString() == id);

    [Fact]
    public async Task A_message_waits_for_approval_then_reaches_its_people_once_and_is_counted()
    {
        var tag = "msg" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var writer = data.AddUser(BlueAdminFixture.TenantA, tag + "w@acme.test", "Writer " + tag);
        writer.AdminRoles.Add("USER_ADMIN");
        var reader = data.AddUser(BlueAdminFixture.TenantA, tag + "r@acme.test", "Reader " + tag);
        using var w = await fx.SignInAsync(writer);
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        using var product = Product(reader);

        var id = await CreateAsync(w, Draft(tag));
        (await FeedAsync(product)).Should().NotContain(tag, "a draft shows to nobody");
        (await w.SendAsync(HttpMethod.Post, $"{Path}/{id}/submit")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await OneAsync(w, id)).GetProperty("status").GetString().Should().Be("PENDING");
        (await FeedAsync(product)).Should().NotContain(tag);
        (await Json(await w.SendAsync(HttpMethod.Put, $"{Path}/{id}", Draft(tag)))).GetProperty("code").GetString().Should().Be("org_message_not_editable");
        (await w.SendAsync(HttpMethod.Post, $"{Path}/{id}/approve", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Sent back with a reason, changed and sent again.
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/reject", new { note = "Shorter" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var back = await OneAsync(w, id);
        (back.GetProperty("status").GetString(), back.GetProperty("decisionNote").GetString()).Should().Be(("REJECTED", "Shorter"));
        (await w.SendAsync(HttpMethod.Put, $"{Path}/{id}", Draft(tag))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await w.SendAsync(HttpMethod.Post, $"{Path}/{id}/submit")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/approve", new { })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await OneAsync(w, id)).GetProperty("status").GetString().Should().Be("ACTIVE");

        (await FeedAsync(product)).Should().Contain(tag);
        (await FeedAsync(product, locale: "vi")).Should().Contain(tag + " vi");
        (await FeedAsync(product, "CHAT")).Should().NotContain(tag, "it was not written for BlueChat");
        using (var other = Product(fx.OtherTenantAdmin)) (await FeedAsync(other)).Should().NotContain(tag);

        Task<HttpResponseMessage> Tell(string what, string where = "MAIL") => product.PostAsJsonAsync($"/api/launcher/messages/{id}/events", new { product = where, @event = what });
        foreach (var e in new[] { "SHOWN", "SHOWN", "CLICKED" }) (await Tell(e)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Tell("SHOWN", "DRIVE")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Tell("SHOWN", "CHAT")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Tell("READ")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var counted = await OneAsync(g, id);
        (counted.GetProperty("shown").GetInt32(), counted.GetProperty("clicked").GetInt32(), counted.GetProperty("dismissed").GetInt32()).Should().Be((1, 1, 0), "people are counted, not views");
        var days = await g.GetJsonAsync<JsonElement>($"{Path}/{id}/activity");
        days.EnumerateArray().Select(d => (d.GetProperty("product").GetString(), d.GetProperty("shown").GetInt32(), d.GetProperty("clicked").GetInt32())).Should().BeEquivalentTo([("MAIL", 1, 1), ("DRIVE", 1, 0)]);

        // Closed in one product: gone from the others too.
        (await Tell("DISMISSED")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await FeedAsync(product)).Should().NotContain(tag);
        (await FeedAsync(product, "DRIVE")).Should().NotContain(tag);
        (await (await g.GetAsync(Path + "/export")).Content.ReadAsStringAsync()).Should().Contain(tag + ",ACTIVE,MAIL DRIVE,");

        var list = await g.GetJsonAsync<JsonElement>(Path);
        list.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL").GetProperty("showsMessages").GetBoolean().Should().BeTrue();

        // What people see is stopped before it is deleted.
        (await Json(await g.SendAsync(HttpMethod.Delete, $"{Path}/{id}"))).GetProperty("code").GetString().Should().Be("org_message_state");
        (await w.SendAsync(HttpMethod.Post, $"{Path}/{id}/cancel")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        using (var someone = Product(fx.PlainUser)) (await FeedAsync(someone)).Should().NotContain(tag);
        (await w.SendAsync(HttpMethod.Delete, $"{Path}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        foreach (var action in new[] { "create", "submit", "reject", "update", "approve", "cancel", "delete" })
            (await fx.AuditCountAsync("orgMessage." + action, id)).Should().BeGreaterThan(0, action);
    }

    [Fact]
    public async Task A_message_can_come_back_after_it_is_closed_and_all_messages_are_counted_together()
    {
        // docs/11 M-273, M-274: objective, frequency, totals per day, and a request nobody decided in time.
        var tag = "rep" + Guid.NewGuid().ToString("N")[..6];
        var reader = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "r@acme.test", "Reader " + tag);
        var writer = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "w@acme.test", "Writer " + tag);
        writer.AdminRoles.Add("USER_ADMIN");
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        using var w = await fx.SignInAsync(writer);
        using var product = Product(reader);
        async Task<JsonElement> TodayAsync() => (await g.GetJsonAsync<JsonElement>(Path + "/activity?days=7")).EnumerateArray().Last();
        var before = await TodayAsync();

        var draft = Draft(tag);
        (draft["objective"], draft["repeatDays"]) = ("SECURITY", 7);
        (await Json(await g.SendAsync(HttpMethod.Post, Path, new Dictionary<string, object?>(draft) { ["objective"] = "FUN" }))).GetProperty("code").GetString().Should().Be("org_message_objective_invalid");
        (await Json(await g.SendAsync(HttpMethod.Post, Path, new Dictionary<string, object?>(draft) { ["repeatDays"] = 3 }))).GetProperty("code").GetString().Should().Be("org_message_repeat_invalid");
        var id = await CreateAsync(g, draft);
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/submit")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await OneAsync(g, id)).GetProperty("objective").GetString().Should().Be("SECURITY");
        Task<HttpResponseMessage> Tell(string what) => product.PostAsJsonAsync($"/api/launcher/messages/{id}/events", new { product = "MAIL", @event = what });
        (await FeedAsync(product)).Should().Contain(tag);
        (await Tell("DISMISSED")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await FeedAsync(product)).Should().NotContain(tag, "a week has not passed");

        async Task ClosedAsync(int daysAgo) => await DbAsync(async db =>
        {
            var at = DateTimeOffset.UtcNow.AddDays(-daysAgo);
            await db.OrgMessageReceipts.Where(x => x.MessageId == Guid.Parse(id)).ExecuteUpdateAsync(s => s.SetProperty(x => x.LastDismissedAt, at));
        });
        await ClosedAsync(8);
        (await FeedAsync(product)).Should().Contain(tag, "it comes back after a week");
        (await Tell("DISMISSED")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await FeedAsync(product)).Should().NotContain(tag, "closed again");
        (await Tell("CLICKED")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await ClosedAsync(8);
        (await FeedAsync(product)).Should().NotContain(tag, "the person already did what it asks");

        var after = await TodayAsync();
        foreach (var k in new[] { "shown", "clicked", "dismissed" })
            (after.GetProperty(k).GetInt32() - before.GetProperty(k).GetInt32()).Should().Be(1, k);
        (await g.GetJsonAsync<JsonElement>(Path + "/activity?days=7")).GetArrayLength().Should().Be(7);
        (await g.GetAsync(Path + "/activity?days=8")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await (await g.GetAsync(Path + "/export")).Content.ReadAsStringAsync()).Should().Contain("1,1,1,100,SECURITY");

        // Nobody decided before it ended: it is the writer's again.
        var late = await CreateAsync(w, Draft(tag + " late"));
        (await w.SendAsync(HttpMethod.Post, $"{Path}/{late}/submit")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await DbAsync(async db =>
        {
            var past = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.OrgMessages.Where(x => x.Id == Guid.Parse(late)).ExecuteUpdateAsync(s => s.SetProperty(x => x.EndAt, past));
        });
        (await OneAsync(w, late)).GetProperty("status").GetString().Should().Be("REJECTED");
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{late}/approve", new { })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await w.SendAsync(HttpMethod.Put, $"{Path}/{late}", Draft(tag + " late"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await w.SendAsync(HttpMethod.Delete, $"{Path}/{late}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/cancel")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await g.SendAsync(HttpMethod.Delete, $"{Path}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task A_message_for_a_group_reaches_only_its_members()
    {
        var tag = "grp" + Guid.NewGuid().ToString("N")[..6];
        var data = fx.BlueId.Data;
        var inside = data.AddUser(BlueAdminFixture.TenantA, tag + "i@acme.test", "Inside " + tag);
        var outside = data.AddUser(BlueAdminFixture.TenantA, tag + "o@acme.test", "Outside " + tag);
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<string> GroupAsync(string name)
        {
            var r = await Json(await g.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = name, type = "SECURITY", membership = "ASSIGNED" }));
            return r.GetProperty("id").GetString()!;
        }
        var (outer, inner) = (await GroupAsync("Outer " + tag), await GroupAsync("Inner " + tag));
        (await g.SendAsync(HttpMethod.Post, $"/api/groups/{outer}/members", new { type = "group", id = inner })).IsSuccessStatusCode.Should().BeTrue();
        (await g.SendAsync(HttpMethod.Post, $"/api/groups/{inner}/members", new { type = "user", id = inside.Id })).IsSuccessStatusCode.Should().BeTrue();

        var id = await CreateAsync(g, Draft(tag, [new { id = outer, name = "Outer " + tag }]));
        // A global admin's own message needs nobody else.
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/submit")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await OneAsync(g, id)).GetProperty("status").GetString().Should().Be("ACTIVE");
        using var a = Product(inside);
        using var b = Product(outside);
        (await FeedAsync(a)).Should().Contain(tag, "a member of a group inside the group");
        (await FeedAsync(b)).Should().NotContain(tag);
        (await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/cancel")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        using var guest = Product(inside, "guest");
        (await guest.GetAsync("/api/launcher/messages?product=MAIL")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_incomplete_or_wrong_message_is_refused()
    {
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<string?> SaveAsync(Action<Dictionary<string, object?>> change)
        {
            var draft = Draft("Refused");
            change(draft);
            var r = await g.SendAsync(HttpMethod.Post, Path, draft);
            if (r.StatusCode != HttpStatusCode.OK) return (await Json(r)).GetProperty("code").GetString();
            var id = (await Json(r)).GetProperty("id").GetString();
            var sent = await g.SendAsync(HttpMethod.Post, $"{Path}/{id}/submit");
            sent.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await g.SendAsync(HttpMethod.Delete, $"{Path}/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            return (await Json(sent)).GetProperty("code").GetString();
        }

        (await SaveAsync(d => d["title"] = new { en = " " })).Should().Be("org_message_text_required");
        (await SaveAsync(d => d["title"] = new { en = new string('x', 61) })).Should().Be("too_long");
        (await SaveAsync(d => d["title"] = new { fr = "Bonjour" })).Should().Be("locale_invalid");
        (await SaveAsync(d => d["buttonUrl"] = "http://acme.test")).Should().Be("url_invalid");
        (await SaveAsync(d => d["products"] = new[] { "FAX" })).Should().Be("product_unknown");
        (await SaveAsync(d => d["endAt"] = DateTimeOffset.UtcNow.AddDays(-1))).Should().Be("org_message_dates_invalid");
        // Kept as drafts, refused when they are sent.
        (await SaveAsync(d => d["body"] = new { en = "Only English" })).Should().Be("org_message_text_required");
        (await SaveAsync(d => d["buttonText"] = new { en = "Open" })).Should().Be("org_message_button_incomplete");
        (await SaveAsync(d => d["products"] = Array.Empty<string>())).Should().Be("org_message_products_required");
        (await SaveAsync(d => { d["startAt"] = DateTimeOffset.UtcNow.AddDays(-3); d["endAt"] = DateTimeOffset.UtcNow.AddDays(-1); })).Should().Be("org_message_ended");
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.GetAsync(Path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
