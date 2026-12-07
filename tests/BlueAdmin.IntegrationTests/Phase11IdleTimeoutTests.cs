using System.Net;
using System.Text.Json;
using BlueAdmin.Infrastructure.Sessions;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace BlueAdmin.IntegrationTests;

/// <summary>Idle session timeout of the organization (inventory A-063).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11IdleTimeoutTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task A_session_idle_longer_than_the_organizations_limit_is_over()
    {
        var tag = "idle" + Guid.NewGuid().ToString("N")[..6];
        var admin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Idle " + tag, "GLOBAL_ADMIN");
        using var b = await fx.SignInAsync(admin);
        (await b.SendAsync(HttpMethod.Put, "/api/settings/idle-timeout", new { minutes = 20 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.SendAsync(HttpMethod.Put, "/api/settings/idle-timeout", new { minutes = 15 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        try
        {
            (await b.SendAsync(HttpMethod.Put, "/api/settings/idle-timeout", new { minutes = 15 })).EnsureSuccessStatusCode();
            (await b.GetJsonAsync<JsonElement>("/api/me")).GetProperty("idleTimeoutMinutes").GetInt32().Should().Be(15);
            (await fx.AuditCountAsync("setting.idleTimeout.update", "idleTimeout")).Should().BeGreaterThan(0);

            // Ten idle minutes are within the limit; twenty are not.
            await AgeSessionsAsync(admin.Id, TimeSpan.FromMinutes(10));
            (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK);
            await AgeSessionsAsync(admin.Id, TimeSpan.FromMinutes(20));
            (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
        finally
        {
            using var reset = await fx.SignInAsync(fx.GlobalAdmin);
            (await reset.SendAsync(HttpMethod.Put, "/api/settings/idle-timeout", new { minutes = (int?)null })).EnsureSuccessStatusCode();
        }
    }

    private async Task AgeSessionsAsync(string sub, TimeSpan idle)
    {
        var valkey = fx.App.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
        var store = fx.App.Services.GetRequiredService<IAdminSessionStore>();
        foreach (var id in await valkey.SetMembersAsync("ba:sub:" + sub))
        {
            var session = await store.GetAsync(id.ToString(), default);
            if (session is null) continue;
            session.LastSeenAt = DateTimeOffset.UtcNow - idle;
            await store.SaveAsync(session, default);
        }
    }
}
