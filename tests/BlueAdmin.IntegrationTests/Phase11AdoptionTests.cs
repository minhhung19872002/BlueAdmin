using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Adoption score (inventory A-082): the products' <c>adoption</c> reports (contract 10.3) merged per category.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11AdoptionTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Scores_only_the_members_of_a_group_when_one_is_chosen()
    {
        // docs/11 M-271: BlueAdmin reads the group's members at BlueID and counts only them.
        var tid = BlueAdminFixture.TenantA;
        fx.Mail.Adoption[tid] = (["communication"], new() { ["g1"] = new() { ["communication"] = 2 }, ["g2"] = new() { ["communication"] = 1 }, ["g9"] = new() { ["communication"] = 4 } });
        fx.Chat.Adoption[tid] = (["communication", "meetings", "teamwork", "mobility"], new() { ["g3"] = new() { ["meetings"] = 1 }, ["g9"] = new() { ["mobility"] = 2 } });
        var group = fx.BlueId.Data.AddGroup(tid, "Adoption " + Guid.NewGuid().ToString("N")[..6]);
        group.Members.Add(("user", "g1"));
        group.Members.Add(("user", "g3"));
        group.Members.Add(("user", "g4"));
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            var d = await a.GetJsonAsync<JsonElement>($"/api/reports/adoption?period=D30&groupId={group.Id}");
            d.GetProperty("people").GetProperty("value").GetInt32().Should().Be(3);
            var cats = d.GetProperty("categories").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!);
            cats["communication"].GetProperty("activeUsers").GetInt32().Should().Be(1, "g1 only — g2 and g9 are not in the group");
            cats["meetings"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            cats["mobility"].GetProperty("activeUsers").GetInt32().Should().Be(0);
            cats["communication"].GetProperty("percent").GetDouble().Should().Be(33.3);
            var whole = await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D30");
            whole.GetProperty("categories").EnumerateArray().Single(c => c.GetProperty("key").GetString() == "communication").GetProperty("activeUsers").GetInt32().Should().Be(3);
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Says_which_product_has_more_activity_than_is_read_and_keeps_no_such_score()
    {
        // The product gives two people a page (contract 10.2) and a hundred pages are read.
        var tid = BlueAdminFixture.TenantA;
        fx.Mail.Adoption[tid] = (["communication"], Enumerable.Range(0, 205).ToDictionary(i => "many" + i.ToString("D3"), _ => new Dictionary<string, int> { ["communication"] = 1 }));
        fx.Chat.Adoption[tid] = (["communication"], new() { ["one"] = new() { ["communication"] = 1 } });
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7");
            d.GetProperty("partial").EnumerateArray().Select(x => x.GetString()).Should().Equal("BlueMail");
            var category = await a.GetJsonAsync<JsonElement>("/api/reports/adoption/communication?period=D7");
            category.GetProperty("products").EnumerateArray().Where(p => p.GetProperty("partial").GetBoolean()).Select(p => p.GetProperty("product").GetString()).Should().Equal("MAIL");
            var people = await a.GetJsonAsync<JsonElement>("/api/reports/active-users/details?period=D7");
            people.GetProperty("products").EnumerateArray().Where(p => p.GetProperty("partial").GetBoolean()).Select(p => p.GetProperty("product").GetString()).Should().Equal("MAIL");
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task A_category_shows_products_frequency_and_groups_of_ten_or_more()
    {
        // docs/11 M-271. A department under ten people is left out, only counted.
        var tid = BlueAdminFixture.TenantA;
        var tag = Guid.NewGuid().ToString("N")[..6];
        string large = "Sales " + tag, small = "Legal " + tag;
        var sales = Enumerable.Range(0, 10).Select(i => fx.BlueId.Data.AddUser(tid, $"sales{i}-{tag}@acme.test", $"Sales {i} {tag}")).ToList();
        var legal = Enumerable.Range(0, 9).Select(i => fx.BlueId.Data.AddUser(tid, $"legal{i}-{tag}@acme.test", $"Legal {i} {tag}")).ToList();
        foreach (var u in sales) u.Department = large;
        sales[9].Department = large.ToUpperInvariant();
        foreach (var u in legal) u.Department = small;
        var reader = fx.BlueId.Data.AddUser(tid, $"category-reader{tag}@acme.test", "Category Reader", "GLOBAL_ADMIN");
        fx.Mail.Adoption[tid] = (["communication"], new() { [sales[0].Id] = new() { ["communication"] = 2 }, [sales[1].Id] = new() { ["communication"] = 5 }, [legal[0].Id] = new() { ["communication"] = 1 } });
        fx.Chat.Adoption[tid] = (["communication", "meetings"], new() { [sales[0].Id] = new() { ["communication"] = 20 }, [sales[2].Id] = new() { ["meetings"] = 3 } });
        try
        {
            using var a = await fx.SignInAsync(reader);
            (await a.GetAsync("/api/reports/adoption/ai?period=D30")).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await a.GetAsync("/api/reports/adoption/communication?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/adoption/communication?period=D30");
            d.GetProperty("activeUsers").GetInt32().Should().Be(3, "a person two products saw counts once");
            var products = d.GetProperty("products").EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!);
            products["MAIL"].GetProperty("activeUsers").GetInt32().Should().Be(3);
            products["CHAT"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            products["DRIVE"].GetProperty("measured").GetBoolean().Should().BeFalse();
            products["DRIVE"].GetProperty("percent").ValueKind.Should().Be(JsonValueKind.Null, "not measured is not zero");
            d.GetProperty("frequency").EnumerateArray().Select(f => f.GetProperty("people").GetInt32()).Should().Equal(1, 1, 0, 1);

            var departments = d.GetProperty("groups").GetProperty("value").EnumerateArray().Single(g => g.GetProperty("attribute").GetString() == "department");
            var group = departments.GetProperty("groups").EnumerateArray().Single(g => g.GetProperty("name").GetString()!.Equals(large, StringComparison.OrdinalIgnoreCase));
            group.GetProperty("people").GetInt32().Should().Be(10, "the same department in other letters is one group");
            group.GetProperty("activeUsers").GetInt32().Should().Be(2);
            group.GetProperty("percent").GetDouble().Should().Be(20);
            departments.GetProperty("hidden").GetInt32().Should().BeGreaterThanOrEqualTo(1);
            var raw = d.GetRawText();
            raw.Should().NotContain(small, "nine people are too few to show");
            raw.Should().NotContain(sales[0].Id).And.NotContain(sales[0].Upn);

            var unmeasured = await a.GetJsonAsync<JsonElement>("/api/reports/adoption/contentCollaboration?period=D30");
            unmeasured.GetProperty("percent").ValueKind.Should().Be(JsonValueKind.Null);
            unmeasured.GetProperty("frequency").GetArrayLength().Should().Be(0);
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
            foreach (var u in sales.Concat(legal).Append(reader)) fx.BlueId.Data.Users.TryRemove(u.Id, out _);
        }
    }

    [Fact]
    public async Task Turning_the_adoption_score_off_hides_its_page_and_stops_reading_it()
    {
        // docs/11 M-215: an organization may turn the adoption score off; the page leaves the navigation and the API refuses it.
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        static bool HasAdoption(JsonElement me) => me.GetProperty("navigation").EnumerateArray()
            .SelectMany(n => n.GetProperty("children").EnumerateArray().Prepend(n)).Any(n => n.GetProperty("key").GetString() == "reports.adoption");
        try
        {
            HasAdoption(await a.GetJsonAsync<JsonElement>("/api/me")).Should().BeTrue();
            var conceal = (await a.GetJsonAsync<JsonElement>("/api/settings/profile")).GetProperty("concealNames").GetBoolean();
            var off = await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { adoptionScore = false });
            off.StatusCode.Should().Be(HttpStatusCode.OK);
            var saved = await off.Content.ReadFromJsonAsync<JsonElement>();
            saved.GetProperty("adoptionScore").GetBoolean().Should().BeFalse();
            saved.GetProperty("concealNames").GetBoolean().Should().Be(conceal, "the other report setting is kept");
            HasAdoption(await a.GetJsonAsync<JsonElement>("/api/me")).Should().BeFalse();
            var refused = await a.GetAsync("/api/reports/adoption?period=D30");
            refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await refused.Content.ReadAsStringAsync()).Should().Contain("adoption_score_off");
            var audit = await a.GetJsonAsync<JsonElement>("/api/audit/actions?action=org.adoptionScore.update");
            audit.GetProperty("items").EnumerateArray().Should().NotBeEmpty();
        }
        finally
        {
            (await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { adoptionScore = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        HasAdoption(await a.GetJsonAsync<JsonElement>("/api/me")).Should().BeTrue();
        (await a.GetAsync("/api/reports/adoption?period=D30")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Active_users_by_person_lists_days_active_in_each_product()
    {
        // docs/11 M-251: the highest category is the days a person was active; the last day only where the product sends it.
        var tid = BlueAdminFixture.TenantA;
        var person = fx.UserAdmin;
        fx.Mail.Adoption[tid] = (["communication"], new() { [person.Id] = new() { ["communication"] = 2 } });
        fx.Mail.LastActivity[tid] = new() { [person.Id] = "2026-12-20" };
        fx.Chat.Adoption[tid] = (["communication", "meetings"], new() { [person.Id] = new() { ["communication"] = 3, ["meetings"] = 5 } });
        // An admin of its own: product reports are cached per admin for 5 minutes, and the other tests set other activity.
        using var a = await fx.SignInAsync(fx.BlueId.Data.AddUser(tid, "activity-reader" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Activity Reader", "GLOBAL_ADMIN"));
        async Task ConcealAsync(bool on) =>
            (await a.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { concealNames = on })).IsSuccessStatusCode.Should().BeTrue();
        try
        {
            await ConcealAsync(false);
            (await a.GetAsync("/api/reports/active-users/details?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/active-users/details?period=D30");
            var row = d.GetProperty("people").GetProperty("value").EnumerateArray().Single(p => p.GetProperty("id").GetString() == person.Id);
            row.GetProperty("displayName").GetString().Should().Be(person.DisplayName);
            row.GetProperty("activity").GetProperty("MAIL").GetProperty("days").GetInt64().Should().Be(2);
            row.GetProperty("activity").GetProperty("MAIL").GetProperty("lastDay").GetString().Should().Be("2026-12-20");
            row.GetProperty("activity").GetProperty("CHAT").GetProperty("days").GetInt64().Should().Be(5);
            row.GetProperty("activity").TryGetProperty("DRIVE", out _).Should().BeFalse();
            var sources = d.GetProperty("products").EnumerateArray().ToDictionary(p => p.GetProperty("product").GetString()!);
            sources["MAIL"].GetProperty("hasLastDay").GetBoolean().Should().BeTrue();
            sources["CHAT"].GetProperty("hasLastDay").GetBoolean().Should().BeFalse();
            sources["DRIVE"].GetProperty("data").GetProperty("code").GetString().Should().Be("report_not_found");

            var csv = await (await a.GetAsync("/api/reports/active-users/details.csv?period=D30")).Content.ReadAsStringAsync();
            var head = csv.Split("\r\n")[0];
            head.Should().Contain("BlueMail active days,BlueMail last activity").And.Contain("BlueChat active days").And.NotContain("BlueDrive", "an empty cell would read as not active");
            csv.Split("\r\n").Single(l => l.Contains(person.Upn, StringComparison.Ordinal)).Should().Contain(",2,2026-12-20,5");

            await ConcealAsync(true);
            var hidden = await a.GetAsync("/api/reports/active-users/details?period=D30");
            var text = await hidden.Content.ReadAsStringAsync();
            text.Should().NotContain(person.Upn).And.NotContain(person.Id);
            (await (await a.GetAsync("/api/reports/active-users/details.csv?period=D30")).Content.ReadAsStringAsync()).Should().NotContain(person.Upn);
        }
        finally
        {
            await ConcealAsync(true);
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Mail.LastActivity.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task The_score_of_a_day_is_kept_once_and_shown_as_history()
    {
        // docs/11 M-270 and M-282. An admin of its own: reports are cached per admin.
        var tid = BlueAdminFixture.TenantA;
        var person = fx.UserAdmin;
        fx.Mail.Adoption[tid] = (["communication"], new() { [person.Id] = new() { ["communication"] = 2 }, ["gone"] = new() { ["communication"] = 0 } });
        try
        {
            using var a = await fx.SignInAsync(fx.BlueId.Data.AddUser(tid, "history-reader" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "History Reader", "GLOBAL_ADMIN"));
            (await a.GetAsync("/api/reports/adoption/history?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var score = (await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7")).GetProperty("score").GetDouble();
            await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7");
            var today = DateTime.UtcNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            var days = (await a.GetJsonAsync<JsonElement>("/api/reports/adoption/history?period=D7")).EnumerateArray().Where(d => d.GetProperty("day").GetString() == today).ToList();
            days.Should().ContainSingle("a day is kept once");
            days[0].GetProperty("score").GetDouble().Should().BeInRange(0, 100);
            days[0].GetProperty("categories").TryGetProperty("contentCollaboration", out _).Should().BeFalse("nobody measures it");
            score.Should().BeInRange(0, 100);

            var monthly = await a.GetJsonAsync<JsonElement>("/api/reports/monthly-active-users");
            monthly.EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL").GetProperty("users").GetInt32().Should().Be(1, "zero days is not active");
            monthly.EnumerateArray().Should().NotContain(p => p.GetProperty("product").GetString() == "DRIVE", "BlueDrive does not say");
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Counts_each_person_once_per_category_across_products_and_pages()
    {
        var tid = BlueAdminFixture.TenantA;
        fx.Mail.Adoption[tid] = (["communication"], new()
        {
            ["u1"] = new() { ["communication"] = 2 }, ["u2"] = new() { ["communication"] = 0 }, ["u4"] = new() { ["communication"] = 5 },
        });
        fx.Chat.Adoption[tid] = (["communication", "meetings", "teamwork", "mobility"], new()
        {
            ["u1"] = new() { ["mobility"] = 1 }, ["u2"] = new() { ["communication"] = 1 }, ["u3"] = new() { ["meetings"] = 4 },
            ["u4"] = new() { ["communication"] = 3 },
        });
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.GetAsync("/api/reports/adoption?period=D90")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var d = await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D30");
            var people = d.GetProperty("people").GetProperty("value").GetInt32();
            people.Should().BeGreaterThan(3);
            var cats = d.GetProperty("categories").EnumerateArray().ToDictionary(c => c.GetProperty("key").GetString()!);
            cats["communication"].GetProperty("activeUsers").GetInt32().Should().Be(3, "u1, u2, u4 — u4 counted once though both products saw them");
            cats["meetings"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            cats["mobility"].GetProperty("activeUsers").GetInt32().Should().Be(1);
            cats["teamwork"].GetProperty("measured").GetBoolean().Should().BeTrue();
            cats["teamwork"].GetProperty("percent").GetDouble().Should().Be(0);
            cats["contentCollaboration"].GetProperty("measured").GetBoolean().Should().BeFalse("BlueDrive does not provide the report yet");
            cats["contentCollaboration"].GetProperty("percent").ValueKind.Should().Be(JsonValueKind.Null);
            cats["communication"].GetProperty("percent").GetDouble().Should().Be(Math.Round(300.0 / people, 1));
            var expected = Math.Round(new[] { 3, 1, 0, 1 }.Average(n => Math.Round(n * 100.0 / people, 1)), 0);
            d.GetProperty("score").GetDouble().Should().Be(expected);
            var drive = d.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("system").GetString() == "DRIVE");
            drive.GetProperty("code").GetString().Should().Be("report_not_found");

            // Technology experience (contract 10.4): BlueChat measures by default, the others do not provide the report.
            var exp = d.GetProperty("experience");
            exp.GetProperty("sessions").GetInt64().Should().Be(600);
            exp.GetProperty("poorSessions").GetInt64().Should().Be(30);
            exp.GetProperty("goodPercent").GetDouble().Should().Be(95);
            exp.GetProperty("products").EnumerateArray().Select(x => x.GetString()).Should().Equal("BlueChat");
            exp.GetProperty("sources").GetArrayLength().Should().Be(0, "a product without the report is not a failure");

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.GetAsync("/api/reports/adoption")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Mail.Experience.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Sums_connection_quality_across_products_and_clamps_bad_numbers()
    {
        var tid = BlueAdminFixture.TenantA;
        // Mail now measures too (contract 10.4); its second day claims more poor sessions than sessions and is clamped.
        fx.Mail.Experience[tid] = [(10, 2), (5, 9), (-3, -1)];
        fx.Chat.Experience[tid] = [(0, 0)];
        // Product reports are cached per admin for five minutes: each step reads as a new admin.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var first = fx.BlueId.Data.AddUser(tid, $"reports-{tag}-1@acme.test", "Reports 1", "GLOBAL_ADMIN");
        var second = fx.BlueId.Data.AddUser(tid, $"reports-{tag}-2@acme.test", "Reports 2", "GLOBAL_ADMIN");
        try
        {
            using var a = await fx.SignInAsync(first);
            var exp = (await a.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7")).GetProperty("experience");
            exp.GetProperty("sessions").GetInt64().Should().Be(15);
            exp.GetProperty("poorSessions").GetInt64().Should().Be(7);
            exp.GetProperty("goodPercent").GetDouble().Should().Be(Math.Round(100 - 700.0 / 15, 1));
            exp.GetProperty("products").EnumerateArray().Select(x => x.GetString()).Should().BeEquivalentTo(["BlueMail", "BlueChat"]);

            fx.Mail.Experience[tid] = [];
            using var b = await fx.SignInAsync(second);
            var none = (await b.GetJsonAsync<JsonElement>("/api/reports/adoption?period=D7")).GetProperty("experience");
            none.GetProperty("goodPercent").ValueKind.Should().Be(JsonValueKind.Null, "no product measured a session");
        }
        finally
        {
            fx.Mail.Experience.TryRemove(tid, out _);
            fx.Chat.Experience.TryRemove(tid, out _);
            fx.BlueId.Data.Users.TryRemove(first.Id, out _);
            fx.BlueId.Data.Users.TryRemove(second.Id, out _);
        }
    }
}
