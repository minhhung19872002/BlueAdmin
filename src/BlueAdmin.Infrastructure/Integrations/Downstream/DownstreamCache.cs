using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

/// <summary>Short cache of GET answers (D3). Keyed per tenant + admin + system + path; a write bumps the tenant/system generation.</summary>
public interface IDownstreamCache
{
    Task<string?> GetAsync(string tenant, string sub, string system, string path, CancellationToken ct);
    Task SetAsync(string tenant, string sub, string system, string path, string value, TimeSpan ttl, CancellationToken ct);
    Task BumpAsync(string tenant, string system, CancellationToken ct);
}

/// <summary>
/// Only a cache: when Valkey does not answer, a read is a miss and a write is skipped, so the call itself still goes through. An answer
/// that could not be dropped after a write lives on for its short time at most.
/// </summary>
public sealed partial class ValkeyDownstreamCache(IConnectionMultiplexer valkey, ILogger<ValkeyDownstreamCache> logger) : IDownstreamCache
{
    // RedisTimeoutException is a TimeoutException, not a RedisException.
    private async Task<T?> TryAsync<T>(Func<Task<T?>> run)
    {
        try
        {
            return await run();
        }
        catch (Exception e) when (e is RedisException or TimeoutException)
        {
            LogUnavailable(e.GetType().Name);
            return default;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The cache of downstream answers did not respond ({Error}); going on without it")]
    private partial void LogUnavailable(string error);

    private static string GenKey(string tenant, string system) => $"ba:cg:{tenant}:{system}";

    private async Task<string> KeyAsync(string tenant, string sub, string system, string path)
    {
        var gen = (long?)await valkey.GetDatabase().StringGetAsync(GenKey(tenant, system)) ?? 0;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32];
        return $"ba:c:{tenant}:{sub}:{system}:{gen}:{hash}";
    }

    public Task<string?> GetAsync(string tenant, string sub, string system, string path, CancellationToken ct) => TryAsync<string>(async () =>
    {
        var value = await valkey.GetDatabase().StringGetAsync(await KeyAsync(tenant, sub, system, path));
        return value.IsNullOrEmpty ? null : value.ToString();
    });

    public Task SetAsync(string tenant, string sub, string system, string path, string value, TimeSpan ttl, CancellationToken ct) =>
        TryAsync(async () => await valkey.GetDatabase().StringSetAsync(await KeyAsync(tenant, sub, system, path), value, ttl));

    public Task BumpAsync(string tenant, string system, CancellationToken ct) => TryAsync(async () =>
    {
        var db = valkey.GetDatabase();
        await db.StringIncrementAsync(GenKey(tenant, system));
        return await db.KeyExpireAsync(GenKey(tenant, system), TimeSpan.FromDays(1));
    });
}
