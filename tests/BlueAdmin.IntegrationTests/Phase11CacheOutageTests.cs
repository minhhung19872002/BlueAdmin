using System.Net;
using BlueAdmin.Api.Http;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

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
    public async Task A_read_or_a_write_that_never_began_is_answered_with_try_again_when_a_store_is_away()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        await fx.WithoutValkeyAsync(async () =>
        {
            var read = await b.GetAsync("/api/me");
            read.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
            read.Headers.RetryAfter.Should().NotBeNull();
            (await read.Content.ReadAsStringAsync()).Should().Contain("temporarily_unavailable");

            var write = await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2, weeks = 0 });
            write.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, "the session could not be checked, so nothing was written");
        });
    }

    [Theory]
    [InlineData("GET", true, 503)]
    [InlineData("PUT", false, 503)]
    [InlineData("PUT", true, 500)]
    public async Task A_write_under_way_is_not_invited_to_be_repeated(string method, bool reached, int status)
    {
        RequestDelegate fails = _ => throw new RedisTimeoutException(CommandFlags.None, "no answer", CommandStatus.Unknown);
        var middleware = new ErrorHandlingMiddleware(reached ? ctx => ErrorHandlingMiddleware.MarkReachedAsync(ctx, fails) : fails, NullLogger<ErrorHandlingMiddleware>.Instance);
        var ctx = new DefaultHttpContext();
        ctx.Request.Method = method;
        await middleware.InvokeAsync(ctx);
        ctx.Response.StatusCode.Should().Be(status);
    }
}
