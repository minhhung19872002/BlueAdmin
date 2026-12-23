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
}
