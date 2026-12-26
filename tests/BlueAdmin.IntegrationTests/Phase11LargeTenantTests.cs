using System.Net;
using System.Text.Json;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Support;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.IntegrationTests;

/// <summary>What a page reads and sends does not grow with everything the organization has: rows and calls are counted, not time.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11LargeTenantTests(BlueAdminFixture fx)
{
    private static LocalizedText En(string text) => new() { ["en"] = text };

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private async Task WithTenantAsync(Func<string, FakeUser, Task> run)
    {
        var tenant = "tenant-" + Guid.NewGuid().ToString("N")[..8];
        fx.BlueId.Data.AddTenant(tenant, "Large", tenant + ".test");
        var admin = fx.BlueId.Data.AddUser(tenant, "admin@" + tenant + ".test", "Large Admin", "GLOBAL_ADMIN");
        try
        {
            await run(tenant, admin);
        }
        finally
        {
            foreach (var u in fx.BlueId.Data.Users.Values.Where(u => u.TenantId == tenant).ToList()) fx.BlueId.Data.Users.TryRemove(u.Id, out _);
            fx.BlueId.Data.Tenants.TryRemove(tenant, out _);
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                await db.SupportRequests.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.Posts.Where(x => x.CreatedBy == tenant).ExecuteDeleteAsync();
                await db.Incidents.Where(x => x.CreatedBy == tenant).ExecuteDeleteAsync();
            });
        }
    }

    [Fact]
    public Task The_bell_and_the_message_center_read_the_text_of_the_posts_they_show_only() => WithTenantAsync(async (tenant, admin) =>
    {
        // Milliseconds apart: posts of other tests are for everyone and must not come between.
        var now = DateTimeOffset.UtcNow;
        Post New(int i, List<string>? audience) => new() { CreatedBy = tenant, Title = En($"Post {i}"), Body = En($"Text {i}"), PublishedAt = now.AddMilliseconds(-i), Audience = audience };
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.Posts.AddRange(Enumerable.Range(0, 60).Select(i => New(i, [tenant])));
            db.Posts.AddRange(Enumerable.Range(100, 60).Select(i => New(i, ["another-tenant"])));
            await db.SaveChangesAsync();
        });
        using var b = await fx.SignInAsync(admin);
        using var sql = new SqlReads();
        foreach (var url in new[] { "/api/notifications", "/api/messages?view=unread&top=5" })
        {
            sql.Clear();
            (await b.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.OK);
            var reads = sql.Of("messages.posts");
            reads.Where(r => r.Sql.Contains("p.body", StringComparison.Ordinal)).Sum(r => r.Rows).Should().Be(5, url);
        }

        sql.Clear();
        var list = await b.GetJsonAsync<JsonElement>("/api/messages?view=all&top=5");
        list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("body").GetString()).Should().Equal("Text 0", "Text 1", "Text 2", "Text 3", "Text 4");
        list.GetProperty("total").GetInt32().Should().Be(sql.Of("messages.posts").Max(r => r.Rows), "posts for other organizations are not read");

        // Marking a few reads none of them, and a post for another organization is still refused.
        var ids = list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()).ToList();
        sql.Clear();
        (await b.SendAsync(HttpMethod.Post, "/api/messages/state", new { ids, read = true })).IsSuccessStatusCode.Should().BeTrue();
        sql.Of("messages.posts").Sum(r => r.Rows).Should().Be(1, "one count");
        Guid other = default;
        await fx.RunJobAsync<BlueAdminDbContext>(async db => other = await db.Posts.Where(p => p.CreatedBy == tenant && p.PublishedAt < now.AddMilliseconds(-99)).Select(p => p.Id).FirstAsync());
        (await b.SendAsync(HttpMethod.Post, "/api/messages/state", new { ids = new[] { other }, read = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    });

    [Fact]
    public Task Service_health_lists_incidents_without_their_text_and_an_opened_one_has_it() => WithTenantAsync(async (tenant, admin) =>
    {
        var now = DateTimeOffset.UtcNow;
        Incident New(string title, List<string> tenants) => new()
        {
            CreatedBy = tenant, Service = "MAIL", Title = En(title), Impact = En("Impact"), Status = IncidentStatus.Investigating, StartAt = now.AddHours(-2), AffectedTenants = tenants,
            Updates = [new IncidentUpdate { At = now.AddHours(-1), Text = En("Looking"), Status = IncidentStatus.Investigating }],
        };
        var mine = New("Mine", [tenant, "another-tenant"]);
        var others = New("Others", ["another-tenant"]);
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.Incidents.AddRange(mine, others);
            await db.SaveChangesAsync();
        });
        using var b = await fx.SignInAsync(admin);
        using var op = await fx.SignInAsync(fx.Operator);
        foreach (var (who, list, one) in new[] { (b, "/api/health", "/api/health/incidents/"), (op, "/api/operator/incidents", "/api/operator/incidents/") })
        {
            var open = (await who.GetJsonAsync<JsonElement>(list)).GetProperty("open").EnumerateArray().ToList();
            var row = open.Single(i => i.GetProperty("id").GetGuid() == mine.Id);
            (row.GetProperty("impact").ValueKind, row.GetProperty("updates").ValueKind).Should().Be((JsonValueKind.Null, JsonValueKind.Null), list);
            row.GetProperty("lastUpdatedAt").GetDateTimeOffset().Should().BeCloseTo(now.AddHours(-1), TimeSpan.FromSeconds(1));
            open.Any(i => i.GetProperty("id").GetGuid() == others.Id).Should().Be(who == op, list);
            var opened = await who.GetJsonAsync<JsonElement>(one + mine.Id);
            opened.GetProperty("impact").GetString().Should().Be("Impact");
            opened.GetProperty("updates").EnumerateArray().Single().GetProperty("text").GetString().Should().Be("Looking");
        }
        (await b.GetAsync("/api/operator/incidents/" + mine.Id)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    });

    [Fact]
    public Task Support_lists_leave_out_the_description_and_the_overview_counts_in_the_database() => WithTenantAsync(async (tenant, admin) =>
    {
        var now = DateTimeOffset.UtcNow;
        SupportRequest New(int i) => new()
        {
            TenantId = tenant, CreatedBy = admin.Id, Number = $"G-{tenant}-{i}", Title = $"{tenant} {i}", Description = "Long text", Service = "MAIL",
            Kind = i < 3 ? SupportKind.Commercial : SupportKind.Technical, ResponseDueAt = now.AddDays(i < 5 ? -1 : 1),
        };
        using var op = await fx.SignInAsync(fx.Operator);
        var before = await op.GetJsonAsync<JsonElement>("/api/operator/overview");
        var first = New(0);
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.SupportRequests.AddRange(Enumerable.Range(1, 19).Select(New).Prepend(first));
            await db.SaveChangesAsync();
        });
        using var b = await fx.SignInAsync(admin);
        foreach (var (who, url) in new[] { (b, "/api/support/requests"), (op, "/api/operator/support") })
        {
            var rows = (await who.GetJsonAsync<JsonElement>(url + "?q=" + tenant)).EnumerateArray().ToList();
            rows.Should().NotBeEmpty().And.OnlyContain(r => r.GetProperty("description").ValueKind == JsonValueKind.Null, url);
            (await who.GetJsonAsync<JsonElement>(url + "/" + first.Id)).GetProperty("description").GetString().Should().Be("Long text");
        }

        using var sql = new SqlReads();
        var after = await op.GetJsonAsync<JsonElement>("/api/operator/overview");
        int Added(string name) => after.GetProperty(name).GetInt32() - before.GetProperty(name).GetInt32();
        (Added("openPurchaseRequests"), Added("openSupport"), Added("overdueSupport")).Should().Be((3, 17, 5));
        sql.Of("support.requests").Should().HaveCount(3).And.OnlyContain(r => r.Rows == 1);
    });

    [Fact]
    public Task An_audit_export_asks_a_source_once_per_page_of_the_busiest_one() => WithTenantAsync(async (_, admin) =>
    {
        // Three products as busy as each other, over a period of their own.
        var from = new DateTimeOffset(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);
        const int each = 1000;
        var products = new[] { fx.Mail, fx.Chat, fx.Drive };
        foreach (var p in products) p.AuditLog.AddRange(Enumerable.Range(0, each).Select(i => new FakeProduct.FakeAuditEntry($"large-{p.Key}-{i}", from.AddMinutes(i), "settings.update", $"large-{p.Key}-{i}")));
        try
        {
            using var b = await fx.SignInAsync(admin);
            var csv = "";
            var calls = await fx.Calls.DuringAsync(async () => csv = await b.Client.GetStringAsync("/api/audit/search/export.csv?from=2001-01-01T00:00:00Z&to=2001-01-10T00:00:00Z"));
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Where(l => l.Contains("large-", StringComparison.Ordinal)).Should().HaveCount(3 * each).And.OnlyHaveUniqueItems();
            // 1000 entries at 400 a time are three readings; 400 entries of all sources together at a time were eight.
            calls.Count(c => c.Path == "/blueadmin/v1/audit").Should().Be(3 * products.Length);
        }
        finally
        {
            foreach (var p in products) p.AuditLog.RemoveAll(a => a.Id.StartsWith("large-", StringComparison.Ordinal));
        }
    });

    [Fact]
    public Task The_usage_tab_finds_someone_far_down_a_report_and_says_when_it_did_not_read_to_the_end() => WithTenantAsync(async (tenant, admin) =>
    {
        var people = Enumerable.Range(0, 120).Select(i => fx.BlueId.Data.AddUser(tenant, $"person{i:D3}@{tenant}.test", $"Person {i:D3}")).ToList();
        fx.Mail.UsagePage = 1;
        try
        {
            using var b = await fx.SignInAsync(admin);
            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = false })).StatusCode.Should().Be(HttpStatusCode.OK);
            async Task<JsonElement> Of(FakeUser u) => (await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/usage?period=D7")).GetProperty("products").EnumerateArray()
                .Single(p => p.GetProperty("product").GetString() == "MAIL").GetProperty("reports").GetProperty("value").EnumerateArray().Single(r => r.GetProperty("name").GetString() == "usage");
            var found = await Of(people[50]);
            (found.GetProperty("row").ValueKind, found.GetProperty("partial").GetBoolean()).Should().Be((JsonValueKind.Object, false));
            var beyond = await Of(people[119]);
            (beyond.GetProperty("row").ValueKind, beyond.GetProperty("partial").GetBoolean()).Should().Be((JsonValueKind.Null, true));
        }
        finally
        {
            fx.Mail.UsagePage = int.MaxValue;
        }
    });

    [Fact]
    public Task Recent_probe_results_have_an_index() => fx.RunJobAsync<BlueAdminDbContext>(async db =>
    {
        // The other index starts with the service, which neither the health page nor the clean-up names.
        var indexes = await db.Database.SqlQueryRaw<string>("SELECT indexdef AS \"Value\" FROM pg_indexes WHERE schemaname = 'health' AND tablename = 'probe_results'").ToListAsync();
        indexes.Should().Contain(i => i.EndsWith("(checked_at)", StringComparison.Ordinal));
    });
}
