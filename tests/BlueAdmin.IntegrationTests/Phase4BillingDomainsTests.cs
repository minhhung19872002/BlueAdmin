using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Features.Domains;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase4BillingDomainsTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Billing_lists_products_and_skus_with_seats_counted_by_BlueID()
    {
        using var b = await fx.SignInAsync(fx.BillingAdmin);
        var billing = await b.GetJsonAsync<JsonElement>("/api/billing");
        var products = billing.GetProperty("products").EnumerateArray().ToList();
        products.Select(p => p.GetProperty("key").GetString()).Should().BeEquivalentTo(["MAIL", "CHAT", "DRIVE"]);
        var sku = products.Single(p => p.GetProperty("key").GetString() == "MAIL").GetProperty("skus")[0];
        sku.GetProperty("sku").GetString().Should().Be("mail.standard");
        // Contract 1.23 (B-11): seats bought and used come from BlueID, the same source as the licence lists (lesson 5).
        var seats = sku.GetProperty("seats");
        seats.GetProperty("state").GetString().Should().Be("Ok");
        seats.GetProperty("value").GetProperty("seats").GetInt32().Should().Be(fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats["mail.standard"]);
        seats.GetProperty("value").GetProperty("used").GetInt32().Should().Be(
            fx.BlueId.Data.Users.Values.Count(u => u.TenantId == BlueAdminFixture.TenantA && u.DeletedAt is null && u.Licenses.Contains("mail.standard")));
        var otherSeats = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats;
        otherSeats.Remove("drive.standard", out var bought);
        JsonElement otherBilling;
        try
        {
            otherBilling = await b.GetJsonAsync<JsonElement>("/api/billing");
        }
        finally
        {
            otherSeats["drive.standard"] = bought;
        }
        var drive = otherBilling.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("key").GetString() == "DRIVE").GetProperty("skus")[0].GetProperty("seats");
        drive.GetProperty("state").GetString().Should().Be("Ok");
        drive.GetProperty("value").ValueKind.Should().Be(JsonValueKind.Null, "the tenant has not bought drive.standard");
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var options = await admin.GetJsonAsync<JsonElement>("/api/users/license-options");
        options.GetProperty("seats").GetProperty("value").EnumerateArray().Should().Contain(s => s.GetProperty("sku").GetString() == "chat.standard" && s.GetProperty("isTrial").GetBoolean());
        billing.GetProperty("groupLicensing").GetProperty("awaitingRequest").ValueKind.Should().Be(JsonValueKind.Null, "groups/{id}/licenses is in contract 1.23 (B-12); a billing admin does not write licences");
        billing.GetProperty("purchaseRequest").GetProperty("available").GetBoolean().Should().BeTrue();
    }

    [Fact]
    public async Task Purchase_request_becomes_a_numbered_commercial_support_request_and_is_audited()
    {
        using var b = await fx.SignInAsync(fx.BillingAdmin);
        var r = await b.SendAsync(HttpMethod.Post, "/api/billing/purchase-requests",
            new { sku = "mail.standard", seats = 25, kind = "more", note = "Q1 hires", contactName = "Billing Person", contactEmail = "billing@acme.test" });
        r.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await Json(r);
        created.GetProperty("number").GetString().Should().MatchRegex(@"^BA-\d{6}$");

        var r2 = await b.SendAsync(HttpMethod.Post, "/api/billing/purchase-requests",
            new { sku = "mail.standard", seats = 1, kind = "renew", contactName = "Billing Person", contactEmail = "billing@acme.test" });
        (await Json(r2)).GetProperty("number").GetString().Should().NotBe(created.GetProperty("number").GetString());

        var bad = await b.SendAsync(HttpMethod.Post, "/api/billing/purchase-requests",
            new { sku = "nope", seats = 1, kind = "more", contactName = "x", contactEmail = "x@acme.test" });
        (await Json(bad)).GetProperty("code").GetString().Should().Be("license_sku_unknown");

        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var audit = await admin.GetJsonAsync<JsonElement>("/api/audit/actions?action=billing.purchase.request");
        audit.GetProperty("items").EnumerateArray().Should().Contain(a => a.GetProperty("target").GetString() == created.GetProperty("number").GetString());

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/billing/purchase-requests",
            new { sku = "mail.standard", seats = 1, kind = "more", contactName = "x", contactEmail = "x@acme.test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Requests_to_remove_seats_change_or_cancel_a_subscription_reach_the_operator()
    {
        // docs/11 M-156, M-159, M-161: the operator acts on BlueID; BlueAdmin records the request.
        using var b = await fx.SignInAsync(fx.BillingAdmin);
        async Task<HttpResponseMessage> Send(object body) => await b.SendAsync(HttpMethod.Post, "/api/billing/purchase-requests", body);
        (await Send(new { sku = "mail.standard", seats = 3, kind = "fewer", contactName = "B", contactEmail = "b@acme.test" })).StatusCode.Should().Be(HttpStatusCode.Created);

        var noTarget = await Send(new { sku = "mail.standard", seats = 3, kind = "change", contactName = "B", contactEmail = "b@acme.test" });
        (await Json(noTarget)).GetProperty("code").GetString().Should().Be("target_sku_invalid");
        var same = await Send(new { sku = "mail.standard", seats = 3, kind = "change", targetSku = "mail.standard", contactName = "B", contactEmail = "b@acme.test" });
        (await Json(same)).GetProperty("code").GetString().Should().Be("target_sku_invalid");
        var change = await Send(new { sku = "mail.standard", seats = 3, kind = "change", targetSku = "chat.standard", contactName = "B", contactEmail = "b@acme.test" });
        change.StatusCode.Should().Be(HttpStatusCode.Created);

        var unconfirmed = await Send(new { sku = "mail.standard", seats = 0, kind = "cancel", confirm = "mail", contactName = "B", contactEmail = "b@acme.test" });
        (await Json(unconfirmed)).GetProperty("code").GetString().Should().Be("cancel_not_confirmed");
        var cancel = await Send(new { sku = "mail.standard", seats = 0, kind = "cancel", confirm = "mail.standard", contactName = "B", contactEmail = "b@acme.test" });
        cancel.StatusCode.Should().Be(HttpStatusCode.Created);
        var number = (await Json(cancel)).GetProperty("number").GetString();

        using var op = await fx.SignInAsync(fx.Operator);
        var desk = await op.GetJsonAsync<JsonElement>("/api/operator/support");
        var titles = desk.EnumerateArray().Select(i => i.GetProperty("title").GetString()).ToList();
        titles.Should().Contain("cancel: mail.standard").And.Contain("change: mail.standard → chat.standard × 3").And.Contain("fewer: mail.standard × 3");
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        (await admin.GetJsonAsync<JsonElement>("/api/audit/actions?action=billing.purchase.request")).GetProperty("items").EnumerateArray()
            .Should().Contain(a => a.GetProperty("target").GetString() == number);
    }

    [Fact]
    public async Task Dns_records_of_all_products_merge_into_one_table_and_one_broken_product_is_named()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var domains = await b.GetJsonAsync<JsonElement>("/api/domains");
        domains.GetProperty("domains").GetProperty("value").EnumerateArray().Select(d => d.GetProperty("name").GetString()).Should().Contain("acme.test");
        domains.GetProperty("capabilities").GetProperty("add").GetProperty("available").GetBoolean().Should().BeTrue("POST /admin/v1/domains (contract 1.23, B-03)");

        fx.Drive.Mode = FakeProductMode.Broken;
        try
        {
            var dns = await b.GetJsonAsync<JsonElement>("/api/domains/acme.test/records?check=true");
            dns.GetProperty("records").GetArrayLength().Should().Be(4);
            dns.GetProperty("ok").GetInt32().Should().Be(2);
            dns.GetProperty("missing").GetInt32().Should().Be(2);
            var drive = dns.GetProperty("sources").EnumerateArray().Single(s => s.GetProperty("product").GetString() == "DRIVE");
            drive.GetProperty("records").GetProperty("ok").GetBoolean().Should().BeFalse();
        }
        finally
        {
            fx.Drive.Mode = FakeProductMode.Normal;
        }

        var zone = await b.GetAsync("/api/domains/acme.test/records.txt");
        var text = await zone.Content.ReadAsStringAsync();
        text.Should().Contain("acme.test. 3600 IN MX 10 mx.mail.blue.test.").And.Contain("IN TXT \"v=spf1 include:spf.mail.blue.test -all\"");

        (await b.GetAsync("/api/domains/other.test/records")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public void A_long_TXT_value_is_split_in_the_zone_text()
    {
        // A DKIM key is longer than the 255 characters one string of a TXT record holds.
        var key = "v=DKIM1; k=rsa; p=" + new string('A', 392);
        var dns = new DnsRecordsDto("acme.test", [], [new MergedDnsRecord("MAIL", "BlueMail", new DnsRecord { Id = "dkim", Type = "TXT", Name = "s1._domainkey.acme.test", Value = key, Required = true })], [], 0, 0, 0, 0);
        var line = ZoneText.Build(dns).Split('\n').Single(l => l.StartsWith("s1.", StringComparison.Ordinal));
        var parts = line[(line.IndexOf(" TXT ", StringComparison.Ordinal) + 5)..].Trim('"').Split("\" \"");
        parts.Should().HaveCount(2).And.OnlyContain(p => p.Length <= 255);
        string.Concat(parts).Should().Be(key);
    }

    [Fact]
    public async Task A_domain_is_added_verified_by_its_TXT_record_made_default_and_removed_when_unused()
    {
        var name = "d" + Guid.NewGuid().ToString("N")[..8] + ".test";
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        (await b.SendAsync(HttpMethod.Post, "/api/domains", new { domain = "not a domain" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var added = await b.SendAsync(HttpMethod.Post, "/api/domains", new { domain = name.ToUpperInvariant() + ".", supportedServices = new[] { "email" } });
        added.StatusCode.Should().Be(HttpStatusCode.OK, await added.Content.ReadAsStringAsync());
        var domain = await Json(added);
        domain.GetProperty("name").GetString().Should().Be(name);
        domain.GetProperty("verified").GetBoolean().Should().BeFalse();
        var txt = domain.GetProperty("verificationRecord").GetString();

        // The TXT record that proves ownership is the first line of the merged DNS table.
        var dns = await b.GetJsonAsync<JsonElement>($"/api/domains/{name}/records");
        var first = dns.GetProperty("records")[0];
        first.GetProperty("product").GetString().Should().Be("ID");
        first.GetProperty("record").GetProperty("type").GetString().Should().Be("TXT");
        first.GetProperty("record").GetProperty("value").GetString().Should().Be(txt);

        var early = await b.SendAsync(HttpMethod.Post, $"/api/domains/{name}/verify");
        early.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(early)).GetProperty("code").GetString().Should().Be("domain_txt_not_found");
        (await b.SendAsync(HttpMethod.Post, $"/api/domains/{name}/default")).StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity, "an unverified domain cannot be the default");
        fx.BlueId.Data.PublishedTxt.Add(name);
        var verified = await b.SendAsync(HttpMethod.Post, $"/api/domains/{name}/verify");
        verified.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(verified)).GetProperty("verified").GetBoolean().Should().BeTrue();

        (await b.SendAsync(HttpMethod.Patch, $"/api/domains/{name}", new { supportedServices = Array.Empty<string>() })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Domains.Single(d => d.Name == name).Services.Should().BeEmpty();
        (await b.SendAsync(HttpMethod.Patch, $"/api/domains/{name}", new { supportedServices = new[] { "fax" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var user = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "someone@" + name, "On New Domain");
        var inUse = await b.SendAsync(HttpMethod.Delete, $"/api/domains/{name}");
        inUse.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(inUse)).GetProperty("code").GetString().Should().Be("domain_in_use");
        (await b.GetJsonAsync<JsonElement>($"/api/domains/{name}/usage")).GetProperty("users").GetInt32().Should().Be(1);
        fx.BlueId.Data.Users.TryRemove(user.Id, out _);
        (await b.SendAsync(HttpMethod.Delete, $"/api/domains/{name}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Domains.Should().NotContain(d => d.Name == name);

        foreach (var action in new[] { "domain.add", "domain.verify", "domain.services", "domain.remove" })
            (await fx.AuditCountAsync(action, name)).Should().BeGreaterThan(0, action);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/domains", new { domain = "x" + name })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Setup_guide_is_computed_from_sources()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var guide = await b.GetJsonAsync<JsonElement>("/api/setup");
        var steps = guide.GetProperty("steps").EnumerateArray().ToDictionary(s => s.GetProperty("key").GetString()!, s => s);
        steps["domain"].GetProperty("state").GetString().Should().Be("Done");
        steps["dns"].GetProperty("state").GetString().Should().Be("Todo");
        steps["users"].GetProperty("state").GetString().Should().Be("Done");
        steps.Should().ContainKey("migrateMail");
        steps["mfa"].GetProperty("state").GetString().Should().Be("Todo", "the fake tenant does not require MFA");
        steps["mfa"].GetProperty("url").GetString().Should().Be("/settings/security?setting=defaultMfa");
        steps["selfServiceReset"].GetProperty("state").GetString().Should().Be("Done", "BlueID allows it unless the organization turned it off");
        steps["secondAdmin"].GetProperty("group").GetString().Should().Be("security");
        var admins = int.Parse(steps["secondAdmin"].GetProperty("detail").GetString()!, System.Globalization.CultureInfo.InvariantCulture);
        steps["secondAdmin"].GetProperty("state").GetString().Should().Be(admins >= 2 ? "Done" : "Todo");
        steps["branding"].GetProperty("group").GetString().Should().Be("organization");
        steps.Should().ContainKey("contact");
        guide.GetProperty("total").GetInt32().Should().Be(9);

        // docs/11 M-245: the MFA step is done once the tenant policy requires a second step.
        fx.BlueId.Policies[BlueAdminFixture.TenantA + "/mfa"] = new System.Text.Json.Nodes.JsonObject { ["required"] = true, ["emailOtpAllowed"] = true, ["rememberDeviceDays"] = 30 };
        try
        {
            var after = await b.GetJsonAsync<JsonElement>("/api/setup");
            after.GetProperty("steps").EnumerateArray().Single(s => s.GetProperty("key").GetString() == "mfa").GetProperty("state").GetString().Should().Be("Done");
            after.GetProperty("done").GetInt32().Should().Be(guide.GetProperty("done").GetInt32() + 1);
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/mfa", out _);
        }

        using var plain = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await plain.GetAsync("/api/setup")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
