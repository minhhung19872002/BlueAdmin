using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Admin roles in "Add a user" (docs/11 M-061) and the connectivity test (M-294).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11AddUserRolesTests(BlueAdminFixture fx)
{
    private static object Body(string name, params string[] roles) =>
        new { userNameLocalPart = name, domain = "acme.test", displayName = name, licenses = Array.Empty<string>(), roles, password = new { mode = "auto", forceChange = true } };

    private bool Exists(string name) => fx.BlueId.Data.Users.Values.Any(u => u.Upn == name + "@acme.test");

    [Fact]
    public async Task Sign_in_info_goes_by_email_without_the_password()
    {
        // docs/11 M-063.
        var tag = "info" + Guid.NewGuid().ToString("N")[..6];
        using var admin = await fx.SignInAsync(fx.GlobalAdmin);
        var made = await admin.SendAsync(HttpMethod.Post, "/api/users", Body(tag));
        using var doc = JsonDocument.Parse(await made.Content.ReadAsStringAsync());
        var password = doc.RootElement.GetProperty("password").GetString()!;
        var id = doc.RootElement.GetProperty("user").GetProperty("id").GetString()!;
        var path = $"/api/users/{id}/sign-in-info";
        (await admin.SendAsync(HttpMethod.Post, path, new { emails = new[] { "not an address" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await admin.SendAsync(HttpMethod.Post, "/api/users/none/sign-in-info", new { emails = new[] { tag + "@home.example" } })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await admin.SendAsync(HttpMethod.Post, path, new { emails = new[] { tag + "@home.example" } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var mail = fx.Emails.To(tag + "@home.example").Single();
        mail.Body.Should().Contain(tag + "@acme.test").And.Contain(fx.BlueId.Issuer).And.NotContain(password).And.NotContain("{{");
        mail.Subject.Should().Contain(tag + "@acme.test");
        (await fx.AuditCountAsync("user.signInInfo.send", id)).Should().Be(1);
    }

    [Fact]
    public async Task A_new_person_gets_admin_roles_and_a_refusal_comes_before_the_account()
    {
        var tag = "role" + Guid.NewGuid().ToString("N")[..6];
        using (var admin = await fx.SignInAsync(fx.GlobalAdmin))
        {
            var ok = await admin.SendAsync(HttpMethod.Post, "/api/users", Body(tag, "HELPDESK_ADMIN", "GROUPS_ADMIN"));
            ok.StatusCode.Should().Be(HttpStatusCode.Created, await ok.Content.ReadAsStringAsync());
            using var doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
            doc.RootElement.GetProperty("steps").EnumerateArray().Where(s => s.GetProperty("state").GetString() == "Ok").Select(s => s.GetProperty("step").GetString())
                .Should().Contain(["role:HELPDESK_ADMIN", "role:GROUPS_ADMIN"]);
            doc.RootElement.GetProperty("password").GetString().Should().NotBeNullOrEmpty();
            fx.BlueId.Data.Users.Values.Single(u => u.Upn == tag + "@acme.test").AdminRoles.Should().BeEquivalentTo("HELPDESK_ADMIN", "GROUPS_ADMIN");

            (await admin.SendAsync(HttpMethod.Post, "/api/users", Body(tag + "x", "NO_SUCH_ROLE"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            Exists(tag + "x").Should().BeFalse();
        }

        // A user administrator adds people but gives no roles.
        var userAdmin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "ua@acme.test", "UA " + tag, "USER_ADMIN");
        using (var b = await fx.SignInAsync(userAdmin))
        {
            (await b.SendAsync(HttpMethod.Post, "/api/users", Body(tag + "y", "HELPDESK_ADMIN"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            Exists(tag + "y").Should().BeFalse();
            (await b.SendAsync(HttpMethod.Post, "/api/users", Body(tag + "y"))).StatusCode.Should().Be(HttpStatusCode.Created);
        }

        // An old sign-in is asked again before anything is made.
        fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
        try
        {
            using var old = await fx.SignInAsync(fx.GlobalAdmin);
            var r = await old.SendAsync(HttpMethod.Post, "/api/users", Body(tag + "z", "HELPDESK_ADMIN"));
            r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await r.Content.ReadAsStringAsync()).Should().Contain("reauth_required");
            Exists(tag + "z").Should().BeFalse();
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
    }

    [Fact]
    public async Task The_connectivity_test_answers_only_admins_who_read_health_and_limits_the_upload()
    {
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await b.GetJsonAsync<JsonElement>("/api/health/network/test")).TryGetProperty("office", out _).Should().BeTrue();
        (await (await b.GetAsync("/api/health/network/test/download")).Content.ReadAsByteArrayAsync()).Length.Should().Be(1_000_000);
        using var anonymous = fx.Anonymous();
        (await anonymous.GetAsync("/api/health/network/test/download")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public void The_office_with_the_narrowest_egress_range_is_named()
    {
        var offices = new[]
        {
            new NetworkLocation { Id = Guid.NewGuid(), Name = "All", EgressRanges = ["203.0.0.0/16"] },
            new NetworkLocation { Id = Guid.NewGuid(), Name = "Hanoi", EgressRanges = ["203.0.113.0/24", "2001:db8::/32"] },
        };
        NetworkLocationRules.OfficeOf("203.0.113.9", offices)!.Name.Should().Be("Hanoi");
        NetworkLocationRules.OfficeOf("::ffff:203.0.5.1", offices)!.Name.Should().Be("All");
        NetworkLocationRules.OfficeOf("2001:db8::1", offices)!.Name.Should().Be("Hanoi");
        NetworkLocationRules.OfficeOf("198.51.100.1", offices).Should().BeNull();
        NetworkLocationRules.OfficeOf(null, offices).Should().BeNull();
    }
}
