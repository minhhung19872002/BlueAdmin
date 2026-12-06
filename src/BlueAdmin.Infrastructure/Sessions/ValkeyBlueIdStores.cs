using System.Security.Claims;
using BlueID.AspNetCore;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Sessions;

/// <summary>
/// Shared revocations for several BlueAdmin processes, following the rules of BlueID docs/11 section 7 (IBlueIdRevocations):
/// a user revocation refuses tokens with iat ≤ toe, never weakens, sessions by sid, a suspended tenant until resumed.
/// </summary>
public sealed class ValkeyRevocations(IConnectionMultiplexer valkey, IOptions<BlueIdOptions> options) : IBlueIdRevocations
{
    // Only raises the stored time (never weakens: an older event does not replace a newer revocation).
    private const string RaiseScript = """
        local cur = redis.call('HGET', KEYS[1], 'toe')
        if (not cur) or tonumber(cur) <= tonumber(ARGV[1]) then
          redis.call('HSET', KEYS[1], 'toe', ARGV[1], 'reason', ARGV[2])
        end
        if tonumber(ARGV[3]) > 0 then redis.call('PEXPIRE', KEYS[1], ARGV[3]) end
        return 1
        """;

    private TimeSpan Retention => options.Value.RevocationRetention > TimeSpan.Zero ? options.Value.RevocationRetention : TimeSpan.FromMinutes(75);

    private Task RaiseAsync(string key, DateTimeOffset toe, string reason, TimeSpan? ttl) =>
        valkey.GetDatabase().ScriptEvaluateAsync(RaiseScript, [key], [toe.ToUnixTimeMilliseconds(), reason, (long)(ttl?.TotalMilliseconds ?? 0)]);

    public Task RevokeUserAsync(string tenantId, string sub, DateTimeOffset toe, string reason, CancellationToken ct) =>
        RaiseAsync("blueid:rev:user:" + sub, toe, reason, Retention);

    public async Task RevokeSessionsAsync(IEnumerable<string> sessionIds, DateTimeOffset toe, string reason, CancellationToken ct)
    {
        foreach (var sid in sessionIds) await RaiseAsync("blueid:rev:sid:" + sid, toe, reason, Retention);
    }

    public Task SuspendTenantAsync(string tenantId, DateTimeOffset toe, CancellationToken ct) =>
        RaiseAsync("blueid:rev:tenant:" + tenantId, toe, "tenant_suspended", null);

    public Task ResumeTenantAsync(string tenantId, CancellationToken ct) =>
        valkey.GetDatabase().KeyDeleteAsync("blueid:rev:tenant:" + tenantId);

    public async Task<Revocation?> CheckAsync(ClaimsPrincipal principal, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        var tid = principal.FindFirst("tid")?.Value;
        if (tid is not null && await Read(db, "blueid:rev:tenant:" + tid) is { } tenant) return tenant;

        var sid = principal.FindFirst("sid")?.Value;
        if (sid is not null && await Read(db, "blueid:rev:sid:" + sid) is { } session) return session;

        var sub = principal.FindFirst("sub")?.Value;
        if (sub is not null && await Read(db, "blueid:rev:user:" + sub) is { } user)
        {
            var iat = long.TryParse(principal.FindFirst("iat")?.Value, out var i) ? DateTimeOffset.FromUnixTimeSeconds(i) : DateTimeOffset.MinValue;
            if (iat <= user.Toe) return user;
        }
        return null;
    }

    private static async Task<Revocation?> Read(IDatabase db, string key)
    {
        var values = await db.HashGetAsync(key, ["toe", "reason"]);
        if (values[0].IsNull) return null;
        return new Revocation(values[1].ToString(), DateTimeOffset.FromUnixTimeMilliseconds((long)values[0]));
    }
}

/// <summary>Shared event store (docs/11 section 7, IBlueIdEventStore): jti ≥ 7 days, per-subject seq only ever raised.</summary>
public sealed class ValkeyEventStore(IConnectionMultiplexer valkey) : IBlueIdEventStore
{
    private const string MaxScript = """
        local cur = redis.call('GET', KEYS[1])
        if (not cur) or tonumber(cur) < tonumber(ARGV[1]) then redis.call('SET', KEYS[1], ARGV[1]) end
        return 1
        """;

    public async Task<bool> SeenAsync(string jti, CancellationToken ct) => await valkey.GetDatabase().KeyExistsAsync("blueid:jti:" + jti);

    public async Task<long> LastSeqAsync(string subjectType, string subjectId, CancellationToken ct)
    {
        var v = await valkey.GetDatabase().StringGetAsync("blueid:seq:" + subjectType + ":" + subjectId);
        return v.IsNull ? 0 : (long)v;
    }

    public async Task MarkAsync(string jti, string subjectType, string subjectId, long seq, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        await db.StringSetAsync("blueid:jti:" + jti, "1", TimeSpan.FromDays(8));
        await db.ScriptEvaluateAsync(MaxScript, ["blueid:seq:" + subjectType + ":" + subjectId], [seq]);
    }
}
