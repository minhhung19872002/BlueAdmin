using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Directory sync status (inventory A-069): BlueID's provisioning clients and federated identity providers.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11DirectorySyncTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Shows_sync_clients_and_identity_providers_to_readers_only()
    {
        fx.BlueId.ProvisioningClients[BlueAdminFixture.TenantA] =
        [
            new JsonObject
            {
                ["id"] = "c1", ["name"] = "HR system", ["kind"] = "token", ["enabled"] = true, ["passThrough"] = false, ["online"] = false,
                ["lastUsedAt"] = DateTimeOffset.UtcNow.AddMinutes(-7).ToString("O"), ["lastSyncReport"] = null, ["createdAt"] = DateTimeOffset.UtcNow.AddDays(-30).ToString("O"),
            },
            new JsonObject
            {
                ["id"] = "a1", ["name"] = "Office LDAP", ["kind"] = "agent", ["enabled"] = true, ["passThrough"] = true, ["online"] = true,
                ["lastUsedAt"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"), ["lastSyncReport"] = new JsonObject
                {
                    ["mode"] = "delta", ["startedAt"] = DateTimeOffset.UtcNow.AddMinutes(-2).ToString("O"), ["finishedAt"] = DateTimeOffset.UtcNow.AddMinutes(-1).ToString("O"), ["intervalSeconds"] = 900,
                    ["users"] = new JsonObject { ["read"] = 9, ["created"] = 2, ["updated"] = 5, ["unchanged"] = 1, ["disabled"] = 0, ["failed"] = 1 },
                    ["groups"] = new JsonObject { ["read"] = 1, ["created"] = 0, ["updated"] = 0, ["unchanged"] = 1, ["failed"] = 0 },
                    ["errors"] = new JsonArray("user ann@acme.test: no mail"),
                },
                ["createdAt"] = DateTimeOffset.UtcNow.AddDays(-3).ToString("O"),
            },
        ];
        fx.BlueId.IdentityProviders[BlueAdminFixture.TenantA] =
        [
            new JsonObject
            {
                ["id"] = "p1", ["name"] = "Partner IdP", ["type"] = "saml", ["enabled"] = true, ["jitProvisioning"] = true, ["trustMfa"] = false,
                ["domains"] = new JsonArray("fed.acme.test"), ["certificates"] = new JsonArray(new JsonObject { ["thumbprint"] = "AB", ["subject"] = "CN=idp", ["notAfter"] = DateTimeOffset.UtcNow.AddDays(20).ToString("O") }),
            },
        ];
        fx.BlueId.ConnectionProblems[BlueAdminFixture.TenantA] =
            [new JsonObject { ["kind"] = "APP_PROVISIONING", ["id"] = "app1", ["name"] = "Wiki", ["problem"] = "FAILING", ["since"] = DateTimeOffset.UtcNow.AddHours(-5).ToString("O") }];
        try
        {
            using var reader = await fx.SignInAsync(fx.GlobalAdmin);
            var d = await reader.GetJsonAsync<JsonElement>("/api/health/directory-sync");
            var clients = d.GetProperty("provisioning").GetProperty("value").GetProperty("clients");
            clients.GetArrayLength().Should().Be(2);
            clients[1].GetProperty("lastSyncReport").GetProperty("users").GetProperty("updated").GetInt32().Should().Be(5);
            var idp = d.GetProperty("federation").GetProperty("value").GetProperty("providers")[0];
            idp.GetProperty("domains")[0].GetString().Should().Be("fed.acme.test");
            idp.GetProperty("certificates")[0].GetProperty("notAfter").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.UtcNow);

            var problem = d.GetProperty("problems").GetProperty("value")[0];
            problem.GetProperty("name").GetString().Should().Be("Wiki");
            problem.GetProperty("problem").GetString().Should().Be("FAILING");

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.GetAsync("/api/health/directory-sync")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.BlueId.ConnectionProblems.TryRemove(BlueAdminFixture.TenantA, out _);
            fx.BlueId.ProvisioningClients.TryRemove(BlueAdminFixture.TenantA, out _);
            fx.BlueId.IdentityProviders.TryRemove(BlueAdminFixture.TenantA, out _);
        }
    }
}
