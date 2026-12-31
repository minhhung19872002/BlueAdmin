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
    public async Task An_invoice_is_paid_and_payment_methods_and_recurring_billing_change_at_the_provider()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var (open, paid, sku) = ("in_" + tag + "_open", "in_" + tag + "_paid", "sku." + tag);
        fx.Billing.Invoices[open] = new FakeBillingGateway.FakeInvoice(open, BlueAdminFixture.TenantA, "PAY-" + tag, DateTimeOffset.UtcNow.AddDays(-2), "OPEN", 500_000);
        fx.Billing.Invoices[paid] = new FakeBillingGateway.FakeInvoice(paid, BlueAdminFixture.TenantA, "DONE-" + tag, DateTimeOffset.UtcNow.AddDays(-2), "PAID", 500_000);
        var before = fx.Billing.Methods.Values.Where(m => m.TenantId == BlueAdminFixture.TenantA).ToList();
        var (one, two) = ("pm_" + tag + "_1", "pm_" + tag + "_2");
        fx.Billing.Methods[one] = new FakeBillingGateway.FakeMethod(one, BlueAdminFixture.TenantA, "visa", "1111");
        fx.Billing.Methods[two] = new FakeBillingGateway.FakeMethod(two, BlueAdminFixture.TenantA, "mastercard", "2222");
        fx.Billing.Recurring[(BlueAdminFixture.TenantA, sku)] = new FakeBillingGateway.FakeRecurring(BlueAdminFixture.TenantA, sku);
        try
        {
            using var b = await fx.SignInAsync(fx.BillingAdmin);

            // Pay: all that is due, or a part; the link leads to the provider and comes back to the bills page.
            var pay = await b.SendAsync(HttpMethod.Post, $"/api/billing/invoices/{open}/pay", new { });
            pay.StatusCode.Should().Be(HttpStatusCode.OK, await pay.Content.ReadAsStringAsync());
            (await Json(pay)).GetProperty("url").GetString().Should().StartWith(fx.Billing.BaseUrl);
            (await b.SendAsync(HttpMethod.Post, $"/api/billing/invoices/{open}/pay", new { amount = 200_000 })).EnsureSuccessStatusCode();
            fx.Billing.PaymentSessions.Where(p => p.Invoice == open).Should().Equal((open, null, "https://localhost/billing/bills"), (open, 200_000L, "https://localhost/billing/bills"));
            (await fx.AuditCountAsync("billing.invoice.pay", open)).Should().Be(2);
            (await b.SendAsync(HttpMethod.Post, $"/api/billing/invoices/{open}/pay", new { amount = 0 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Post, $"/api/billing/invoices/{open}/pay", new { amount = 500_001 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var again = await b.SendAsync(HttpMethod.Post, $"/api/billing/invoices/{paid}/pay", new { });
            again.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await Json(again)).GetProperty("code").GetString().Should().Be("invoice_not_payable");

            // Payment methods: listed without numbers, one is the default, and that one cannot be removed.
            (await b.SendAsync(HttpMethod.Post, $"/api/billing/payment-methods/{one}/default")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            var methods = (await b.GetJsonAsync<JsonElement>("/api/billing/payment-methods")).GetProperty("methods").GetProperty("value").EnumerateArray().ToList();
            methods.Where(m => m.GetProperty("isDefault").GetBoolean()).Select(m => m.GetProperty("id").GetString()).Should().Equal(one);
            var used = await b.SendAsync(HttpMethod.Delete, $"/api/billing/payment-methods/{one}");
            (await Json(used)).GetProperty("code").GetString().Should().Be("payment_method_in_use");
            (await b.SendAsync(HttpMethod.Delete, $"/api/billing/payment-methods/{two}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            fx.Billing.Methods.Should().NotContainKey(two);
            (await fx.AuditCountAsync("billing.paymentMethod.default", one)).Should().Be(1);
            (await fx.AuditCountAsync("billing.paymentMethod.remove", two)).Should().Be(1);

            // Recurring billing and how often: only what was sent changes.
            var off = await b.SendAsync(HttpMethod.Patch, $"/api/billing/recurring/{sku}", new { autoRenew = false });
            off.StatusCode.Should().Be(HttpStatusCode.OK, await off.Content.ReadAsStringAsync());
            (await Json(off)).GetProperty("billingFrequency").GetString().Should().Be("MONTHLY");
            (await b.SendAsync(HttpMethod.Patch, $"/api/billing/recurring/{sku}", new { billingFrequency = "ANNUAL" })).EnsureSuccessStatusCode();
            fx.Billing.Recurring[(BlueAdminFixture.TenantA, sku)].Should().Be(new FakeBillingGateway.FakeRecurring(BlueAdminFixture.TenantA, sku, false, "ANNUAL"));
            (await fx.AuditCountAsync("billing.recurring.update", sku)).Should().Be(2);
            (await b.SendAsync(HttpMethod.Patch, $"/api/billing/recurring/{sku}", new { })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Patch, $"/api/billing/recurring/{sku}", new { billingFrequency = "DAILY" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.GetJsonAsync<JsonElement>("/api/billing/recurring")).GetProperty("subscriptions").GetProperty("value").EnumerateArray()
                .Single(s => s.GetProperty("sku").GetString() == sku).GetProperty("autoRenew").GetBoolean().Should().BeFalse();
        }
        finally
        {
            foreach (var id in new[] { open, paid }) fx.Billing.Invoices.TryRemove(id, out _);
            foreach (var id in new[] { one, two }) fx.Billing.Methods.TryRemove(id, out _);
            foreach (var m in before) fx.Billing.Methods[m.Id] = m;
            fx.Billing.Recurring.TryRemove((BlueAdminFixture.TenantA, sku), out _);
        }
    }

    [Fact]
    public async Task Seats_are_bought_at_the_provider_and_it_emails_new_invoices()
    {
        const string tenant = BlueAdminFixture.TenantA;
        var sku = "sku." + Guid.NewGuid().ToString("N")[..6];
        fx.Billing.Prices[tenant] = [(sku, "MONTHLY", 50_000), (sku, "ANNUAL", 500_000)];
        try
        {
            using var b = await fx.SignInAsync(fx.BillingAdmin);
            (await b.GetJsonAsync<JsonElement>("/api/billing/prices")).GetProperty("prices").GetProperty("value").EnumerateArray()
                .Select(p => p.GetProperty("unitAmount").GetInt64()).Should().Equal(50_000, 500_000);

            var r = await b.SendAsync(HttpMethod.Post, "/api/billing/checkout", new { sku, seats = 5, billingFrequency = "ANNUAL" });
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            (await Json(r)).GetProperty("url").GetString().Should().StartWith(fx.Billing.BaseUrl);
            fx.Billing.Checkouts.Should().ContainSingle(c => c.Sku == sku).Which.Should().Be((tenant, sku, 5, "ANNUAL", "https://localhost/billing"));
            (await fx.AuditCountAsync("billing.checkout.open", sku)).Should().Be(1);
            (await b.SendAsync(HttpMethod.Post, "/api/billing/checkout", new { sku, seats = 0, billingFrequency = "ANNUAL" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Post, "/api/billing/checkout", new { sku, seats = 1, billingFrequency = "DAILY" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Post, "/api/billing/checkout", new { sku = "sku.free", seats = 1, billingFrequency = "ANNUAL" })).StatusCode.Should().Be(HttpStatusCode.NotFound);

            var to = sku.Replace("sku.", "ap-", StringComparison.Ordinal) + "@acme.test";
            (await b.SendAsync(HttpMethod.Put, "/api/billing/invoice-delivery", new { enabled = true, recipients = Array.Empty<string>(), attachPdf = true })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, "/api/billing/invoice-delivery", new { enabled = true, recipients = new[] { "nobody" }, attachPdf = true })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, "/api/billing/invoice-delivery", new { enabled = true, recipients = new[] { to, to }, attachPdf = true })).EnsureSuccessStatusCode();
            fx.Billing.Delivery[tenant].Recipients.Should().Equal(to);
            (await b.GetJsonAsync<JsonElement>("/api/billing/invoice-delivery")).GetProperty("delivery").GetProperty("value").GetProperty("attachPdf").GetBoolean().Should().BeTrue();
            (await fx.AuditCountAsync("billing.invoiceDelivery.update", "invoice-delivery")).Should().BeGreaterThan(0);
        }
        finally
        {
            fx.Billing.Prices.TryRemove(tenant, out _);
            fx.Billing.Delivery.TryRemove(tenant, out _);
        }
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
