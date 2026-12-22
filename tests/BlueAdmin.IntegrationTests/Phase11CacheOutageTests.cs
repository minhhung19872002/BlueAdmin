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
}
