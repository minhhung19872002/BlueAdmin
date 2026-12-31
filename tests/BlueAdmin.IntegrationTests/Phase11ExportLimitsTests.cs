using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Groups;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Domain.Support;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>What BlueAdmin leaves out is said, never silent: exports past their limit, ownerless groups past the first ones, emails that did not go.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ExportLimitsTests(BlueAdminFixture fx)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static async Task ShouldBeRefusedAsync(HttpResponseMessage r, string code)
    {
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(r)).GetProperty("code").GetString().Should().Be(code);
    }

    /// <summary>Product and BlueID answers are cached per admin: one of their own sees none of another test's.</summary>
    private FakeUser OwnAdmin(string tenant = BlueAdminFixture.TenantA)
    {
        var tag = Tag();
        return fx.BlueId.Data.AddUser(tenant, $"limits-{tag}@acme.test", "Limits " + tag, "GLOBAL_ADMIN");
    }

    [Fact]
    public async Task An_export_with_more_people_or_groups_than_one_file_takes_is_refused_not_cut()
    {
        var tag = "Many" + Tag();
        fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "@acme.test", tag);
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag);
        group.Owners.Add(fx.UserAdmin.Id);
        using var b = await fx.SignInAsync(OwnAdmin());
        var before = (await fx.AuditCountAsync("user.export", "active"), await fx.AuditCountAsync("group.export", "all"));
        fx.BlueId.Data.EndlessLists = true;
        try
        {
            await ShouldBeRefusedAsync(await b.GetAsync($"/api/users/export?view=active&search={tag}&columns=id"), "export_too_many_rows");
            await ShouldBeRefusedAsync(await b.GetAsync($"/api/groups/export?search={tag}"), "export_too_many_rows");
            // A BlueID before contract 1.90 hands out the owned group too, page after page.
            fx.BlueId.Before190 = true;
            await ShouldBeRefusedAsync(await b.GetAsync($"/api/groups/export?ownerless=true&search={tag}"), "export_too_many_rows");
        }
        finally
        {
            fx.BlueId.Data.EndlessLists = fx.BlueId.Before190 = false;
            fx.BlueId.Data.Groups.TryRemove(group.Id, out _);
        }
        (await fx.AuditCountAsync("user.export", "active"), await fx.AuditCountAsync("group.export", "all")).Should().Be(before, "nothing was exported");
    }

    [Fact]
    public async Task An_export_of_contacts_or_feedback_that_does_not_end_is_refused_not_cut()
    {
        using var b = await fx.SignInAsync(OwnAdmin());
        var address = $"many.{Tag()}@partner.example";
        (await b.SendAsync(HttpMethod.Post, "/api/contacts/import", new { csv = $"displayName,email\r\nMany,{address}\r\n" })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.Mail.EndlessContacts = fx.Mail.EndlessFeedback = true;
        try
        {
            await ShouldBeRefusedAsync(await b.GetAsync("/api/contacts/export"), "export_too_many_rows");
            await ShouldBeRefusedAsync(await b.GetAsync("/api/health/feedback/export?service=MAIL"), "export_too_large");
        }
        finally
        {
            fx.Mail.EndlessContacts = fx.Mail.EndlessFeedback = false;
        }
    }

    [Fact]
    public async Task The_active_users_export_is_refused_when_a_products_activity_was_not_read_to_the_end()
    {
        var tid = BlueAdminFixture.TenantA;
        // The fake gives two people a page: one page more than BlueAdmin reads.
        fx.Mail.Adoption[tid] = (["communication"], Enumerable.Range(0, 202).ToDictionary(i => "nobody-" + i, _ => new Dictionary<string, int> { ["communication"] = 1 }));
        fx.Chat.Adoption[tid] = (["communication"], []);
        try
        {
            using var b = await fx.SignInAsync(OwnAdmin());
            await ShouldBeRefusedAsync(await b.GetAsync("/api/reports/active-users/details.csv?period=D30"), "export_too_large");
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(tid, out _);
            fx.Chat.Adoption.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task The_support_history_export_has_the_requests_past_the_ones_the_page_lists()
    {
        var tenant = "tenant-" + Tag();
        fx.BlueId.Data.AddTenant(tenant, "History", tenant + ".test");
        var admin = fx.BlueId.Data.AddUser(tenant, "admin@" + tenant + ".test", "History Admin", "GLOBAL_ADMIN");
        try
        {
            using (var scope = fx.App.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>();
                db.SupportRequests.AddRange(Enumerable.Range(0, 501).Select(i => new SupportRequest { TenantId = tenant, CreatedBy = admin.Id, Number = $"T-{tenant}-{i}", Title = "Request " + i, Service = "MAIL" }));
                await db.SaveChangesAsync();
            }
            using var b = await fx.SignInAsync(admin);
            var csv = await (await b.GetAsync("/api/support/requests/export")).Content.ReadAsStringAsync();
            csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Should().HaveCount(502, "the header and every request");
        }
        finally
        {
            fx.BlueId.Data.Users.TryRemove(admin.Id, out _);
            fx.BlueId.Data.Tenants.TryRemove(tenant, out _);
        }
    }

    [Fact]
    public async Task Ownerless_groups_past_the_first_ones_are_found_page_by_page()
    {
        var tag = "Scan" + Tag();
        var made = new List<FakeGroup>();
        FakeGroup Add(string name, bool owned)
        {
            var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " " + name);
            if (owned) g.Owners.Add(fx.UserAdmin.Id);
            made.Add(g);
            return g;
        }

        try
        {
            var first = Add("a", false);
            for (var i = 0; i < ListGroups.OwnerlessStep; i++) Add($"m{i:D3}", true);
            var last = Add("z", false);
            using var b = await fx.SignInAsync(OwnAdmin());
            fx.BlueId.Before190 = true;
            async Task<(List<string?> Ids, string? Next)> PageAsync(string? cursor)
            {
                var d = await b.GetJsonAsync<JsonElement>($"/api/groups?ownerless=true&search={tag}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
                return (d.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).ToList(), d.GetProperty("nextCursor").GetString());
            }

            var one = await PageAsync(null);
            one.Ids.Should().Equal(first.Id);
            one.Next.Should().NotBeNull("there are groups that were not looked at");
            var two = await PageAsync(one.Next);
            two.Ids.Should().Equal(last.Id);
            two.Next.Should().BeNull();

            var csv = await (await b.GetAsync($"/api/groups/export?ownerless=true&search={tag}")).Content.ReadAsStringAsync();
            csv.Should().Contain(first.Id).And.Contain(last.Id);

            // A first page without any goes on looking: "no groups" would read as "every group has an owner".
            first.Owners.Add(fx.UserAdmin.Id);
            await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA);
            (await PageAsync(null)).Ids.Should().Equal(last.Id);

            // BlueID 1.90 (B-62) hands out only the groups without an owner: nothing is left to look through, and one group's owners are read.
            fx.BlueId.Before190 = false;
            await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA);
            fx.BlueId.OwnerReads.Clear();
            var filtered = await PageAsync(null);
            filtered.Ids.Should().Equal(last.Id);
            filtered.Next.Should().BeNull();
            fx.BlueId.OwnerReads.Where(id => made.Any(g => g.Id == id)).Should().Equal(last.Id);
        }
        finally
        {
            fx.BlueId.Before190 = false;
            foreach (var g in made) fx.BlueId.Data.Groups.TryRemove(g.Id, out _);
        }
    }

    [Fact]
    public async Task An_incident_email_that_did_not_go_is_sent_by_the_next_run_and_given_up_after_two_days()
    {
        using var a = await fx.SignInAsync(OwnAdmin());
        using var op = await fx.SignInAsync(fx.Operator);
        var box = $"incidents-{Tag()}@acme.test";
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = true, extraEmails = new[] { box } })).StatusCode.Should().Be(HttpStatusCode.OK);
        async Task<(string Id, string Title)> OpenRefusedAsync()
        {
            var title = "Refused " + Tag();
            fx.Emails.Refuses = title;
            var created = await op.SendAsync(HttpMethod.Post, "/api/operator/incidents", new
            {
                service = "MAIL", classification = "Incident", status = "Investigating", affectedTenants = new[] { BlueAdminFixture.TenantA },
                title = new Dictionary<string, string> { ["en"] = title }, impact = new Dictionary<string, string> { ["en"] = "Slow." },
            });
            created.IsSuccessStatusCode.Should().BeTrue(await created.Content.ReadAsStringAsync());
            return ((await Json(created)).GetProperty("id").GetString()!, title);
        }

        int Received(string title) => fx.Emails.To(box).Count(m => m.Subject.Contains(title, StringComparison.Ordinal) || m.Body.Contains(title, StringComparison.Ordinal));
        var opened = new List<string>();
        try
        {
            var (id, title) = await OpenRefusedAsync();
            opened.Add(id);
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            Received(title).Should().Be(0, "the relay still refuses it");
            fx.Emails.Refuses = null;
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            Received(title).Should().Be(1);
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            Received(title).Should().Be(1, "once sent it is not sent again");

            var (late, lateTitle) = await OpenRefusedAsync();
            opened.Add(late);
            fx.Emails.Refuses = null;
            using (var scope = fx.App.Services.CreateScope())
            {
                await IncidentNotices.RetryAsync(scope.ServiceProvider.GetRequiredService<IBlueAdminDb>(), fx.Emails, fx.Service<ITextResources>(), "https://localhost", DateTimeOffset.UtcNow.AddDays(3), default);
            }
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            Received(lateTitle).Should().Be(0, "news of three days ago is given up");
        }
        finally
        {
            fx.Emails.Refuses = null;
            await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false });
            foreach (var id in opened)
                await op.SendAsync(HttpMethod.Post, $"/api/operator/incidents/{id}/updates", new { status = "Resolved", text = new Dictionary<string, string> { ["en"] = "Fixed." } });
        }
    }

    [Fact]
    public async Task Exporting_a_report_or_the_audit_log_leaves_one_audit_row()
    {
        using var b = await fx.SignInAsync(OwnAdmin());
        async Task OneRowAsync(string url, string action, string target)
        {
            var before = await fx.AuditCountAsync(action, target);
            var r = await b.GetAsync(url);
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            (await fx.AuditCountAsync(action, target)).Should().Be(before + 1, url);
        }

        await OneRowAsync("/api/reports/MAIL/usage.csv?period=D7", "report.export", "MAIL/usage");
        await OneRowAsync("/api/reports/ID/failedSignIns.csv?period=D7", "report.export", "ID/failedSignIns");
        fx.Mail.Adoption[BlueAdminFixture.TenantA] = fx.Chat.Adoption[BlueAdminFixture.TenantA] = (["communication"], []);
        try
        {
            await OneRowAsync("/api/reports/active-users/details.csv?period=D7", "report.export", "activeUserDetails");
        }
        finally
        {
            fx.Mail.Adoption.TryRemove(BlueAdminFixture.TenantA, out _);
            fx.Chat.Adoption.TryRemove(BlueAdminFixture.TenantA, out _);
        }
        var action = "none." + Tag();
        await OneRowAsync($"/api/audit/search/export.csv?services=ADMIN&action={action}", "audit.export", "search");
        (await fx.AuditRowsAsync("audit.export", "search")).Should().Contain(action, "the row says what was exported");
    }

    [Fact]
    public async Task An_address_twice_in_an_import_file_is_said_whatever_its_case_and_spaces()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var name = "twice" + Tag();
        var v = await Json(await b.SendAsync(HttpMethod.Post, "/api/users/import/validate", new { csv = $"userPrincipalName,displayName\r\n{name}@acme.test,One\r\n {name.ToUpperInvariant()}@ACME.test ,Two\r\n" }));
        v.GetProperty("issues").EnumerateArray().Select(i => (i.GetProperty("row").GetInt32(), i.GetProperty("code").GetString())).Should().Equal((3, "duplicate_in_file"));
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows = v.GetProperty("rows") }))).GetProperty("code").GetString().Should().Be("import_has_issues");
        fx.BlueId.Data.Users.Values.Should().NotContain(u => u.Upn.StartsWith(name, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_digest_for_chosen_services_also_has_the_posts_about_the_whole_platform()
    {
        using var a = await fx.SignInAsync(OwnAdmin());
        using var op = await fx.SignInAsync(fx.Operator);
        var box = $"digest-{Tag()}@acme.test";
        (await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "Daily", services = new[] { "CHAT" }, extraEmails = new[] { box }, incidentEmails = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        async Task<string> PostAsync(params string[] services)
        {
            var title = "Post " + Tag();
            (await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new { title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed", services }))
                .IsSuccessStatusCode.Should().BeTrue();
            return title;
        }

        try
        {
            var platform = await PostAsync();
            var chat = await PostAsync("CHAT");
            var mail = await PostAsync("MAIL");
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            var body = fx.Emails.To(box).Should().ContainSingle().Which.Body;
            body.Should().Contain(platform).And.Contain(chat).And.NotContain(mail);
        }
        finally
        {
            await a.SendAsync(HttpMethod.Put, "/api/messages/prefs", new { frequency = "None", incidentEmails = false });
        }
    }
}
