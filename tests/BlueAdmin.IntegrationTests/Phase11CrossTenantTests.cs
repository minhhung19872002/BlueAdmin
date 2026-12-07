using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Cross-tenant access (inventory A-067): BlueID's cross-tenant settings, contract 4.1 and 4.6.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11CrossTenantTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Sets_the_default_and_a_partner_found_by_domain_then_removes_the_partner()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            var get = await b.GetJsonAsync<JsonElement>("/api/settings/cross-tenant");
            get.GetProperty("canEdit").GetBoolean().Should().BeTrue();
            get.GetProperty("policy").GetProperty("value").GetProperty("default").GetProperty("inboundAllowed").GetBoolean().Should().BeTrue("unset = guests in and out");

            // The default says every value.
            (await b.SendAsync(HttpMethod.Put, "/api/settings/cross-tenant", new { inboundAllowed = true, inboundTrustMfa = false, outboundAllowed = true }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var def = await b.SendAsync(HttpMethod.Put, "/api/settings/cross-tenant", new
            {
                inboundAllowed = true, inboundTrustMfa = true, outboundAllowed = false,
                externalAccessInbound = false, externalAccessOutbound = false, directConnectInbound = false, directConnectOutbound = false,
            });
            def.StatusCode.Should().Be(HttpStatusCode.OK, await def.Content.ReadAsStringAsync());

            // Allow list: the partner by its verified domain, external access on for it only; direct connect follows the default.
            (await b.SendAsync(HttpMethod.Put, "/api/settings/cross-tenant", new { partnerDomain = "nowhere.example", inboundAllowed = true, inboundTrustMfa = false, outboundAllowed = true }))
                .StatusCode.Should().Be(HttpStatusCode.NotFound);
            var partner = await b.SendAsync(HttpMethod.Put, "/api/settings/cross-tenant", new
            {
                partnerDomain = "Other.test", inboundAllowed = true, inboundTrustMfa = false, outboundAllowed = true,
                externalAccessInbound = true, externalAccessOutbound = true, directConnectInbound = (bool?)null, directConnectOutbound = (bool?)null,
            });
            partner.StatusCode.Should().Be(HttpStatusCode.OK, await partner.Content.ReadAsStringAsync());
            var row = JsonDocument.Parse(await partner.Content.ReadAsStringAsync()).RootElement.GetProperty("policy").GetProperty("value").GetProperty("partners")
                .EnumerateArray().Single(p => p.GetProperty("tenantId").GetString() == BlueAdminFixture.TenantB);
            row.GetProperty("name").GetString().Should().Be("Other");
            row.GetProperty("settings").GetProperty("externalAccessInbound").GetBoolean().Should().BeTrue();
            row.GetProperty("settings").GetProperty("directConnectInbound").ValueKind.Should().Be(JsonValueKind.Null, "null follows the default");
            (await fx.AuditCountAsync("policy.cross-tenant.update", "other.test")).Should().BeGreaterThan(0);

            (await b.SendAsync(HttpMethod.Delete, $"/api/settings/cross-tenant/partners/{BlueAdminFixture.TenantB}?name=Other")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await b.GetJsonAsync<JsonElement>("/api/settings/cross-tenant")).GetProperty("policy").GetProperty("value").GetProperty("partners").GetArrayLength().Should().Be(0);
            (await fx.AuditCountAsync("policy.cross-tenant.partner.delete", BlueAdminFixture.TenantB)).Should().BeGreaterThan(0);

            using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/settings/cross-tenant/partners/{BlueAdminFixture.TenantB}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/cross-tenant", out _);
        }
    }
}
