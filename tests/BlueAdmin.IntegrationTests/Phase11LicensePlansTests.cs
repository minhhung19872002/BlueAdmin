using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Apps inside a license (docs/11 M-060, M-084, M-167; BlueID contract 1.54, B-46) and platform domains (M-195; 1.55, B-48).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11LicensePlansTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Apps_of_a_license_are_turned_off_for_people_and_groups()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var data = fx.BlueId.Data;
        var tenant = data.Tenants[BlueAdminFixture.TenantA];
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var person = data.AddUser(BlueAdminFixture.TenantA, $"plan{tag}@acme.test", "Plan " + tag);
        var group = data.AddGroup(BlueAdminFixture.TenantA, "Plan group " + tag);
        // The other tests of the collection may hold every seat.
        var seatsBefore = tenant.Seats["mail.standard"];
        tenant.Seats["mail.standard"] = 1000;
        tenant.ServicePlans["mail.standard"] = [("mail.webmail", "Webmail"), ("mail.sync", "Phone sync")];
        try
        {
            var seats = (await b.GetJsonAsync<JsonElement>("/api/users/license-options")).GetProperty("seats").GetProperty("value").EnumerateArray().Single(s => s.GetProperty("sku").GetString() == "mail.standard");
            seats.GetProperty("servicePlans").GetArrayLength().Should().Be(2);

            // Turned off with the assignment, then the list is replaced.
            (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/licenses", new { sku = "mail.standard", disabledPlans = new[] { "mail.sync" } })).StatusCode.Should().Be(HttpStatusCode.OK);
            var license = (await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id)).GetProperty("licenses").GetProperty("value")[0];
            license.GetProperty("disabledPlans").EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.sync");
            license.GetProperty("plans").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "mail.webmail").GetProperty("enabled").GetBoolean().Should().BeTrue();
            (await b.SendAsync(HttpMethod.Put, $"/api/users/{person.Id}/licenses/mail.standard", new { disabledPlans = new[] { "mail.webmail" } })).StatusCode.Should().Be(HttpStatusCode.OK);
            person.DisabledPlans["mail.standard"].Should().Equal("mail.webmail");
            (await b.SendAsync(HttpMethod.Put, $"/api/users/{person.Id}/licenses/mail.standard", new { disabledPlans = new[] { "nope" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, $"/api/users/{person.Id}/licenses/chat.standard", new { disabledPlans = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.NotFound);

            // The same for a group.
            (await b.SendAsync(HttpMethod.Post, $"/api/groups/{group.Id}/licenses", new { sku = "mail.standard", disabledPlans = new[] { "mail.sync" } })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await b.GetJsonAsync<JsonElement>("/api/groups/" + group.Id)).GetProperty("licensePlans")[0].GetProperty("disabledPlans")[0].GetString().Should().Be("mail.sync");
            (await b.SendAsync(HttpMethod.Put, $"/api/groups/{group.Id}/licenses/mail.standard", new { disabledPlans = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.OK);
            group.DisabledPlans["mail.standard"].Should().BeEmpty();

            // A new person, and several people at once.
            var created = await b.SendAsync(HttpMethod.Post, "/api/users", new
            {
                userNameLocalPart = "new" + tag, domain = "acme.test", displayName = "New " + tag, licenses = new[] { "mail.standard" },
                disabledPlans = new Dictionary<string, string[]> { ["mail.standard"] = ["mail.sync"] }, password = new { mode = "auto", forceChange = true },
            });
            created.StatusCode.Should().Be(HttpStatusCode.Created, await created.Content.ReadAsStringAsync());
            data.ByUpn($"new{tag}@acme.test").DisabledPlans["mail.standard"].Should().Equal("mail.sync");
            var other = data.AddUser(BlueAdminFixture.TenantA, $"bulk{tag}@acme.test", "Bulk " + tag);
            (await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "assignLicense", userIds = new[] { other.Id }, sku = "mail.standard", disabledPlans = new[] { "mail.webmail", "mail.sync" } })).StatusCode.Should().Be(HttpStatusCode.Accepted);
            for (var i = 0; i < 40 && !other.DisabledPlans.ContainsKey("mail.standard"); i++) await Task.Delay(250);
            other.DisabledPlans["mail.standard"].Should().Equal("mail.webmail", "mail.sync");

            foreach (var (action, id) in new[] { ("license.plans", person.Id), ("group.license.plans", group.Id) })
                (await fx.AuditCountAsync(action, id)).Should().BeGreaterThan(0, action);
            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.SendAsync(HttpMethod.Put, $"/api/users/{person.Id}/licenses/mail.standard", new { disabledPlans = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            tenant.ServicePlans.Clear();
            tenant.Seats["mail.standard"] = seatsBefore;
            foreach (var u in data.Users.Values.Where(u => u.Upn.Contains(tag, StringComparison.Ordinal))) data.Users.TryRemove(u.Id, out _);
            data.Groups.TryRemove(group.Id, out _);
        }
    }

    [Fact]
    public async Task Platform_domains_are_added_made_fallback_and_take_the_place_of_a_removed_default()
    {
        var tag = "p" + Guid.NewGuid().ToString("N")[..7];
        var data = fx.BlueId.Data;
        var tenant = data.Tenants[BlueAdminFixture.TenantA];
        var before = tenant.Domains.ToList();
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        (await b.GetJsonAsync<JsonElement>("/api/domains")).GetProperty("platform").ValueKind.Should().Be(JsonValueKind.Null, "the platform gives none");
        data.PlatformSuffix = "blue.example";
        try
        {
            async Task<string?> CodeAsync(HttpMethod m, string path, object? body, HttpStatusCode status)
            {
                var r = await b.SendAsync(m, path, body);
                var text = await r.Content.ReadAsStringAsync();
                r.StatusCode.Should().Be(status, text);
                return text.Length == 0 ? null : JsonDocument.Parse(text).RootElement is var e && e.TryGetProperty("code", out var c) ? c.GetString() : null;
            }

            (await CodeAsync(HttpMethod.Post, "/api/domains/platform", new { name = "not a name" }, HttpStatusCode.BadRequest)).Should().Be("slug_invalid");
            (await CodeAsync(HttpMethod.Post, "/api/domains/platform", new { name = "admin" }, HttpStatusCode.BadRequest)).Should().Be("slug_reserved");
            await CodeAsync(HttpMethod.Post, "/api/domains/platform", new { name = tag + "a" }, HttpStatusCode.OK);
            await CodeAsync(HttpMethod.Post, "/api/domains/platform", new { name = tag + "b" }, HttpStatusCode.OK);
            var (first, second) = ($"{tag}a.blue.example", $"{tag}b.blue.example");
            var list = await b.GetJsonAsync<JsonElement>("/api/domains");
            list.GetProperty("platform").GetProperty("used").GetInt32().Should().Be(2);
            var row = list.GetProperty("domains").GetProperty("value").EnumerateArray().Single(d => d.GetProperty("name").GetString() == first);
            row.GetProperty("isFallback").GetBoolean().Should().BeTrue();
            row.GetProperty("verified").GetBoolean().Should().BeTrue();

            (await CodeAsync(HttpMethod.Delete, "/api/domains/" + first, null, HttpStatusCode.Conflict)).Should().Be("domain_is_fallback");
            (await CodeAsync(HttpMethod.Post, "/api/domains/acme.test/fallback", null, HttpStatusCode.UnprocessableEntity)).Should().Be("domain_not_platform");
            await CodeAsync(HttpMethod.Post, $"/api/domains/{second}/fallback", null, HttpStatusCode.OK);
            tenant.FallbackDomain.Should().Be(second);

            await CodeAsync(HttpMethod.Post, $"/api/domains/{first}/default", null, HttpStatusCode.OK);
            (await CodeAsync(HttpMethod.Delete, "/api/domains/" + first, null, HttpStatusCode.UnprocessableEntity)).Should().Be("domain_is_default");
            await CodeAsync(HttpMethod.Delete, $"/api/domains/{first}?useFallback=true", null, HttpStatusCode.NoContent);
            tenant.Domains.Single(d => d.IsDefault).Name.Should().Be(second);
            (await fx.AuditCountAsync("domain.platform.add", tag + "a")).Should().BeGreaterThan(0);
            (await fx.AuditCountAsync("domain.fallback", second)).Should().BeGreaterThan(0);
        }
        finally
        {
            data.PlatformSuffix = null;
            tenant.PlatformDomains.Clear();
            tenant.FallbackDomain = null;
            tenant.Domains.Clear();
            tenant.Domains.AddRange(before);
        }
    }
}
