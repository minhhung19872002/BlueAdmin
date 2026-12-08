using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Admin API for scripts (inventory A-009): the OpenAPI description of /api and BlueID tokens of the command-line client (1.31).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11ApiAccessTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task OpenAPI_describes_the_admin_api_to_signed_in_admins_only()
    {
        using (var anon = fx.Anonymous())
        {
            (await anon.GetAsync("/api/openapi.json")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        using var a = await fx.SignInAsync(fx.UserAdmin);
        var r = await a.GetAsync("/api/openapi.json");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        r.Content.Headers.ContentType!.MediaType.Should().Be("application/json");
        var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        doc.GetProperty("openapi").GetString().Should().StartWith("3.1");
        doc.GetProperty("info").GetProperty("title").GetString().Should().Be("BlueAdmin API");
        var paths = doc.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain("/api/users").And.Contain("/api/groups").And.Contain("/api/support/requests");
        paths.Should().OnlyContain(p => p.StartsWith("/api/"), "sign-in, events and jobs are not part of the admin API");
        paths.Should().NotContain("/api/openapi.json");

        // The "Admin API" page: what a script signs in with (BlueID 1.31).
        var access = await a.GetJsonAsync<JsonElement>("/api/api-access");
        access.GetProperty("enabled").GetBoolean().Should().BeTrue();
        access.GetProperty("clientId").GetString().Should().Be("blueadmin-cli");
        access.GetProperty("scope").GetString().Should().Be("openid offline_access admin.center");
        access.GetProperty("resource").GetString().Should().Be("https://api.admin.blue.test");
        access.GetProperty("deviceEndpoint").GetString().Should().EndWith("/connect/device");
    }

    private HttpClient Script(string token)
    {
        // No cookie container: a script has only its BlueID token.
        var c = new HttpClient(fx.Server.CreateHandler()) { BaseAddress = new Uri("https://localhost") };
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    [Fact]
    public async Task A_script_calls_the_api_with_its_blueid_token_and_blueadmin_exchanges_it_per_resource()
    {
        var tid = BlueAdminFixture.TenantA;
        using var script = Script(fx.BlueId.ScriptToken(fx.GlobalAdmin));
        try
        {
            var me = await script.GetFromJsonAsync<JsonElement>("/api/me");
            me.GetProperty("sub").GetString().Should().Be(fx.GlobalAdmin.Id);

            // /admin/v1 through the built-in exchange (admin.readwrite); one exchange per resource and scope while it lives.
            (await script.GetFromJsonAsync<JsonElement>("/api/apps/permissions")).GetProperty("consents").GetProperty("state").GetString().Should().Be("Ok");
            var before = fx.BlueId.ExchangeCount;
            (await script.GetFromJsonAsync<JsonElement>("/api/apps/permissions")).GetProperty("external").GetProperty("state").GetString().Should().Be("Ok");
            fx.BlueId.ExchangeCount.Should().Be(before, "the exchanged token is kept until a minute before it ends");

            // A write needs no CSRF header with a bearer token, and is audited as the person's.
            var audited = await fx.AuditCountAsync("app.external.add", "partner-crm");
            var added = await script.PostAsJsonAsync("/api/apps/external", new { clientId = "partner-crm" });
            added.StatusCode.Should().Be(HttpStatusCode.OK, await added.Content.ReadAsStringAsync());
            (await fx.AuditCountAsync("app.external.add", "partner-crm")).Should().Be(audited + 1);

            // /directory/v1 needs directory.*: BlueID 1.32 (B-27) exchanges them too.
            var users = await script.GetFromJsonAsync<JsonElement>("/api/users?view=active&top=20");
            users.GetProperty("users").GetProperty("state").GetString().Should().Be("Ok");
            // A BlueID that refuses them: the source says the exchange is not configured, nothing breaks.
            fx.BlueId.ExchangeDirectoryScopes = false;
            try
            {
                // Another person's script: its exchange is not in the cache yet.
                using var other = Script(fx.BlueId.ScriptToken(fx.UserAdmin));
                var refused = await other.GetFromJsonAsync<JsonElement>("/api/users?view=active&top=20");
                refused.GetProperty("users").GetProperty("state").GetString().Should().Be("NotConfigured");
            }
            finally
            {
                fx.BlueId.ExchangeDirectoryScopes = true;
            }
        }
        finally
        {
            fx.BlueId.ExternalApps.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Only_a_persons_token_of_the_command_line_client_with_admin_center_opens_the_api()
    {
        foreach (var token in new[]
        {
            fx.BlueId.ScriptToken(fx.GlobalAdmin, clientId: "some-other-app"),
            fx.BlueId.ScriptToken(fx.GlobalAdmin, scope: "something.else"),
            fx.BlueId.ScriptToken(fx.GlobalAdmin, idtyp: "app"),
            "not-a-token",
        })
        {
            using var c = Script(token);
            (await c.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await c.PostAsJsonAsync("/api/apps/external", new { clientId = "partner-crm" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }

        // The person's own roles decide, as on the web.
        using (var helpdesk = Script(fx.BlueId.ScriptToken(fx.HelpdeskAdmin)))
        {
            (await helpdesk.GetAsync("/api/apps/permissions")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }

        // A sensitive action needs a recent sign-in: the script signs in again (device code) after the window.
        fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
        try
        {
            using var old = Script(fx.BlueId.ScriptToken(fx.GlobalAdmin));
            var r = await old.PostAsJsonAsync("/api/apps/consents", new { applicationId = Guid.NewGuid(), scopes = new[] { "openid" } });
            r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await r.Content.ReadAsStringAsync()).Should().Contain("reauth_required");
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
    }
}
