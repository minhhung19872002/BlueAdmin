using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Billing;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>Billing reminders and the invoice export must not repeat, lose or hide anything.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11BillingReviewTests(BlueAdminFixture fx)
{
    private static string Tag() => Guid.NewGuid().ToString("N")[..8];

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
    public Task A_purchase_request_sent_again_after_a_lost_answer_is_the_same_one() => WithTenantAsync(async (_, admin) =>
    {
        using var b = await fx.SignInAsync(admin);
        async Task<string> SendAsync(string key)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, "/api/billing/purchase-requests")
            {
                Content = JsonContent.Create(new { sku = "mail.standard", seats = 5, kind = "more", contactName = "Buyer", contactEmail = admin.Upn }),
            };
            req.Headers.Add("X-BA-CSRF", b.Csrf);
            req.Headers.Add("Idempotency-Key", key);
            var r = await b.Client.SendAsync(req);
            r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
            return (await r.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("number").GetString()!;
        }
        var first = await SendAsync("one");
        (await SendAsync("one")).Should().Be(first);
        (await SendAsync("two")).Should().NotBe(first);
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
