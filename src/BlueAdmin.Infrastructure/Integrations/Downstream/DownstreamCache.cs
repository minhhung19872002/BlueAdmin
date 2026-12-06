using System.Security.Cryptography;
using System.Text;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

/// <summary>Short cache of GET answers (D3). Keyed per tenant + admin + system + path; a write bumps the tenant/system generation.</summary>
public interface IDownstreamCache
{
    Task<string?> GetAsync(string tenant, string sub, string system, string path, CancellationToken ct);
    Task SetAsync(string tenant, string sub, string system, string path, string value, TimeSpan ttl, CancellationToken ct);
    Task BumpAsync(string tenant, string system, CancellationToken ct);
}

public sealed class ValkeyDownstreamCache(IConnectionMultiplexer valkey) : IDownstreamCache
{
    private static string GenKey(string tenant, string system) => $"ba:cg:{tenant}:{system}";

    private async Task<string> KeyAsync(string tenant, string sub, string system, string path)
    {
        var gen = (long?)await valkey.GetDatabase().StringGetAsync(GenKey(tenant, system)) ?? 0;
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32];
        return $"ba:c:{tenant}:{sub}:{system}:{gen}:{hash}";
    }

    public async Task<string?> GetAsync(string tenant, string sub, string system, string path, CancellationToken ct)
    {
        var value = await valkey.GetDatabase().StringGetAsync(await KeyAsync(tenant, sub, system, path));
        return value.IsNullOrEmpty ? null : value.ToString();
    }

    public async Task SetAsync(string tenant, string sub, string system, string path, string value, TimeSpan ttl, CancellationToken ct) =>
        await valkey.GetDatabase().StringSetAsync(await KeyAsync(tenant, sub, system, path), value, ttl);

    public async Task BumpAsync(string tenant, string system, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        await db.StringIncrementAsync(GenKey(tenant, system));
        await db.KeyExpireAsync(GenKey(tenant, system), TimeSpan.FromDays(1));
    }
}
