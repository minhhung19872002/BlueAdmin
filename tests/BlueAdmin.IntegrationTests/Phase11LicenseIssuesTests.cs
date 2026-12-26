using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Licenses › Errors and issues, Requests (docs/11 M-169, M-170; BlueID contract 1.45, 1.46).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11LicenseIssuesTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task People_whose_license_gives_nothing_are_listed_until_the_cause_is_gone()
    {
        var tag = "lerr" + Guid.NewGuid().ToString("N")[..6];
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Error " + tag);
        person.Licenses.Add("drive.standard");
        var fine = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "f@acme.test", "Fine " + tag);
        fine.Licenses.Add("mail.standard");
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        using var b = await fx.SignInAsync(fx.UserAdmin);
        async Task<List<JsonElement>> ErrorsAsync() =>
            (await b.GetJsonAsync<JsonElement>("/api/billing/license-errors")).GetProperty("value").GetProperty("items").EnumerateArray().Where(e => e.GetProperty("userId").GetString() == person.Id).ToList();
        async Task<List<string?>> ViewAsync() =>
            (await b.GetJsonAsync<JsonElement>("/api/users?view=licenseErrors&search=" + tag)).GetProperty("users").GetProperty("value").EnumerateArray().Select(u => u.GetProperty("id").GetString()).ToList();
        tenant.SubscriptionStatus["drive.standard"] = "EXPIRED";
        try
        {
            var row = (await ErrorsAsync()).Should().ContainSingle().Subject;
            (row.GetProperty("sku").GetString(), row.GetProperty("code").GetString()).Should().Be(("drive.standard", "license_subscription_expired"));
            (await ViewAsync()).Should().Equal(person.Id);
        }
        finally
        {
            tenant.SubscriptionStatus.TryRemove("drive.standard", out _);
        }
        (await ErrorsAsync()).Should().BeEmpty();
        (await ViewAsync()).Should().BeEmpty();
        using var plain = await fx.SignInAsync(fx.PlainUser);
        (await plain.GetAsync("/api/billing/license-errors")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Requests_are_approved_or_denied_once_and_wait_while_no_seat_is_free()
    {
        var tag = "lreq" + Guid.NewGuid().ToString("N")[..6];
        FakeLicenseRequest Ask(string suffix)
        {
            var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + suffix + "@acme.test", tag + " " + suffix);
            var r = new FakeLicenseRequest { UserId = u.Id, Sku = "drive.standard", Reason = "For the project" };
            return fx.BlueId.Data.LicenseRequests[r.Id] = r;
        }
        var (yes, no) = (Ask("yes"), Ask("no"));
        var seats = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats;
        var before = seats["drive.standard"];
        using var b = await fx.SignInAsync(fx.UserAdmin);
        Task<HttpResponseMessage> Decide(FakeLicenseRequest r, string verb, string? message = null) => b.SendAsync(HttpMethod.Post, $"/api/billing/license-requests/{r.Id}/{verb}", new { message });
        try
        {
            var waiting = await b.GetJsonAsync<JsonElement>("/api/billing/license-requests?status=PENDING");
            waiting.GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()).Should().Contain([yes.Id, no.Id]);
            (await b.GetAsync("/api/billing/license-requests?status=pending%20")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            // "Share request": colleagues get it by email.
            var share = $"/api/billing/license-requests/{yes.Id}/share";
            (await b.SendAsync(HttpMethod.Post, share, new { emails = new[] { "not an address" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Post, share, new { emails = new[] { tag + "@partner.example" }, note = "Is this fine?" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            fx.Emails.To(tag + "@partner.example").Single().Body.Should().Contain("Is this fine?").And.Contain("drive.standard").And.Contain("/billing/licenses?tab=requests");
            (await b.SendAsync(HttpMethod.Post, "/api/billing/license-requests/none/share", new { emails = new[] { tag + "@partner.example" } })).StatusCode.Should().Be(HttpStatusCode.NotFound);

            seats["drive.standard"] = 0;
            (await Json(await Decide(yes, "approve"))).GetProperty("code").GetString().Should().Be("license_seats_exhausted");
            yes.Status.Should().Be("PENDING");
            seats["drive.standard"] = 1000;
            (await Decide(yes, "approve", " Welcome ")).StatusCode.Should().Be(HttpStatusCode.OK);
            (yes.Status, yes.DecisionMessage).Should().Be(("APPROVED", "Welcome"));
            fx.BlueId.Data.Users[yes.UserId].Licenses.Should().Contain("drive.standard");
            (await Json(await Decide(yes, "deny"))).GetProperty("code").GetString().Should().Be("license_request_decided");
            (await Decide(no, "deny", new string('x', 501))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await Decide(no, "deny")).StatusCode.Should().Be(HttpStatusCode.OK);
            fx.BlueId.Data.Users[no.UserId].Licenses.Should().BeEmpty();
        }
        finally
        {
            seats["drive.standard"] = before;
        }
        (await fx.AuditCountAsync("license.request.approve", yes.Id)).Should().Be(2, "the refused attempt is on record too");
        (await fx.AuditCountAsync("license.request.deny", no.Id)).Should().Be(1);
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.SendAsync(HttpMethod.Post, $"/api/billing/license-requests/{no.Id}/approve", new { message = (string?)null })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task An_approval_can_leave_apps_of_the_license_off()
    {
        // Microsoft's request pane: "Turn apps and services on or off" before approving (docs/11 M-170).
        var tag = "lapp" + Guid.NewGuid().ToString("N")[..6];
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        FakeLicenseRequest Ask(string suffix)
        {
            var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + suffix + "@acme.test", tag + " " + suffix);
            var r = new FakeLicenseRequest { UserId = u.Id, Sku = "drive.standard", Reason = "Apps" };
            return fx.BlueId.Data.LicenseRequests[r.Id] = r;
        }
        var (first, second) = (Ask("a"), Ask("b"));
        var before = tenant.Seats["drive.standard"];
        var hadPlans = tenant.ServicePlans.TryGetValue("drive.standard", out var plans);
        tenant.Seats["drive.standard"] = 1000;
        tenant.ServicePlans["drive.standard"] = [("sync", "Desktop sync"), ("sites", "Sites")];
        using var b = await fx.SignInAsync(fx.UserAdmin);
        try
        {
            var r = await b.SendAsync(HttpMethod.Post, $"/api/billing/license-requests/{first.Id}/approve", new { disabledPlans = new[] { "sync" } });
            r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
            var done = await Json(r);
            done.GetProperty("request").GetProperty("status").GetString().Should().Be("APPROVED");
            done.GetProperty("appsError").ValueKind.Should().Be(JsonValueKind.Null);
            fx.BlueId.Data.Users[first.UserId].DisabledPlans["drive.standard"].Should().Equal("sync");

            var wrong = await Json(await b.SendAsync(HttpMethod.Post, $"/api/billing/license-requests/{second.Id}/approve", new { disabledPlans = new[] { "nope" } }));
            wrong.GetProperty("appsError").GetString().Should().Be("service_plan_unknown", "the license is assigned all the same, and the admin is told");
            (second.Status, fx.BlueId.Data.Users[second.UserId].Licenses.Contains("drive.standard")).Should().Be(("APPROVED", true));
        }
        finally
        {
            tenant.Seats["drive.standard"] = before;
            if (hadPlans) tenant.ServicePlans["drive.standard"] = plans!;
            else tenant.ServicePlans.TryRemove("drive.standard", out _);
        }
    }

    [Fact]
    public async Task The_organizations_own_request_process_is_kept_at_BlueID_and_checked()
    {
        // docs/11 M-170 (BlueID contract 1.57).
        const string Path = "/api/billing/license-request-process";
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        async Task<string?> RefusedAsync(object body)
        {
            var r = await b.SendAsync(HttpMethod.Put, Path, body);
            r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            return (await Json(r)).GetProperty("code").GetString();
        }

        (await b.GetJsonAsync<JsonElement>(Path)).GetProperty("process").GetProperty("value").GetProperty("ownProcess").GetBoolean().Should().BeFalse();
        (await RefusedAsync(new { ownProcess = true, message = "  " })).Should().Be("license_request_policy_message_invalid");
        (await RefusedAsync(new { ownProcess = true, message = "Ask IT", url = "http://it.acme.test" })).Should().Be("license_request_policy_url_invalid");
        try
        {
            (await b.SendAsync(HttpMethod.Put, Path, new { ownProcess = true, message = " Ask IT\nat desk 4 ", url = "https://it.acme.test/licenses" })).StatusCode.Should().Be(HttpStatusCode.OK);
            var saved = (await b.GetJsonAsync<JsonElement>(Path)).GetProperty("process").GetProperty("value");
            (saved.GetProperty("message").GetString(), saved.GetProperty("url").GetString()).Should().Be(("Ask IT\nat desk 4", "https://it.acme.test/licenses"));
            (await fx.AuditCountAsync("policy.license-requests.update", "license-requests")).Should().BeGreaterThan(0);
            using var billing = await fx.SignInAsync(fx.BillingAdmin);
            (await billing.SendAsync(HttpMethod.Put, Path, new { ownProcess = false })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            fx.BlueId.Data.OwnRequestProcessSupported = false;
            var older = (await b.GetJsonAsync<JsonElement>(Path)).GetProperty("process");
            (older.GetProperty("state").GetString(), older.GetProperty("request").GetString()).Should().Be(("AwaitingBlueId", "B-49"));
        }
        finally
        {
            fx.BlueId.Data.OwnRequestProcessSupported = true;
            (await b.SendAsync(HttpMethod.Put, Path, new { ownProcess = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }
}
