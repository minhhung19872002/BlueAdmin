using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase6HealthMessagesSupportTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static JsonElement Service(JsonElement health, string key) => health.GetProperty("services").EnumerateArray().Single(s => s.GetProperty("service").GetString() == key);

    [Fact]
    public async Task Probes_show_component_state_and_open_then_close_an_auto_incident_with_emails()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var prefs = await admin.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true });
        prefs.StatusCode.Should().Be(HttpStatusCode.OK, await prefs.Content.ReadAsStringAsync());

        // Contract 1.23 (3.5, B-06): the app token for a product has no scope and names a tenant BlueID serves (/internal/v1/tenants);
        // without the tenant BlueID gives no role and the product refuses. BlueID's row comes from /health/status (B-09).
        lock (fx.Mail.AppCalls) fx.Mail.AppCalls.Clear();
        var reads = fx.BlueId.TenantListReads;
        await ProbeScenarioAsync(admin);
        fx.BlueId.TenantListReads.Should().BeGreaterThan(reads);
        lock (fx.Mail.AppCalls)
        {
            fx.Mail.AppCalls.Should().NotBeEmpty().And.OnlyContain(c => c.Scope == null && fx.BlueId.Data.Tenants.ContainsKey(c.Tid));
        }
        var id = Service(await admin.GetJsonAsync<JsonElement>("/api/health"), "ID").GetProperty("components").EnumerateArray().ToList();
        id.Should().Contain(c => c.GetProperty("key").GetString() == "sign-in" && c.GetProperty("status").GetString() == "Operational");
        await admin.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false });
    }

    [Fact]
    public async Task Admins_choose_the_services_of_incident_emails_and_follow_one_incident()
    {
        // docs/11 M-279 (Customize: services for the page and the emails) and M-280 (email me about this incident's updates).
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var op = await fx.SignInAsync(fx.Operator);
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, healthServices = new[] { "NOPE" } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var saved = await Json(await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, healthServices = new[] { "CHAT" } }));
        saved.GetProperty("healthServices").EnumerateArray().Select(x => x.GetString()).Should().Equal("CHAT");
        var email = saved.GetProperty("email").GetString()!;
        var title = Unique("Watched ");
        async Task<string> OpenAsync(string service, string name, string classification = "Incident") => (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
        {
            service, classification, status = "Investigating",
            title = new Dictionary<string, string> { ["en"] = name }, impact = new Dictionary<string, string> { ["en"] = "Slow." },
            affectedTenants = new[] { BlueAdminFixture.TenantA },
        }))).GetProperty("id").GetString()!;
        string? mail = null, chat = null, advisory = null;
        try
        {
            mail = await OpenAsync("MAIL", title + " mail");
            chat = await OpenAsync("CHAT", title + " chat");
            fx.Emails.To(email).Should().Contain(m => m.Subject.Contains(title + " chat", StringComparison.Ordinal));
            fx.Emails.To(email).Should().NotContain(m => m.Subject.Contains(title + " mail", StringComparison.Ordinal), "MAIL is not among the chosen services");

            // Incidents only: no email about an advisory.
            var kinds = await Json(await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, healthKinds = new[] { "Incident" } }));
            kinds.GetProperty("healthKinds").EnumerateArray().Select(x => x.GetString()).Should().Equal("Incident");
            advisory = await OpenAsync("CHAT", title + " advisory", "Advisory");
            fx.Emails.To(email).Should().NotContain(m => m.Subject.Contains(title + " advisory", StringComparison.Ordinal));
            (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, healthKinds = new[] { "Rumour" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // The message center saves its own settings without touching the chosen services.
            (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true })).StatusCode.Should().Be(HttpStatusCode.OK);
            var watched = await Json(await a.SendAsync(HttpMethod.Put, $"/api/health/incidents/{mail}/watch", new { watch = true }));
            watched.GetProperty("watchedIncidents").EnumerateArray().Select(x => x.GetString()).Should().Equal(mail);
            watched.GetProperty("healthServices").EnumerateArray().Select(x => x.GetString()).Should().Equal("CHAT");
            (await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{mail}/updates", new { status = "ServiceDegraded", text = new Dictionary<string, string> { ["en"] = "Still slow." } }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            fx.Emails.To(email).Should().Contain(m => m.Subject.Contains(title + " mail", StringComparison.Ordinal), "the admin follows this incident");
            (await a.GetJsonAsync<JsonElement>("/api/audit/actions?action=health.incident.watch")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);

            using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
            (await other.SendAsync(HttpMethod.Put, $"/api/health/incidents/{mail}/watch", new { watch = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
            var off = await Json(await a.SendAsync(HttpMethod.Put, $"/api/health/incidents/{mail}/watch", new { watch = false }));
            off.GetProperty("watchedIncidents").GetArrayLength().Should().Be(0);
        }
        finally
        {
            await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false, healthServices = Array.Empty<string>(), healthKinds = Array.Empty<string>() });
            foreach (var id in new[] { mail, chat, advisory }.Where(x => x is not null))
            {
                await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{id}/updates", new { status = "Resolved", text = new Dictionary<string, string> { ["en"] = "Fixed." } });
            }
        }
    }

    [Fact]
    public async Task Posts_are_narrowed_by_when_the_change_happens_and_its_rollout()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var title = Unique("Timing ");
        var now = DateTimeOffset.UtcNow;
        async Task<string> PostAsync(string name, DateTimeOffset? actBy, DateTimeOffset? from, DateTimeOffset? to) => (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new
        {
            title = new Dictionary<string, string> { ["en"] = title + name }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PlanForChange", actBy, rolloutStartAt = from, rolloutEndAt = to,
        }))).GetProperty("id").GetString()!;
        var act = await PostAsync(" act", now.AddDays(5), null, null);
        var rolling = await PostAsync(" rolling", null, now.AddDays(-20), now.AddDays(20));
        var later = await PostAsync(" later", now.AddDays(90), now.AddDays(80), null);
        await PostAsync(" none", null, null, null);
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<List<string?>> FindAsync(string filter) =>
            (await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(title)}&{filter}")).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).ToList();
        string At(int days) => Uri.EscapeDataString(now.AddDays(days).ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        (await FindAsync($"from={At(0)}&to={At(7)}")).Should().BeEquivalentTo([act, rolling]);
        (await FindAsync($"from={At(60)}")).Should().Equal(later);
        (await FindAsync("rollout=RollingOut")).Should().Equal(rolling);
        (await FindAsync("rollout=Scheduled")).Should().Equal(later);
        (await a.SendAsync(HttpMethod.Get, "/api/messages?rollout=Soon")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Posts_are_found_by_message_ID_and_operators_see_how_helpful_they_were()
    {
        // docs/11 M-282 (message ID "MC" + 8 characters) and M-285 ("Was this helpful?", totals for operators).
        using var op = await fx.SignInAsync(fx.Operator);
        var title = Unique("Helpful ");
        var id = (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new
        {
            title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed",
        }))).GetProperty("id").GetString()!;
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var code = "MC" + Guid.Parse(id).ToString("N")[..8].ToUpperInvariant();
        var found = await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={code}");
        found.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetString()).Should().Equal(id);

        (await a.SendAsync(HttpMethod.Put, $"/api/messages/{id}/feedback", new { helpful = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await a.GetJsonAsync<JsonElement>($"/api/messages/{id}")).GetProperty("helpful").GetBoolean().Should().BeTrue();
        using var b = await fx.SignInAsync(fx.OtherTenantAdmin);
        (await b.SendAsync(HttpMethod.Put, $"/api/messages/{id}/feedback", new { helpful = false, notRelevant = true, comment = " We do not use this. " })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await a.SendAsync(HttpMethod.Put, $"/api/messages/{Guid.NewGuid()}/feedback", new { helpful = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var listed = (await op.GetJsonAsync<JsonElement>("/api/operator/posts")).EnumerateArray().Single(p => p.GetProperty("id").GetString() == id);
        listed.GetProperty("helpful").GetInt32().Should().Be(1);
        listed.GetProperty("notHelpful").GetInt32().Should().Be(1);
        listed.GetProperty("notRelevant").GetInt32().Should().Be(1);
        listed.GetProperty("comments").EnumerateArray().Select(c => c.GetString()).Should().Equal(["We do not use this."], "operators read the comment, not who wrote it");
        (await b.SendAsync(HttpMethod.Put, $"/api/messages/{id}/feedback", new { helpful = (bool?)null, notRelevant = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.GetJsonAsync<JsonElement>($"/api/messages/{id}")).GetProperty("notRelevant").GetBoolean().Should().BeFalse("it only goes with a no");
        (await a.SendAsync(HttpMethod.Put, $"/api/messages/{id}/feedback", new { helpful = (bool?)null })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await op.GetJsonAsync<JsonElement>("/api/operator/posts")).EnumerateArray().Single(p => p.GetProperty("id").GetString() == id)
            .GetProperty("helpful").GetInt32().Should().Be(0);
        (await a.GetJsonAsync<JsonElement>("/api/audit/actions?action=messages.feedback")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Office_locations_keep_valid_address_ranges_and_only_global_admins_change_them()
    {
        // docs/11 M-292: Network connectivity › Locations, kept in BlueAdmin.
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        try
        {
            async Task<HttpResponseMessage> Save(AdminBrowser who, object[] locations) => await who.SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations });
            (await Save(a, [new { name = "HQ", subnets = new[] { "10.1.0.0/33" } }])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Save(a, [new { name = "HQ", subnets = new[] { "10.1.0.0/16" } }, new { name = "hq", subnets = Array.Empty<string>() }])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Save(a, [new { name = "A", subnets = new[] { "10.1.0.0/16" } }, new { name = "B", subnets = new[] { "10.1.0.0/16" } }])).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Save(helpdesk, [new { name = "HQ" }])).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            var saved = await Json(await Save(a, [new { name = " HQ ", city = "Hanoi", country = "VN", subnets = new[] { "10.1.0.0/16", "192.168.1.7", "10.1.0.0/16" }, egressRanges = new[] { "2001:db8::/32" } }]));
            var hq = saved.GetProperty("locations").EnumerateArray().Single();
            hq.GetProperty("name").GetString().Should().Be("HQ");
            hq.GetProperty("subnets").EnumerateArray().Select(x => x.GetString()).Should().Equal("10.1.0.0/16", "192.168.1.7/32");
            hq.GetProperty("egressRanges").EnumerateArray().Select(x => x.GetString()).Should().Equal("2001:db8::/32");
            saved.GetProperty("canEdit").GetBoolean().Should().BeTrue();

            var read = await helpdesk.GetJsonAsync<JsonElement>("/api/health/network/locations");
            read.GetProperty("canEdit").GetBoolean().Should().BeFalse();
            read.GetProperty("locations").GetArrayLength().Should().Be(1);
            using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
            (await other.GetJsonAsync<JsonElement>("/api/health/network/locations")).GetProperty("locations").GetArrayLength().Should().Be(0);
            (await a.GetJsonAsync<JsonElement>("/api/audit/actions?action=network.locations.update")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);
        }
        finally
        {
            await a.SendAsync(HttpMethod.Put, "/api/health/network/locations", new { locations = Array.Empty<object>() });
        }
    }

    [Fact]
    public async Task Admins_give_feedback_about_the_admin_center_and_operators_read_it()
    {
        // docs/11 M-018: "Give feedback" at the foot of every page.
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await a.SendAsync(HttpMethod.Post, "/api/feedback", new { rating = 6, text = "x", contactAllowed = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await a.SendAsync(HttpMethod.Post, "/api/feedback", new { text = " ", contactAllowed = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await a.SendAsync(HttpMethod.Post, "/api/feedback", new { text = "x", page = "https://evil.test/", contactAllowed = false })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var text = Unique("Love the search ");
        (await a.SendAsync(HttpMethod.Post, "/api/feedback", new { rating = 4, text, page = "/users", contactAllowed = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var quiet = Unique("Anonymous ");
        (await a.SendAsync(HttpMethod.Post, "/api/feedback", new { text = quiet, contactAllowed = false })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await a.GetAsync("/api/operator/admin-feedback")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var op = await fx.SignInAsync(fx.Operator);
        var list = await op.GetJsonAsync<JsonElement>("/api/operator/admin-feedback");
        var mine = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("text").GetString() == text);
        mine.GetProperty("rating").GetInt32().Should().Be(4);
        mine.GetProperty("page").GetString().Should().Be("/users");
        mine.GetProperty("tenantId").GetString().Should().Be(BlueAdminFixture.TenantA);
        mine.GetProperty("contactEmail").GetString().Should().NotBeNullOrEmpty();
        var anon = list.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("text").GetString() == quiet);
        anon.GetProperty("contactName").ValueKind.Should().Be(JsonValueKind.Null);
        anon.GetProperty("contactEmail").ValueKind.Should().Be(JsonValueKind.Null);
        list.GetProperty("total").GetInt32().Should().BeGreaterThanOrEqualTo(2);
        using var g = await fx.SignInAsync(fx.GlobalAdmin);
        (await g.GetJsonAsync<JsonElement>("/api/audit/actions?action=feedback.submit")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);
    }

    private async Task ProbeScenarioAsync(AdminBrowser admin)
    {
        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        var health = await admin.GetJsonAsync<JsonElement>("/api/health");
        Service(health, "MAIL").GetProperty("components").EnumerateArray().Should().OnlyContain(c => c.GetProperty("status").GetString() == "Operational");
        Service(health, "MAIL").GetProperty("components").EnumerateArray().Select(c => c.GetProperty("key").GetString()).Should().Contain("api");

        fx.Chat.Mode = FakeProductMode.Broken;
        try
        {
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
            await Task.Delay(20);
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        }
        finally
        {
            fx.Chat.Mode = FakeProductMode.Normal;
        }
        health = await admin.GetJsonAsync<JsonElement>("/api/health");
        Service(health, "CHAT").GetProperty("status").GetString().Should().Be("Interrupted");
        var auto = health.GetProperty("open").EnumerateArray().Single(i => i.GetProperty("service").GetString() == "CHAT" && i.GetProperty("autoDetected").GetBoolean());
        auto.GetProperty("title").GetString().Should().Contain("BlueChat");
        fx.Emails.To(fx.GlobalAdmin.Upn).Should().Contain(m => m.Body.Contains("BlueChat", StringComparison.Ordinal));

        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        await Task.Delay(20);
        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        health = await admin.GetJsonAsync<JsonElement>("/api/health");
        health.GetProperty("open").EnumerateArray().Should().NotContain(i => i.GetProperty("service").GetString() == "CHAT" && i.GetProperty("autoDetected").GetBoolean());
        health.GetProperty("history").EnumerateArray().Should().Contain(i => i.GetProperty("id").GetString() == auto.GetProperty("id").GetString());
    }

    [Fact]
    public async Task BlueID_health_status_states_show_on_its_row()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            // Contract 1.23 section 2: 200 healthy/degraded, 503 unhealthy; components carry only a name and a state.
            fx.BlueId.HealthStatus = "degraded";
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
            var row = Service(await admin.GetJsonAsync<JsonElement>("/api/health"), "ID");
            row.GetProperty("components").EnumerateArray().Should().Contain(c => c.GetProperty("key").GetString() == "sign-in" && c.GetProperty("status").GetString() == "Degraded");
            row.GetProperty("components").EnumerateArray().Should().Contain(c => c.GetProperty("key").GetString() == "_reachability" && c.GetProperty("status").GetString() == "Operational");

            fx.BlueId.HealthStatus = "unhealthy";
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
            row = Service(await admin.GetJsonAsync<JsonElement>("/api/health"), "ID");
            row.GetProperty("components").EnumerateArray().Should().Contain(c => c.GetProperty("key").GetString() == "_reachability" && c.GetProperty("status").GetString() == "Interrupted");
            row.GetProperty("status").GetString().Should().Be("Interrupted");
        }
        finally
        {
            fx.BlueId.HealthStatus = "healthy";
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        }
    }

    [Fact]
    public async Task BlueID_down_shows_on_its_own_row_and_is_not_blamed_on_the_products()
    {
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        var health = await admin.GetJsonAsync<JsonElement>("/api/health");
        Service(health, "ID").GetProperty("status").GetString().Should().Be("Operational", "BlueID's discovery answers (B-09 fallback)");

        fx.BlueId.Down = true;
        try
        {
            // Before the fix the probe threw on BlueID's error page and recorded nothing for any service.
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
            await Task.Delay(20);
            await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));

            // One source down never fails the page (principle 4): the list says BlueID is not answering.
            var users = await admin.GetJsonAsync<JsonElement>("/api/users?view=active&top=5");
            users.GetProperty("users").GetProperty("ok").GetBoolean().Should().BeFalse();
            users.GetProperty("users").GetProperty("state").GetString().Should().Be("Unavailable");

            // A product token is asked for the first time here: refreshing at BlueID meets the proxy's HTML 502 page.
            var card = await admin.GetAsync($"/api/users/{Uri.EscapeDataString(fx.PlainUser.Id)}/cards/MAIL");
            var cardBody = await card.Content.ReadAsStringAsync();
            card.StatusCode.Should().Be(HttpStatusCode.OK, cardBody);
            cardBody.Should().Contain("blueid_unreachable");
        }
        finally
        {
            fx.BlueId.Down = false;
        }
        health = await admin.GetJsonAsync<JsonElement>("/api/health");
        Service(health, "ID").GetProperty("status").GetString().Should().Be("Interrupted");
        Service(health, "MAIL").GetProperty("status").GetString().Should().NotBe("Interrupted", "BlueMail was never asked: no token while BlueID is down");
        health.GetProperty("open").EnumerateArray().Should().NotContain(i => i.GetProperty("service").GetString() == "MAIL" && i.GetProperty("autoDetected").GetBoolean());
        var auto = health.GetProperty("open").EnumerateArray().Single(i => i.GetProperty("service").GetString() == "ID" && i.GetProperty("autoDetected").GetBoolean());
        auto.GetProperty("title").GetString().Should().Contain("BlueID");

        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        await Task.Delay(20);
        await fx.RunJobAsync<HealthProbe>(p => p.RunAsync(default));
        health = await admin.GetJsonAsync<JsonElement>("/api/health");
        Service(health, "ID").GetProperty("status").GetString().Should().Be("Operational");
        health.GetProperty("open").EnumerateArray().Should().NotContain(i => i.GetProperty("service").GetString() == "ID" && i.GetProperty("autoDetected").GetBoolean());
    }

    [Fact]
    public async Task Operator_incident_reaches_only_affected_tenants_and_scheduled_ones_wait()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var title = Unique("Mail delays ");
        var created = await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
        {
            service = "ID", classification = "Incident", status = "ServiceDegraded",
            title = new Dictionary<string, string> { ["en"] = title, ["vi"] = "Thư chậm " + title },
            impact = new Dictionary<string, string> { ["en"] = "Mail arrives late." },
            affectedTenants = new[] { BlueAdminFixture.TenantA },
        });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var id = (await Json(created)).GetProperty("id").GetString();
        var scheduled = await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
        {
            service = "MAIL", classification = "Advisory", status = "Investigating", title = new Dictionary<string, string> { ["en"] = title + " later" },
            impact = new Dictionary<string, string> { ["en"] = "x" }, publishAt = DateTimeOffset.UtcNow.AddDays(1),
        });
        scheduled.StatusCode.Should().Be(HttpStatusCode.OK);

        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var health = await a.GetJsonAsync<JsonElement>("/api/health");
        health.GetProperty("open").EnumerateArray().Select(i => i.GetProperty("title").GetString()).Should().Contain(title).And.NotContain(title + " later");
        Service(health, "ID").GetProperty("status").GetString().Should().Be("Degraded");
        (await a.GetAsync($"/api/health/incidents/{id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        using var b = await fx.SignInAsync(fx.OtherTenantAdmin);
        (await b.GetJsonAsync<JsonElement>("/api/health")).GetProperty("open").EnumerateArray().Select(i => i.GetProperty("title").GetString()).Should().NotContain(title);
        (await b.GetAsync($"/api/health/incidents/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var resolved = await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{id}/updates", new { status = "Resolved", text = new Dictionary<string, string> { ["en"] = "Fixed." } });
        resolved.StatusCode.Should().Be(HttpStatusCode.OK);
        var after = await a.GetJsonAsync<JsonElement>("/api/health");
        after.GetProperty("history").EnumerateArray().Should().Contain(i => i.GetProperty("id").GetString() == id);

        (await a.SendAsync(HttpMethod.Post, "/api/operator/incidents", new { service = "MAIL" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Message_center_keeps_each_admins_state_and_respects_audience_and_schedule()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var tag = Unique("Retire ");
        async Task<string> Post(object body) => (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/posts", body))).GetProperty("id").GetString()!;
        var all = await Post(new { title = new Dictionary<string, string> { ["en"] = tag + "all", ["vi"] = tag + "tất cả" }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PlanForChange", services = new[] { "MAIL" }, tags = new[] { "RETIREMENT" }, actBy = DateTimeOffset.UtcNow.AddDays(30) });
        var onlyB = await Post(new { title = new Dictionary<string, string> { ["en"] = tag + "b" }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed", audience = new[] { BlueAdminFixture.TenantB } });
        var later = await Post(new { title = new Dictionary<string, string> { ["en"] = tag + "later" }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed", publishedAt = DateTimeOffset.UtcNow.AddDays(2) });

        using var a = await fx.SignInAsync(fx.UserAdmin);
        var list = await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(tag)}");
        list.GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()).Should().Equal(all);
        var post = await a.GetJsonAsync<JsonElement>($"/api/messages/{all}");
        post.GetProperty("read").GetBoolean().Should().BeTrue();
        (await a.GetAsync($"/api/messages/{onlyB}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await a.GetAsync($"/api/messages/{later}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await a.SendAsync(HttpMethod.Post, "/api/messages/state", new { ids = new[] { all }, archived = true, favorite = true })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await a.GetJsonAsync<JsonElement>($"/api/messages?view=inbox&q={Uri.EscapeDataString(tag)}")).GetProperty("items").GetArrayLength().Should().Be(0);
        (await a.GetJsonAsync<JsonElement>($"/api/messages?view=archived&q={Uri.EscapeDataString(tag)}")).GetProperty("items").GetArrayLength().Should().Be(1);
        (await a.GetJsonAsync<JsonElement>($"/api/messages?view=favorites&tag=RETIREMENT&q={Uri.EscapeDataString(tag)}")).GetProperty("items").GetArrayLength().Should().Be(1);

        using var other = await fx.SignInAsync(fx.GlobalAdmin);
        var theirs = await other.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(tag)}");
        theirs.GetProperty("items")[0].GetProperty("read").GetBoolean().Should().BeFalse();

        var share = await a.SendAsync(HttpMethod.Post, $"/api/messages/{all}/share", new { emails = new[] { "colleague@acme.test" }, note = "FYI" });
        share.StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.Emails.To("colleague@acme.test").Should().Contain(m => m.Body.Contains(tag + "all", StringComparison.Ordinal) && m.Body.Contains("FYI", StringComparison.Ordinal));
    }

    /// <summary>A-071: filters by relevance (the organization's services at BlueID) and by when the change asks for action.</summary>
    [Fact]
    public async Task Message_center_filters_by_relevance_and_timing_of_change()
    {
        // A service the organization has (seats at BlueID) and one it does not.
        var seats = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats;
        string[] products = ["MAIL", "CHAT", "DRIVE", "OFFICE", "SITE"];
        var has = products.First(k => seats.Any(s => s.Key.StartsWith(k.ToLowerInvariant() + ".", StringComparison.Ordinal) && s.Value > 0));
        var lacks = products.First(k => !seats.Any(s => s.Key.StartsWith(k.ToLowerInvariant() + ".", StringComparison.Ordinal) && s.Value > 0));

        using var op = await fx.SignInAsync(fx.Operator);
        var tag = Unique("Relevance ");
        async Task<string> Post(string suffix, string[] services, DateTimeOffset? actBy) => (await Json(await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new
        {
            title = new Dictionary<string, string> { ["en"] = tag + suffix }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PlanForChange", services, actBy,
        }))).GetProperty("id").GetString()!;
        var high = await Post("high", [has], DateTimeOffset.UtcNow.AddDays(10));
        var medium = await Post("medium", [has], null);
        var platform = await Post("platform", [], DateTimeOffset.UtcNow.AddDays(90));
        var low = await Post("low", [lacks], DateTimeOffset.UtcNow.AddDays(-1));

        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<string[]> Ids(string filter) => (await a.GetJsonAsync<JsonElement>($"/api/messages?view=all&q={Uri.EscapeDataString(tag)}&{filter}"))
            .GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetString()!).ToArray();
        (await Ids("relevance=high")).Should().BeEquivalentTo([high]);
        (await Ids("relevance=medium")).Should().BeEquivalentTo([medium, platform], "a platform-wide post concerns everyone");
        (await Ids("relevance=low")).Should().BeEquivalentTo([low]);
        (await Ids("timing=overdue")).Should().BeEquivalentTo([low]);
        (await Ids("timing=soon")).Should().BeEquivalentTo([high]);
        (await Ids("timing=later")).Should().BeEquivalentTo([platform]);
        (await Ids("timing=none")).Should().BeEquivalentTo([medium]);
        (await Ids("relevance=high&timing=later")).Should().BeEmpty();
        (await a.GetAsync("/api/messages?relevance=urgent")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // A suspended subscription keeps its seats at BlueID but the organization no longer has the service.
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        var skus = seats.Keys.Where(k => k.StartsWith(has.ToLowerInvariant() + ".", StringComparison.Ordinal)).ToList();
        foreach (var sku in skus) tenant.SubscriptionStatus[sku] = "SUSPENDED";
        try
        {
            (await Ids("relevance=low")).Should().BeEquivalentTo([high, medium, low]);
        }
        finally
        {
            foreach (var sku in skus) tenant.SubscriptionStatus.TryRemove(sku, out _);
        }
        (await a.GetAsync("/api/messages?timing=yesterday")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Digest_job_sends_new_posts_to_subscribers()
    {
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Daily", services = Array.Empty<string>(), extraEmails = new[] { "team@acme.test" }, incidentEmails = false }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        using var op = await fx.SignInAsync(fx.Operator);
        var title = Unique("Digest ");
        await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new { title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PreventOrFix" });
        // A digest the relay refuses is not lost: its posts go with the next run.
        fx.Emails.Refuses = title;
        try
        {
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
        }
        finally
        {
            fx.Emails.Refuses = null;
        }
        fx.Emails.To("team@acme.test").Should().NotContain(m => m.Body.Contains(title, StringComparison.Ordinal));
        await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
        fx.Emails.To("team@acme.test").Should().Contain(m => m.Body.Contains(title, StringComparison.Ordinal));
        var before = fx.Emails.To("team@acme.test").Count();
        await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
        fx.Emails.To("team@acme.test").Count().Should().Be(before);
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Hourly" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task The_bell_shows_unread_posts_until_they_are_read()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var title = Unique("Bell ");
        var created = await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new { title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "PreventOrFix" });
        var id = (await Json(created)).GetProperty("id").GetString()!;
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var bell = await a.GetJsonAsync<JsonElement>("/api/notifications");
        bell.GetProperty("unreadPosts").GetInt32().Should().BeGreaterThan(0);
        bell.GetProperty("posts").EnumerateArray().Should().Contain(p => p.GetProperty("title").GetString() == title);
        (await a.SendAsync(HttpMethod.Post, "/api/messages/state", new { ids = new[] { id }, read = true })).IsSuccessStatusCode.Should().BeTrue();
        (await a.GetJsonAsync<JsonElement>("/api/notifications")).GetProperty("posts").EnumerateArray().Should().NotContain(p => p.GetProperty("title").GetString() == title);
    }

    [Fact]
    public async Task An_admin_reports_a_service_issue_and_sees_it_under_reported_issues()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        var title = Unique("Calls drop ");
        (await a.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title, description = "x", service = "CHAT", severity = "B", kind = "Outage",
            contact = new { name = "Admin", email = "admin@acme.test" },
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var r = await a.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title, description = "Calls drop after a minute.", service = "CHAT", severity = "B", kind = "ServiceIssue",
            contact = new { name = "Admin", email = "admin@acme.test" },
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        (await Json(r)).GetProperty("kind").GetString().Should().Be("ServiceIssue");
        var issues = await a.GetJsonAsync<JsonElement>("/api/support/requests?status=all&kind=ServiceIssue");
        issues.EnumerateArray().Should().OnlyContain(x => x.GetProperty("kind").GetString() == "ServiceIssue");
        issues.EnumerateArray().Select(x => x.GetProperty("title").GetString()).Should().Contain(title);
        using var op = await fx.SignInAsync(fx.Operator);
        var desk = await op.GetJsonAsync<JsonElement>("/api/operator/support?kind=ServiceIssue");
        desk.ToString().Should().Contain(title, "the operator's desk handles reported issues");
    }

    [Fact]
    public async Task Request_history_filters_on_who_opened_it_and_exports_CSV()
    {
        using var mine = await fx.SignInAsync(fx.HelpdeskAdmin);
        using var other = await fx.SignInAsync(fx.GlobalAdmin);
        var myTitle = Unique("Export mine ");
        var theirTitle = Unique("Export theirs ");
        foreach (var (client, title) in new[] { (mine, myTitle), (other, theirTitle) })
        {
            (await client.SendAsync(HttpMethod.Post, "/api/support/requests", new
            {
                title, description = "History.", service = "MAIL", severity = "C",
                contact = new { name = "Desk, \"A\"", email = "desk@acme.test", preferredLanguage = "en" },
            })).StatusCode.Should().Be(HttpStatusCode.Created);
        }
        var only = await mine.GetJsonAsync<JsonElement>("/api/support/requests?mine=true");
        only.EnumerateArray().Select(x => x.GetProperty("title").GetString()).Should().Contain(myTitle).And.NotContain(theirTitle);

        var csv = await mine.GetAsync("/api/support/requests/export?mine=true");
        csv.StatusCode.Should().Be(HttpStatusCode.OK);
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var text = await csv.Content.ReadAsStringAsync();
        text.Should().StartWith("number,title,service,severity,status,createdAt");
        text.Should().Contain(myTitle).And.NotContain(theirTitle).And.Contain("\"Desk, \"\"A\"\"\"", "values with commas and quotes are quoted");
        (await fx.AuditCountAsync("support.export", "all")).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task An_organization_nudges_support_and_follows_what_became_of_it()
    {
        // docs/11 M-188: Nudged → Acknowledged → Actioned; nudging again after "Acknowledged" keeps it, after "Actioned" starts over.
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        var created = await Json(await a.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title = Unique("Nudge me "), description = "Still waiting.", service = "MAIL", severity = "C",
            contact = new { name = "Helpdesk", email = "helpdesk-contact@acme.test", preferredLanguage = "en" },
        }));
        var id = created.GetProperty("id").GetString();
        created.GetProperty("nudge").ValueKind.Should().Be(JsonValueKind.Null);
        async Task<JsonElement> NudgeAsync(string reason, string? note = null)
        {
            var r = await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason, note });
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            return (await Json(r)).GetProperty("nudge");
        }
        (await Json(await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "Because" }))).GetProperty("code").GetString().Should().Be("nudge_reason_invalid");
        (await Json(await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "Other", note = " " }))).GetProperty("code").GetString().Should().Be("nudge_note_required");
        using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
        (await other.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "NoUpdate" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var op = await fx.SignInAsync(fx.Operator);
        async Task<HttpResponseMessage> StepAsync(string nudge) => await op.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { nudge });
        async Task<bool> WaitsAsync() => (await op.GetJsonAsync<JsonElement>("/api/operator/support?nudged=true")).EnumerateArray().Any(x => x.GetProperty("id").GetString() == id);
        (await StepAsync("Acknowledged")).StatusCode.Should().Be(HttpStatusCode.Conflict, "nobody nudged yet");
        (await WaitsAsync()).Should().BeFalse();

        (await NudgeAsync("NoUpdate")).GetProperty("status").GetString().Should().Be("Nudged");
        (await WaitsAsync()).Should().BeTrue();
        (await StepAsync("Nudged")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "only the organization nudges");
        (await StepAsync("Acknowledged")).StatusCode.Should().Be(HttpStatusCode.OK);
        var again = await NudgeAsync("Other", "The board meets at noon.");
        again.GetProperty("status").GetString().Should().Be("Acknowledged");
        again.GetProperty("count").GetInt32().Should().Be(2);
        (await op.SendAsync(HttpMethod.Post, $"/api/operator/support/{id}/messages", new { body = "Fixed now." })).StatusCode.Should().Be(HttpStatusCode.OK);
        var done = (await a.GetJsonAsync<JsonElement>($"/api/support/requests/{id}")).GetProperty("nudge");
        done.GetProperty("status").GetString().Should().Be("Actioned", "an answer is what the nudge asked for");
        done.GetProperty("timeline").EnumerateArray().Select(e => e.GetProperty("step").GetString()).Should().Equal("Nudged", "Acknowledged", "Nudged", "Actioned");
        done.GetProperty("timeline")[2].GetProperty("note").GetString().Should().Be("The board meets at noon.");
        (await WaitsAsync()).Should().BeFalse();
        (await NudgeAsync("NotSolved")).GetProperty("status").GetString().Should().Be("Nudged");

        (await op.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { status = "Resolved" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var late = await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "NoUpdate" });
        late.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await a.GetJsonAsync<JsonElement>($"/api/support/requests/{id}")).GetProperty("nudge").GetProperty("status").GetString().Should().Be("Actioned", "resolving answers the nudge");
    }

    [Fact]
    public async Task A_nudge_carries_files_and_a_request_goes_to_engineering_and_back()
    {
        // docs/11 M-188: files with a nudge, and "Engineering escalations".
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        async Task<string> CreateAsync() => (await Json(await a.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title = Unique("Escalate me "), description = "Mail is slow.", service = "MAIL", severity = "C",
            contact = new { name = "Helpdesk", email = "helpdesk-contact@acme.test", preferredLanguage = "en" },
        }))).GetProperty("id").GetString()!;
        async Task<string> AttachAsync(string to)
        {
            using var file = new MultipartFormDataContent();
            var content = new ByteArrayContent("log line"u8.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            file.Add(content, "file", "log.txt");
            return (await Json(await a.SendRawAsync(HttpMethod.Post, $"/api/support/requests/{to}/attachments", file))).GetProperty("id").GetString()!;
        }
        var id = await CreateAsync();
        var fileId = await AttachAsync(id);
        (await AttachAsync(id)).Should().Be(fileId, "sent again, it is the same file");
        (await a.GetJsonAsync<JsonElement>("/api/support/requests/" + id)).GetProperty("attachments").GetArrayLength().Should().Be(1);
        var elsewhere = await AttachAsync(await CreateAsync());
        var refused = await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "NoUpdate", attachmentIds = new[] { elsewhere } });
        refused.StatusCode.Should().Be(HttpStatusCode.BadRequest, "a file of another request is not shown here");
        var nudged = await Json(await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/nudge", new { reason = "NoUpdate", attachmentIds = new[] { fileId } }));
        nudged.GetProperty("nudge").GetProperty("timeline")[0].GetProperty("attachmentIds").EnumerateArray().Select(x => x.GetString()).Should().Equal(fileId);

        using var op = await fx.SignInAsync(fx.Operator);
        async Task<HttpResponseMessage> StepAsync(string step, string? reference = null, string? note = null) =>
            await op.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { escalation = new { step, reference, note } });
        async Task<bool> ListedAsync(AdminBrowser c, string url) => (await c.GetJsonAsync<JsonElement>(url)).EnumerateArray().Any(x => x.GetProperty("id").GetString() == id);
        (await StepAsync("Lost")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StepAsync("InProgress")).StatusCode.Should().Be(HttpStatusCode.Conflict, "engineering does not have it yet");
        (await ListedAsync(a, "/api/support/requests?status=escalated")).Should().BeFalse();
        (await StepAsync("Escalated", "ENG-42", "Handed to the mail team.")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await StepAsync("Escalated")).StatusCode.Should().Be(HttpStatusCode.Conflict, "it is there already");
        (await StepAsync("FixPlanned")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await ListedAsync(a, "/api/support/requests?status=escalated")).Should().BeTrue();
        (await ListedAsync(op, "/api/operator/support?escalated=true")).Should().BeTrue();
        var seen = (await a.GetJsonAsync<JsonElement>($"/api/support/requests/{id}")).GetProperty("escalation");
        seen.GetProperty("status").GetString().Should().Be("FixPlanned");
        seen.GetProperty("reference").GetString().Should().Be("ENG-42", "a later step without a reference keeps it");
        seen.GetProperty("timeline")[0].GetProperty("note").GetString().Should().Be("Handed to the mail team.");
        (await a.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { escalation = new { step = "Completed" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await op.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { status = "Resolved" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await a.GetJsonAsync<JsonElement>($"/api/support/requests/{id}")).GetProperty("escalation").GetProperty("status").GetString().Should().Be("Completed", "resolving ends it");
    }

    [Fact]
    public async Task Support_request_flows_between_tenant_and_operator_desk()
    {
        using var a = await fx.SignInAsync(fx.HelpdeskAdmin);
        var title = Unique("Cannot receive mail ");
        var r = await a.SendAsync(HttpMethod.Post, "/api/support/requests", new
        {
            title, description = "Since this morning.", service = "MAIL", severity = "B",
            contact = new { name = "Helpdesk", email = "helpdesk-contact@acme.test", preferredLanguage = "vi" },
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        var req = await Json(r);
        var id = req.GetProperty("id").GetString();
        req.GetProperty("number").GetString().Should().StartWith("BA-");
        req.GetProperty("responseDueAt").GetDateTimeOffset().Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(4), TimeSpan.FromMinutes(2));

        using (var file = new MultipartFormDataContent())
        {
            var content = new ByteArrayContent("log line"u8.ToArray());
            content.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
            file.Add(content, "file", "..\\log.txt");
            var up = await a.SendRawAsync(HttpMethod.Post, $"/api/support/requests/{id}/attachments", file);
            up.StatusCode.Should().Be(HttpStatusCode.Created, await up.Content.ReadAsStringAsync());
            (await Json(up)).GetProperty("fileName").GetString().Should().Be("log.txt");
        }
        using (var bad = new MultipartFormDataContent())
        {
            var exe = new ByteArrayContent([0x4D, 0x5A]);
            exe.Headers.ContentType = new MediaTypeHeaderValue("application/x-msdownload");
            bad.Add(exe, "file", "tool.exe");
            (await Json(await a.SendRawAsync(HttpMethod.Post, $"/api/support/requests/{id}/attachments", bad))).GetProperty("code").GetString().Should().Be("file_type_not_allowed");
        }

        using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
        (await other.GetAsync($"/api/support/requests/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var op = await fx.SignInAsync(fx.Operator);
        var desk = await op.GetJsonAsync<JsonElement>("/api/operator/support?status=open");
        desk.EnumerateArray().Should().Contain(x => x.GetProperty("id").GetString() == id && x.GetProperty("tenantId").GetString() == BlueAdminFixture.TenantA);
        var assigned = await op.SendAsync(HttpMethod.Patch, $"/api/operator/support/{id}", new { assignToMe = true, severity = "A" });
        (await Json(assigned)).GetProperty("assignedToName").GetString().Should().Be("Operator");
        var reply = await op.SendAsync(HttpMethod.Post, $"/api/operator/support/{id}/messages", new { body = "Please send the headers." });
        (await Json(reply)).GetProperty("status").GetString().Should().Be("WaitingCustomer");
        fx.Emails.To("helpdesk-contact@acme.test").Should().Contain(m => m.Body.Contains("Please send the headers.", StringComparison.Ordinal));

        var answer = await a.SendAsync(HttpMethod.Post, $"/api/support/requests/{id}/messages", new { body = "Attached." });
        var thread = await Json(answer);
        thread.GetProperty("status").GetString().Should().Be("InProgress");
        thread.GetProperty("messages").EnumerateArray().Select(m => m.GetProperty("authorSide").GetString()).Should().Equal("Operator", "Customer");
        thread.TryGetProperty("tenantId", out var tid).Should().BeTrue();
        tid.ValueKind.Should().Be(JsonValueKind.Null);

        var session = await op.SendAsync(HttpMethod.Post, $"/api/operator/support/{id}/support-session", new { userId = fx.HelpdeskAdmin.Id, reason = "Check mailbox", minutes = 30 });
        // Contract 1.23 (B-07): /admin/v1/platform/* takes the operator's delegated token; the link opens once, in their own browser.
        session.StatusCode.Should().Be(HttpStatusCode.OK, await session.Content.ReadAsStringAsync());
        (await Json(session)).GetProperty("url").GetString().Should().StartWith(fx.BlueId.Issuer + "support/");

        (await a.GetAsync("/api/operator/support")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var suggestions = await a.GetJsonAsync<JsonElement>("/api/support/suggestions?q=" + Uri.EscapeDataString("receive mail"));
        suggestions.ValueKind.Should().Be(JsonValueKind.Array);

        var overview = await op.GetJsonAsync<JsonElement>("/api/operator/overview");
        overview.GetProperty("openSupport").GetInt32().Should().BeGreaterThan(0);
        overview.GetProperty("tenants").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/platform/tenants with the operator's token (B-07, contract 1.23)");
        overview.GetProperty("tenants").GetProperty("value").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Should().Contain("Acme");
    }

    [Fact]
    public async Task An_operator_gives_an_organization_another_short_name()
    {
        // B-51, BlueID contract 1.80: its own addresses follow the short name, so only an operator changes it.
        var tid = "rn" + Guid.NewGuid().ToString("N")[..8];
        fx.BlueId.Data.Tenants[tid] = new FakeTenant { Id = tid, Name = "Rename " + tid };
        var path = $"/api/operator/tenants/{tid}/slug";
        try
        {
            using var op = await fx.SignInAsync(fx.Operator);
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.SendAsync(HttpMethod.Put, path, new { slug = "new-" + tid })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            foreach (var (slug, status, code) in new[] { ("a--b", 400, "slug_not_an_address"), (" ", 400, "slug_not_an_address"), ("admin", 400, "slug_reserved"), (BlueAdminFixture.TenantA, 409, "tenant_slug_taken") })
            {
                var refused = await op.SendAsync(HttpMethod.Put, path, new { slug });
                ((int)refused.StatusCode).Should().Be(status, slug);
                (await Json(refused)).GetProperty("code").GetString().Should().Be(code);
            }
            var missing = await op.SendAsync(HttpMethod.Put, "/api/operator/tenants/gone/slug", new { slug = "new-" + tid });
            missing.StatusCode.Should().Be(HttpStatusCode.NotFound, "the organization is not there; the call is");
            (await Json(missing)).GetProperty("code").GetString().Should().Be("tenant_not_found");
            var renamed = await op.SendAsync(HttpMethod.Put, path, new { slug = "New-" + tid });
            renamed.StatusCode.Should().Be(HttpStatusCode.OK);
            (await Json(renamed)).GetProperty("formerSlugs")[0].GetString().Should().Be(tid);
            var overview = await op.GetJsonAsync<JsonElement>("/api/operator/overview");
            overview.GetProperty("tenants").GetProperty("value").EnumerateArray().Single(t => t.GetProperty("id").GetString() == tid).GetProperty("slug").GetString().Should().Be("new-" + tid);
        }
        finally
        {
            fx.BlueId.Data.Tenants.TryRemove(tid, out _);
        }
    }
}
