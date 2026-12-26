using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Billing;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.Infrastructure.Operations;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Faults of the server's own machinery: background work, emails, files and lists that must not lose, repeat or hide anything.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ServerReviewTests(BlueAdminFixture fx)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

    private static LocalizedText Text(string en) => new(new Dictionary<string, string> { ["en"] = en });

    private async Task WithTenantAsync(Func<string, FakeUser, Task> run)
    {
        var tenant = "tenant-" + Tag();
        fx.BlueId.Data.AddTenant(tenant, "Review", tenant + ".test");
        var admin = fx.BlueId.Data.AddUser(tenant, "admin@" + tenant + ".test", "Review Admin", "GLOBAL_ADMIN");
        try
        {
            await run(tenant, admin);
        }
        finally
        {
            foreach (var u in fx.BlueId.Data.Users.Values.Where(u => u.TenantId == tenant).ToList()) fx.BlueId.Data.Users.TryRemove(u.Id, out _);
            foreach (var g in fx.BlueId.Data.Groups.Values.Where(g => g.TenantId == tenant).ToList()) fx.BlueId.Data.Groups.TryRemove(g.Id, out _);
            fx.BlueId.Data.Tenants.TryRemove(tenant, out _);
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                await db.OrgPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.DigestPrefs.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
                await db.PushSubscriptions.Where(x => x.TenantId == tenant).ExecuteDeleteAsync();
            });
        }
    }

    private Task AddAsync(params object[] rows) => fx.RunJobAsync<BlueAdminDbContext>(async db =>
    {
        db.AddRange(rows);
        await db.SaveChangesAsync();
    });

    /// <summary>A mailer whose sends run the test's own code.</summary>
    private sealed class Mailer(Func<string, IReadOnlyList<string>, Task<bool>> send) : IOrgMailer
    {
        public bool Enabled => true;

        public Task<bool> SendAsync(string tenantId, IReadOnlyList<string> to, string subject, string body, CancellationToken ct) => send(tenantId, to);
    }

    private sealed class BreakableScopes(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        public volatile bool Broken;

        public IServiceScope CreateScope() => Broken ? throw new InvalidOperationException("the database is away") : inner.CreateScope();
    }

    [Fact]
    public async Task Background_operations_go_on_after_the_database_was_away_while_some_failed()
    {
        var scopes = new BreakableScopes(fx.App.Services.GetRequiredService<IServiceScopeFactory>());
        using var queue = new OperationQueue(scopes, NullLogger<OperationQueue>.Instance);
        await queue.StartAsync(CancellationToken.None);
        await Task.Delay(500);
        var who = new AdminSnapshot("review", BlueAdminFixture.TenantA, null, null, null, new HashSet<string>(), "en", "UTC", null, null, false, null, null, null);
        scopes.Broken = true;
        for (var i = 0; i < 8; i++) queue.Enqueue(Guid.NewGuid(), who, (_, _, _) => Task.CompletedTask);
        await Task.Delay(500);
        scopes.Broken = false;
        var done = new TaskCompletionSource();
        queue.Enqueue(Guid.NewGuid(), who, (_, _, _) => { done.SetResult(); return Task.CompletedTask; });
        await Task.WhenAny(done.Task, Task.Delay(TimeSpan.FromSeconds(10)));
        done.Task.IsCompleted.Should().BeTrue("a worker is still there for the next operation");
        await queue.StopAsync(CancellationToken.None);
    }

    [Fact]
    public Task A_notification_keeps_what_an_admin_saved_since_the_settings_were_read() => WithTenantAsync(async (tenant, _) =>
    {
        await AddAsync(new OrgPrefs { TenantId = tenant, CreatedBy = "t", NotificationSender = new NotificationSender { Address = $"alerts@{tenant}.test" } });
        using var scope = fx.App.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IBlueAdminDb>();
        (await db.OrgPrefs.SingleAsync(o => o.TenantId == tenant)).BillingNotifications.Recipients.Should().BeEmpty();
        var saved = new BillingNotifications { Recipients = ["kept@" + tenant + ".test"] };
        await fx.RunJobAsync<BlueAdminDbContext>(other => other.OrgPrefs.Where(o => o.TenantId == tenant).ExecuteUpdateAsync(s => s.SetProperty(o => o.BillingNotifications, saved)));

        (await scope.ServiceProvider.GetRequiredService<IOrgMailer>().SendAsync(tenant, ["someone@example.org"], "Hello", "Body", default)).Should().BeTrue();

        await fx.RunJobAsync<BlueAdminDbContext>(async after =>
        {
            var row = await after.OrgPrefs.AsNoTracking().SingleAsync(o => o.TenantId == tenant);
            row.BillingNotifications.Recipients.Should().Equal("kept@" + tenant + ".test");
            row.NotificationSender!.LastOk.Should().BeTrue("the outcome of the send is still kept");
        });
    });

    [Fact]
    public Task Billing_reminders_already_sent_are_remembered_when_a_run_breaks_off_and_settings_saved_meanwhile_stay() => WithTenantAsync((one, _) => WithTenantAsync(async (two, _) =>
    {
        OrgPrefs Prefs(string tenant) => new() { TenantId = tenant, CreatedBy = "t", BillingNotifications = new BillingNotifications { Recipients = ["old@" + tenant + ".test"], DaysBefore = 14 } };
        await AddAsync(Prefs(one), Prefs(two));
        var now = DateTimeOffset.UtcNow;
        var tenants = new[] { one, two }.Select(t => new TenantSubscriptions(t, [new TenantSubscription("chat.standard", 5, now.AddDays(5), true)])).ToList();
        var sent = new List<string>();
        async Task RunAsync(Func<string, Task> onSend)
        {
            using var scope = fx.App.Services.CreateScope();
            await BillingReminders.SendDueAsync(scope.ServiceProvider.GetRequiredService<IBlueAdminDb>(), new Mailer(async (tenant, _) =>
            {
                await onSend(tenant);
                sent.Add(tenant);
                return true;
            }), scope.ServiceProvider.GetRequiredService<ITextResources>(), "https://localhost", now, tenants, default);
        }

        // The first email goes out while an admin changes the recipients; at the second one the process ends.
        var broken = () => RunAsync(async tenant =>
        {
            if (sent.Count > 0) throw new InvalidOperationException("stopped");
            var changed = new BillingNotifications { Recipients = ["new@" + tenant + ".test"], DaysBefore = 14 };
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.OrgPrefs.Where(o => o.TenantId == tenant).ExecuteUpdateAsync(s => s.SetProperty(o => o.BillingNotifications, changed)));
        });
        await broken.Should().ThrowAsync<InvalidOperationException>();
        var first = sent.Single();
        await RunAsync(_ => Task.CompletedTask);
        sent.Should().HaveCount(2).And.OnlyHaveUniqueItems("one reminder per organization");
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            (await db.OrgPrefs.AsNoTracking().SingleAsync(o => o.TenantId == first)).BillingNotifications.Recipients.Should().Equal("new@" + first + ".test"));
    }));

    [Fact]
    public async Task A_path_never_climbs_out_of_the_resource_it_names()
    {
        using var scope = fx.App.Services.CreateScope();
        var downstream = scope.ServiceProvider.GetRequiredService<IDownstream>();
        Task<SourceResult<DownstreamResponse>> Get(string path) => downstream.SendAsync(new DownstreamRequest { System = Systems.BlueId, Method = HttpMethod.Get, Path = path, Identity = CallIdentity.Anonymous }, default);
        (await Get("/health/status")).IsOk.Should().BeTrue();
        foreach (var id in new[] { "..", "." })
        {
            var r = await Get("/health/" + (id == ".." ? "status/" : "") + Uri.EscapeDataString(id) + (id == ".." ? "/status" : "/status?x=1"));
            r.State.Should().Be(SourceState.NotFound, id);
        }
    }

    [Fact]
    public async Task What_was_done_is_recorded_even_when_the_browser_left()
    {
        var target = "left-" + Tag();
        using var scope = fx.App.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IActionRecorder>().RecordAsync("review.test", "test", target, null, true, ct: new CancellationToken(true));
        (await fx.AuditCountAsync("review.test", target)).Should().Be(1);
    }

    [Fact]
    public Task Ownerless_group_emails_of_one_organization_do_not_wait_for_another_that_fails() => WithTenantAsync((one, _) => WithTenantAsync((two, _) => WithTenantAsync(async (three, _) =>
    {
        foreach (var t in new[] { one, two, three })
        {
            var g = fx.BlueId.Data.AddGroup(t, "Nobody's " + t);
            g.Members.Add(("user", fx.BlueId.Data.AddUser(t, "member@" + t + ".test", "Member").Id));
            await AddAsync(new OrgPrefs { TenantId = t, CreatedBy = "t", OwnerlessGroups = new OwnerlessGroupPolicy { Weeks = 1 } });
        }
        var emailed = new List<string>();
        using var scope = fx.App.Services.CreateScope();
        var job = ActivatorUtilities.CreateInstance<OwnerlessReminderJob>(scope.ServiceProvider, new Mailer((tenant, _) =>
        {
            if (tenant != three) throw new InvalidOperationException("something about this organization");
            emailed.Add(tenant);
            return Task.FromResult(true);
        }));
        await job.RunAsync(default);
        emailed.Should().Equal(three);
    })));

    [Fact]
    public Task A_job_leaves_its_work_to_the_process_that_is_doing_it() => WithTenantAsync(async (tenant, admin) =>
    {
        var to = "box@" + tenant + ".test";
        var now = DateTimeOffset.UtcNow;
        var orphan = fx.BlueId.Data.AddGroup(tenant, "Orphan " + tenant);
        orphan.Members.Add(("user", fx.BlueId.Data.AddUser(tenant, "member@" + tenant + ".test", "Member").Id));
        var post = new Post { Title = Text("Post " + tenant), Body = Text("Body"), PublishedAt = now.AddMinutes(-5), Audience = [tenant], Tags = [PostTags.MajorUpdate], CreatedBy = "t" };
        await AddAsync(post,
            new OrgPrefs { TenantId = tenant, CreatedBy = "t", OwnerlessGroups = new OwnerlessGroupPolicy { Weeks = 1 }, BillingNotifications = new BillingNotifications { Recipients = [to], DaysBefore = 14, Locale = "en" } },
            new DigestPrefs { TenantId = tenant, UserSub = admin.Id, CreatedBy = "t", Email = to, Locale = "en", Frequency = DigestFrequency.Daily, MajorUpdateEmails = true, NoticesSince = now.AddHours(-1) },
            new PushSubscription { TenantId = tenant, UserSub = admin.Id, CreatedBy = "t", Endpoint = "https://push.invalid/" + tenant, P256dh = "x", Auth = "x", ServerKey = fx.Service<IPushSender>().PublicKey, Posts = false, LastSeenAt = now, CheckedAt = now.AddHours(-1) });

        async Task<(int Emails, int Member, int Probes, bool Pushed)> StateAsync()
        {
            var probes = 0;
            var pushed = false;
            await fx.RunJobAsync<BlueAdminDbContext>(async db =>
            {
                probes = await db.ProbeResults.CountAsync();
                pushed = await db.PushSubscriptions.AnyAsync(p => p.TenantId == tenant && p.CheckedAt > now.AddMinutes(-30));
            });
            return (fx.Emails.To(to).Count(), fx.Emails.To("member@" + tenant + ".test").Count(), probes, pushed);
        }
        async Task RunAllAsync()
        {
            await fx.RunJobAsync<HealthProbe>(j => j.RunAsync(default));
            await fx.RunJobAsync<DigestJob>(j => j.RunAsync(default));
            await fx.RunJobAsync<PushJob>(j => j.RunAsync(default));
            await fx.RunJobAsync<BillingReminderJob>(j => j.RunAsync(default));
            await fx.RunJobAsync<OwnerlessReminderJob>(j => j.RunAsync(default));
        }

        var before = await StateAsync();
        try
        {
            using (var other = fx.App.Services.CreateScope())
            {
                var db = other.ServiceProvider.GetRequiredService<IBlueAdminDb>();
                await using var a = await db.TryLockAsync("health-probe", default);
                await using var b = await db.TryLockAsync("digest-emails", default);
                await using var c = await db.TryLockAsync("push-notifications", default);
                await using var d = await db.TryLockAsync("billing-reminders", default);
                await using var e = await db.TryLockAsync("ownerless-reminders", default);
                new[] { a, b, c, d, e }.Should().NotContainNulls();
                await RunAllAsync();
                (await StateAsync()).Should().Be(before, "another process is at it");
            }
            await RunAllAsync();
            var after = await StateAsync();
            (after.Emails, after.Member, after.Pushed).Should().Be((3, 1, true), "one notice, one digest, one billing reminder, one about the group");
            after.Probes.Should().BeGreaterThan(before.Probes);
        }
        finally
        {
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.Posts.Where(p => p.Id == post.Id).ExecuteDeleteAsync());
        }
    });

    [Fact]
    public Task Service_health_shows_an_open_incident_behind_many_of_other_organizations() => WithTenantAsync(async (tenant, admin) =>
    {
        var now = DateTimeOffset.UtcNow;
        var mine = new Incident { Title = Text("Mine"), Impact = Text("x"), StartAt = now.AddDays(-2), AffectedTenants = [tenant], CreatedBy = tenant };
        await AddAsync([mine, .. Enumerable.Range(0, 501).Select(i => new Incident
        {
            Title = Text("Theirs " + i), Impact = Text("x"), StartAt = now.AddDays(-1), EndAt = now, Status = IncidentStatus.Resolved, AffectedTenants = ["someone-else"], CreatedBy = tenant,
        })]);
        try
        {
            using var b = await fx.SignInAsync(admin);
            var health = await b.GetJsonAsync<JsonElement>("/api/health");
            health.GetProperty("open").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).Should().Contain(mine.Id);
            health.GetProperty("history").EnumerateArray().Should().NotContain(i => i.GetProperty("title").GetString()!.StartsWith("Theirs"));
        }
        finally
        {
            await fx.RunJobAsync<BlueAdminDbContext>(db => db.Incidents.Where(i => i.CreatedBy == tenant).ExecuteDeleteAsync());
        }
    });

    [Fact]
    public Task Sites_with_very_many_owners_are_listed() => WithTenantAsync(async (tenant, admin) =>
    {
        var sites = Enumerable.Range(0, 5).Select(i => new FakeProduct.FakeSite { TenantId = tenant, Name = "Site " + i, Owners = Enumerable.Range(0, 50).Select(n => $"{tenant}-{i}-{n}").ToList() }).ToList();
        foreach (var s in sites) fx.Drive.Sites[s.Id] = s;
        try
        {
            using var b = await fx.SignInAsync(admin);
            var r = await b.GetAsync("/api/sites");
            r.StatusCode.Should().Be(HttpStatusCode.OK);
            var rows = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("sites").GetProperty("value").EnumerateArray().ToList();
            rows.Should().HaveCount(5).And.OnlyContain(x => x.GetProperty("owners").GetArrayLength() == 50);
        }
        finally
        {
            foreach (var s in sites) fx.Drive.Sites.TryRemove(s.Id, out _);
        }
    });

    [Fact]
    public Task A_migration_error_report_cannot_carry_a_formula() => WithTenantAsync(async (tenant, admin) =>
    {
        var before = fx.Mail.MigrationErrorsCsv;
        var batch = new FakeProduct.FakeMigrationBatch { TenantId = tenant, Name = "b", People = [new FakeProduct.FakeMigrationPerson { JobId = "job1" }] };
        fx.Mail.MigrationBatches[batch.Id] = batch;
        fx.Mail.MigrationErrorsCsv = "folder,subject,error\r\nInbox,\"=HYPERLINK(\"\"http://x.example\"\",\"\"Prize\"\")\",message_too_large\r\nHộp thư,\"a, b\",x\r\n";
        try
        {
            using var b = await fx.SignInAsync(admin);
            var r = await b.GetAsync($"/api/migration/batches/{batch.Id}/jobs/job1/errors.csv");
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            (await r.Content.ReadAsStringAsync()).TrimStart('\uFEFF').Should().Be(
                "folder,subject,error\r\nInbox,\"'=HYPERLINK(\"\"http://x.example\"\",\"\"Prize\"\")\",message_too_large\r\nHộp thư,\"a, b\",x\r\n");
        }
        finally
        {
            fx.Mail.MigrationErrorsCsv = before;
            fx.Mail.MigrationBatches.TryRemove(batch.Id, out _);
        }
    });

    [Fact]
    public Task An_invoice_export_that_does_not_fit_is_refused_not_cut() => WithTenantAsync(async (tenant, admin) =>
    {
        void Add(int i) => fx.Billing.Invoices[$"{tenant}-{i}"] = new FakeBillingGateway.FakeInvoice($"{tenant}-{i}", tenant, "N" + i, DateTimeOffset.UtcNow.AddHours(-i), "PAID", 100);
        for (var i = 0; i < InvoiceRules.ExportLimit; i++) Add(i);
        try
        {
            using var b = await fx.SignInAsync(admin);
            var full = await b.GetAsync("/api/billing/invoices/export");
            full.StatusCode.Should().Be(HttpStatusCode.OK, await full.Content.ReadAsStringAsync());
            (await full.Content.ReadAsStringAsync()).Trim().Split('\n').Should().HaveCount(InvoiceRules.ExportLimit + 1);
            Add(InvoiceRules.ExportLimit);
            var over = await b.GetAsync("/api/billing/invoices/export");
            over.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await over.Content.ReadAsStringAsync()).Should().Contain("export_too_many_rows");
        }
        finally
        {
            foreach (var id in fx.Billing.Invoices.Keys.Where(k => k.StartsWith(tenant, StringComparison.Ordinal)).ToList()) fx.Billing.Invoices.TryRemove(id, out _);
        }
    });
}
