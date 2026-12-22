using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Sessions;

/// <summary>The current admin's roles over organizational units, from BlueID (docs/11 M-146).</summary>
public interface IUnitAccess
{
    Task<UnitScope?> GetAsync(CancellationToken ct);
}

/// <summary>
/// Kept in Valkey for two minutes, so a role given or taken away at BlueID shows soon without a call per request. While BlueID does not
/// answer, the last answer serves for up to an hour: it only decides what to show, BlueID checks every call itself.
/// </summary>
public sealed class ValkeyUnitAccess(IConnectionMultiplexer valkey, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock) : IUnitAccess
{
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Kept = TimeSpan.FromHours(1);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromSeconds(30);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Entry(MyAdminAccess? Access, DateTimeOffset AnsweredAt, DateTimeOffset NextCheckAt);

    public static string Key(string tenantId, string sub) => $"ba:access:{tenantId}:{sub}";

    public async Task<UnitScope?> GetAsync(CancellationToken ct)
    {
        var db = valkey.GetDatabase();
        var key = Key(admin.TenantId, admin.Sub);
        var saved = await db.StringGetAsync(key);
        var entry = saved.IsNullOrEmpty ? null : JsonSerializer.Deserialize<Entry>(saved.ToString(), Json);
        var now = clock.UtcNow;
        if (entry is null || now >= entry.NextCheckAt)
        {
            var answer = await blueIdAdmin.GetMyAdminAccessAsync(ct);
            entry = answer.State is SourceState.Unavailable or SourceState.TokenUnavailable
                ? new Entry(entry is not null && now - entry.AnsweredAt < Kept ? entry.Access : null, entry?.AnsweredAt ?? now, now + RetryAfterFailure)
                : new Entry(answer.Value, now, now + Fresh);
            await db.StringSetAsync(key, JsonSerializer.Serialize(entry, Json), Kept);
        }
        return entry.Access is null ? null : UnitScope.From(entry.Access);
    }
}
