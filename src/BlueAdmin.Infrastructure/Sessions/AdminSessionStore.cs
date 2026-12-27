using System.Text.Json;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Sessions;

public sealed class CachedToken
{
    public string AccessToken { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>Server half of an admin session (D1): BlueID tokens never leave the server.</summary>
public sealed class AdminSession
{
    public string Id { get; set; } = "";
    public string Sub { get; set; } = "";
    public string TenantId { get; set; } = "";
    public string? BlueIdSid { get; set; }
    public string? RefreshToken { get; set; }
    public string? IdToken { get; set; }
    public DateTimeOffset AuthTime { get; set; }

    /// <summary><c>iat</c> of the sign-in: a revocation ends the sessions of sign-ins up to its time (BlueID contract 7.5).</summary>
    public DateTimeOffset IssuedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>The admin roles in the newest token of this session, and when BlueID wrote it; null = no token since the sign-in.</summary>
    public IReadOnlyList<string>? Roles { get; set; }
    public DateTimeOffset? RolesAt { get; set; }

    /// <summary>Access tokens per "resource scope".</summary>
    public Dictionary<string, CachedToken> Tokens { get; set; } = [];
}

public interface IAdminSessionStore
{
    Task SaveAsync(AdminSession session, CancellationToken ct);
    Task<AdminSession?> GetAsync(string id, CancellationToken ct);
    Task DeleteAsync(string id, CancellationToken ct);

    /// <summary>Ends every BlueAdmin session of a BlueID session (back-channel logout).</summary>
    Task<int> DeleteByBlueIdSidAsync(string sid, CancellationToken ct);

    /// <summary>Ends every BlueAdmin session of a person (back-channel logout of the person).</summary>
    Task<int> DeleteBySubAsync(string sub, CancellationToken ct);

    /// <summary>Ends a person's BlueAdmin sessions signed in at or before <paramref name="toe"/> (user disabled, sessions revoked).</summary>
    Task<int> DeleteBySubAsync(string sub, DateTimeOffset toe, CancellationToken ct);

    /// <summary>Forgets the access tokens of every session of a person: the next call gets new ones, with the roles the person has now.</summary>
    Task DropTokensAsync(string sub, CancellationToken ct);

    /// <summary>Short exclusive lock for one session (refresh tokens rotate: two parallel refreshes would revoke the chain).</summary>
    Task<IAsyncDisposable?> LockAsync(string id, TimeSpan wait, CancellationToken ct);
}

/// <summary>Valkey store. Idle timeout 60 min, absolute 12 h (spec 8: short admin sessions).</summary>
public sealed class ValkeyAdminSessionStore(IConnectionMultiplexer valkey) : IAdminSessionStore
{
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(60);
    public static readonly TimeSpan Absolute = TimeSpan.FromHours(12);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static string Key(string id) => "ba:sess:" + id;
    private static string SidKey(string sid) => "ba:sid:" + sid;
    private static string SubKey(string sub) => "ba:sub:" + sub;

    public async Task SaveAsync(AdminSession session, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        var remaining = session.CreatedAt + Absolute - DateTimeOffset.UtcNow;
        var ttl = remaining < Idle ? remaining : Idle;
        if (ttl <= TimeSpan.Zero)
        {
            await DeleteAsync(session.Id, ct);
            return;
        }
        await db.StringSetAsync(Key(session.Id), JsonSerializer.Serialize(session, Json), ttl);
        if (session.BlueIdSid is not null)
        {
            await db.SetAddAsync(SidKey(session.BlueIdSid), session.Id);
            await db.KeyExpireAsync(SidKey(session.BlueIdSid), Absolute);
        }
        await db.SetAddAsync(SubKey(session.Sub), session.Id);
        await db.KeyExpireAsync(SubKey(session.Sub), Absolute);
    }

    public async Task<AdminSession?> GetAsync(string id, CancellationToken ct)
    {
        var value = await valkey.GetDatabase().StringGetAsync(Key(id));
        return value.IsNullOrEmpty ? null : JsonSerializer.Deserialize<AdminSession>(value.ToString(), Json);
    }

    public Task DeleteAsync(string id, CancellationToken ct) => valkey.GetDatabase().KeyDeleteAsync(Key(id));

    public Task<int> DeleteByBlueIdSidAsync(string sid, CancellationToken ct) => DeleteSetAsync(SidKey(sid));

    public Task<int> DeleteBySubAsync(string sub, CancellationToken ct) => DeleteSetAsync(SubKey(sub));

    public async Task<int> DeleteBySubAsync(string sub, DateTimeOffset toe, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        var n = 0;
        foreach (var id in await db.SetMembersAsync(SubKey(sub)))
        {
            if (await GetAsync(id.ToString(), ct) is { } session && session.IssuedAt > toe) continue;
            if (await db.KeyDeleteAsync(Key(id.ToString()))) n++;
            await db.SetRemoveAsync(SubKey(sub), id);
        }
        return n;
    }

    public async Task DropTokensAsync(string sub, CancellationToken ct)
    {
        foreach (var id in await valkey.GetDatabase().SetMembersAsync(SubKey(sub)))
        {
            // Under the lock: a refresh going on has a new refresh token to store.
            await using var held = await LockAsync(id.ToString(), TimeSpan.FromSeconds(8), ct);
            if (held is null || await GetAsync(id.ToString(), ct) is not { Tokens.Count: > 0 } session) continue;
            session.Tokens.Clear();
            await SaveAsync(session, ct);
        }
    }

    private async Task<int> DeleteSetAsync(string setKey)
    {
        var db = valkey.GetDatabase();
        var ids = await db.SetMembersAsync(setKey);
        var n = 0;
        foreach (var id in ids)
        {
            if (await db.KeyDeleteAsync(Key(id.ToString()))) n++;
        }
        await db.KeyDeleteAsync(setKey);
        return n;
    }

    public async Task<IAsyncDisposable?> LockAsync(string id, TimeSpan wait, CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        var key = Key(id) + ":lock";
        var token = Guid.NewGuid().ToString("N");
        var until = DateTimeOffset.UtcNow + wait;
        while (DateTimeOffset.UtcNow < until)
        {
            if (await db.LockTakeAsync(key, token, TimeSpan.FromSeconds(15))) return new Releaser(db, key, token);
            await Task.Delay(50, ct);
        }
        return null;
    }

    private sealed class Releaser(IDatabase db, string key, string token) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await db.LockReleaseAsync(key, token);
    }
}
