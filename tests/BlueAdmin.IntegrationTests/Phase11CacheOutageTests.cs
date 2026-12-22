using System.Net;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>The cache of downstream answers is only a cache (D26): without Valkey a read is a miss and writes are skipped.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11CacheOutageTests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Calls_go_on_without_the_cache_when_Valkey_does_not_answer()
    {
        var cache = fx.App.Services.GetRequiredService<IDownstreamCache>();
        var tenant = "cache-" + Guid.NewGuid().ToString("N");
        Task<string?> Get() => cache.GetAsync(tenant, "sub", "ID", "/x", default);
        await cache.SetAsync(tenant, "sub", "ID", "/x", "kept", TimeSpan.FromMinutes(5), default);
        (await Get()).Should().Be("kept");

        await fx.WithoutValkeyAsync(async () =>
        {
            (await Get()).Should().BeNull("a cache that does not answer is a miss, not an error");
            await cache.SetAsync(tenant, "sub", "ID", "/y", "skipped", TimeSpan.FromMinutes(5), default);
            await cache.BumpAsync(tenant, "ID", default);
        });

        await cache.BumpAsync(tenant, "ID", default);
        (await Get()).Should().BeNull("a write still drops the cached answers once Valkey is back");
    }

    [Fact]
    public async Task Only_a_read_is_answered_with_try_again_when_a_store_is_away()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        await fx.WithoutValkeyAsync(async () =>
        {
            var read = await b.GetAsync("/api/me");
            read.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            read.Headers.RetryAfter.Should().NotBeNull();
            (await read.Content.ReadAsStringAsync()).Should().Contain("temporarily_unavailable");

            var write = await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 0 });
            write.StatusCode.Should().Be(HttpStatusCode.InternalServerError, "a write may already be made, so nobody is told to repeat it");
        });
    }
}
