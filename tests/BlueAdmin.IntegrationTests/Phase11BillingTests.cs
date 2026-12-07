using System.Net;
using System.Text.Json;
using BlueAdmin.Infrastructure.Jobs;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Bills & payments and billing accounts through the billing gateway (D17, docs/07; inventory A-044…A-046).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11BillingTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    [Fact]
    public async Task Invoices_and_the_account_come_from_the_gateway_and_changes_open_the_providers_page()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var now = DateTimeOffset.UtcNow;
        foreach (var (n, days, status) in new[] { (1, 70, "PAID"), (2, 40, "PAID"), (3, 10, "OPEN") })
        {
            var id = $"in_{tag}_{n}";
            fx.Billing.Invoices[id] = new FakeBillingGateway.FakeInvoice(id, BlueAdminFixture.TenantA, $"BA-{tag}-{n}", now.AddDays(-days), status, 1_100_000 * n);
        }

        using var b = await fx.SignInAsync(fx.BillingAdmin);
        var account = await b.GetJsonAsync<JsonElement>("/api/billing/account");
        account.GetProperty("account").GetProperty("value").GetProperty("paymentMethod").GetProperty("last4").GetString().Should().Be("4242");
        account.GetProperty("portalName").GetString().Should().Be("Test provider");
        account.GetProperty("manage").GetProperty("available").GetBoolean().Should().BeTrue();

        var open = await b.GetJsonAsync<JsonElement>("/api/billing/invoices?status=OPEN");
        open.GetProperty("invoices").GetProperty("value").EnumerateArray().Select(i => i.GetProperty("number").GetString()).Should().Contain($"BA-{tag}-3").And.NotContain($"BA-{tag}-1");
        var recent = await b.GetJsonAsync<JsonElement>("/api/billing/invoices?from=" + Uri.EscapeDataString(now.AddDays(-50).ToString("O")));
        recent.GetProperty("invoices").GetProperty("value").EnumerateArray().Select(i => i.GetProperty("number").GetString()).Should().Contain($"BA-{tag}-2").And.NotContain($"BA-{tag}-1");
        (await b.GetAsync("/api/billing/invoices?status=LOST")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var doc = await b.GetJsonAsync<JsonElement>($"/api/billing/invoices/in_{tag}_1/document");
        doc.GetProperty("url").GetString().Should().StartWith(fx.Billing.BaseUrl);
        (await b.GetAsync("/api/billing/invoices/in_none/document")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var csv = await (await b.GetAsync("/api/billing/invoices/export?status=PAID")).Content.ReadAsStringAsync();
        csv.Should().StartWith("number,issuedAt").And.Contain($"BA-{tag}-1").And.NotContain($"BA-{tag}-3");
        (await fx.AuditCountAsync("invoice.export", "all")).Should().BeGreaterThan(0);

        (await b.SendAsync(HttpMethod.Post, "/api/billing/portal", new { flow = "CARDS" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var portal = await b.SendAsync(HttpMethod.Post, "/api/billing/portal", new { flow = "PAYMENT_METHODS" });
        portal.StatusCode.Should().Be(HttpStatusCode.OK, await portal.Content.ReadAsStringAsync());
        (await Json(portal)).GetProperty("url").GetString().Should().Contain("/portal/payment_methods");
        fx.Billing.PortalSessions.Should().Contain(s => s.Flow == "PAYMENT_METHODS" && s.ReturnUrl == "https://localhost/billing/bills");
        (await fx.AuditCountAsync("billing.portal.open", "PAYMENT_METHODS")).Should().BeGreaterThan(0);

        // License admins see products and licenses, not invoices.
        using var users = await fx.SignInAsync(fx.UserAdmin);
        (await users.GetAsync("/api/billing/invoices")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await users.SendAsync(HttpMethod.Post, "/api/billing/portal", new { flow = "ACCOUNT" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Billing_recipients_get_one_reminder_before_a_subscription_ends()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var to = $"billing-{tag}@acme.test";
        using (var users = await fx.SignInAsync(fx.UserAdmin))
        {
            (await users.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = new[] { to }, expiryReminders = true, daysBefore = 30 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        using var b = await fx.SignInAsync(fx.BillingAdmin);
        (await b.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = new[] { "not-an-address" }, expiryReminders = true, daysBefore = 30 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = new[] { to }, expiryReminders = true, daysBefore = 5 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 7 days before: the chat trial ends in 10 days, so nothing yet.
        (await b.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = new[] { to }, expiryReminders = true, daysBefore = 7, locale = "en" })).EnsureSuccessStatusCode();
        await fx.RunJobAsync<BillingReminderJob>(j => j.RunAsync(default));
        fx.Emails.To(to).Should().BeEmpty();

        var saved = await b.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = new[] { to }, expiryReminders = true, daysBefore = 14, locale = "en" });
        (await Json(saved)).GetProperty("daysBefore").GetInt32().Should().Be(14);
        await fx.RunJobAsync<BillingReminderJob>(j => j.RunAsync(default));
        await fx.RunJobAsync<BillingReminderJob>(j => j.RunAsync(default));
        var mails = fx.Emails.To(to).ToList();
        mails.Should().ContainSingle("one reminder per subscription period");
        mails[0].Subject.Should().Be("[BlueAdmin] The chat.standard trial ends in 10 days");
        mails[0].Body.Should().Contain("https://localhost/billing/licenses");
        (await b.GetJsonAsync<JsonElement>("/api/billing/notifications")).GetProperty("recipients")[0].GetString().Should().Be(to);
        (await fx.AuditCountAsync("billing.notifications.update", BlueAdminFixture.TenantA)).Should().BeGreaterThanOrEqualTo(2);

        // Off: no more reminders for this tenant.
        (await b.SendAsync(HttpMethod.Put, "/api/billing/notifications", new { recipients = Array.Empty<string>(), expiryReminders = false, daysBefore = 30 })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Auto_claim_policy_is_BlueIDs_and_takes_one_SKU_per_product()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            var get = await b.GetJsonAsync<JsonElement>("/api/billing/auto-claim");
            get.GetProperty("policy").GetProperty("value").GetProperty("enabled").GetBoolean().Should().BeFalse("unset = off (contract 1.29)");
            get.GetProperty("canEdit").GetBoolean().Should().BeTrue();

            (await b.SendAsync(HttpMethod.Put, "/api/billing/auto-claim", new { enabled = true, rules = new[] { new { sku = "chat.standard" }, new { sku = "chat.standard" } } }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var unknown = await b.SendAsync(HttpMethod.Put, "/api/billing/auto-claim", new { enabled = true, rules = new[] { new { sku = "chat.gold" } } });
            unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await unknown.Content.ReadAsStringAsync()).Should().Contain("license_sku_unknown");

            var saved = await b.SendAsync(HttpMethod.Put, "/api/billing/auto-claim", new { enabled = true, rules = new[] { new { sku = "chat.standard" } } });
            saved.StatusCode.Should().Be(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync());
            var rule = JsonDocument.Parse(await saved.Content.ReadAsStringAsync()).RootElement.GetProperty("policy").GetProperty("value").GetProperty("rules")[0];
            rule.GetProperty("resource").GetString().Should().Be("https://api.chat.blue.test", "BlueID fills in the SKU's resource");
            (await fx.AuditCountAsync("policy.license-auto-claim.update", "license-auto-claim")).Should().BeGreaterThan(0);

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.SendAsync(HttpMethod.Put, "/api/billing/auto-claim", new { enabled = false, rules = Array.Empty<object>() })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/license-auto-claim", out _);
        }
    }

    [Fact]
    public async Task Licenses_export_lists_BlueIDs_subscriptions_with_products()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.GetAsync("/api/billing/licenses/export");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csv = await r.Content.ReadAsStringAsync();
        csv.Should().StartWith("product,sku,seats,used,available");
        csv.Should().Contain("BlueChat,chat.standard,10,").And.Contain("BlueMail,mail.standard,10,");
        (await fx.AuditCountAsync("license.export", "all")).Should().BeGreaterThan(0);
        using var plain = await fx.SignInAsync(fx.PlainUser);
        (await plain.GetAsync("/api/billing/licenses/export")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_tenant_without_an_account_at_the_provider_sees_not_found_not_an_error()
    {
        fx.Billing.NoAccount.Add(BlueAdminFixture.TenantA);
        try
        {
            using var b = await fx.SignInAsync(fx.GlobalAdmin);
            var account = await b.GetJsonAsync<JsonElement>("/api/billing/account");
            account.GetProperty("account").GetProperty("state").GetString().Should().Be("NotFound");
        }
        finally
        {
            fx.Billing.NoAccount.Remove(BlueAdminFixture.TenantA);
        }
    }
}
