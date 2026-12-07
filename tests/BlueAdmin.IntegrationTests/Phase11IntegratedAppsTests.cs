using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Integrated apps (inventory A-066): BlueID's enterprise apps, contract 4.5.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11IntegratedAppsTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + " " + Guid.NewGuid().ToString("N")[..6];

    [Fact]
    public async Task An_app_admin_adds_a_SAML_app_assigns_it_and_requires_assignment_for_an_OIDC_app()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var appAdmin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "apps" + tag + "@acme.test", "Apps " + tag, "APP_ADMIN");
        var oidc = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "OIDC", Name = Unique("Portal"), ClientId = "portal-" + tag };
        fx.BlueId.EnterpriseApps[oidc.Id] = oidc;
        using var b = await fx.SignInAsync(appAdmin);

        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Contain("AppsWrite");

        // Either the SP metadata or the entity ID and ACS; an http ACS is refused here before BlueID.
        (await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "No ACS", entityId = "urn:x" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "Plain", entityId = "urn:x", acsUrl = "http://x.example/acs" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var name = Unique("Payroll");
        var metadata = $"""<EntityDescriptor xmlns="urn:oasis:names:tc:SAML:2.0:metadata" entityID="https://payroll{tag}.example/sp"><SPSSODescriptor protocolSupportEnumeration="urn:oasis:names:tc:SAML:2.0:protocol"><AssertionConsumerService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST" Location="https://payroll{tag}.example/acs" index="0"/></SPSSODescriptor></EntityDescriptor>""";
        var created = await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name, metadataXml = metadata, assignmentRequired = true, enabled = true });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var saml = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
        saml.GetProperty("entityId").GetString().Should().Be($"https://payroll{tag}.example/sp", "BlueID reads the entity ID from the metadata");
        var samlId = saml.GetProperty("id").GetString()!;
        (await fx.AuditCountAsync("app.saml.create", name)).Should().BeGreaterThan(0, "no id before BlueID makes it, and the entity ID may come from the metadata");

        var list = await b.GetJsonAsync<JsonElement>("/api/apps");
        list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var apps = list.GetProperty("apps").GetProperty("value");
        apps.GetProperty("idp").GetProperty("metadataUrl").GetString().Should().EndWith("/metadata");
        apps.GetProperty("saml").EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain(name);
        apps.GetProperty("oidc").EnumerateArray().Select(x => x.GetProperty("clientId").GetString()).Should().Contain(oidc.ClientId);

        // Assign a user and a group; exactly one of them per assignment.
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Payroll team"));
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { userId = appAdmin.Id, groupId = group.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { userId = appAdmin.Id, name })).EnsureSuccessStatusCode();
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { groupId = group.Id, name })).EnsureSuccessStatusCode();
        var assigned = (await b.GetJsonAsync<JsonElement>($"/api/apps/{samlId}/assignments")).GetProperty("value");
        assigned.GetArrayLength().Should().Be(2);
        assigned.EnumerateArray().Select(x => x.GetProperty("groupName").GetString()).Should().Contain(group.DisplayName);
        var userAssignment = assigned.EnumerateArray().Single(x => x.GetProperty("userId").GetString() == appAdmin.Id).GetProperty("id").GetString()!;
        (await b.SendAsync(HttpMethod.Delete, $"/api/apps/assignments/{userAssignment}?name={Uri.EscapeDataString(name)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.EnterpriseApps[samlId].Assignments.Should().HaveCount(1);
        (await fx.AuditCountAsync("app.assign", samlId)).Should().Be(2);

        (await b.SendAsync(HttpMethod.Put, $"/api/apps/oidc/{oidc.Id}/assignment-required", new { required = true, name = oidc.Name })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        oidc.AssignmentRequired.Should().BeTrue();

        (await b.SendAsync(HttpMethod.Delete, $"/api/apps/saml/{samlId}?name={Uri.EscapeDataString(name)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.EnterpriseApps.Should().NotContainKey(samlId);
        fx.BlueId.EnterpriseApps.TryRemove(oidc.Id, out _);
    }

    [Fact]
    public async Task Readers_see_apps_but_cannot_change_them_and_helpdesk_cannot_see_them()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var reader = await fx.SignInAsync(fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "reader" + tag + "@acme.test", "Reader " + tag, "GLOBAL_READER"));
        var list = await reader.GetJsonAsync<JsonElement>("/api/apps");
        list.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await reader.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "x", entityId = "urn:x", acsUrl = "https://x.example/acs" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/apps")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
