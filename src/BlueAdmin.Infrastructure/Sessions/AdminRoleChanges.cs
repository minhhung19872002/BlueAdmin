using System.Text.Json;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Sessions;

/// <summary>
/// Admin roles that changed after a sign-in (BlueID event <c>user.admin_roles_changed</c>, contract 1.85, request B-56). The cookie keeps
/// the roles of the sign-in; what BlueID said last is kept in Valkey as long as such a session can live, and replaces them.
/// </summary>
public sealed class AdminRoleChanges(IConnectionMultiplexer valkey, IAdminSessionStore sessions, BlueAdminDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Entry(IReadOnlyList<string> Roles, DateTimeOffset At);

    private static string Key(string tenantId, string sub) => $"ba:roles:{tenantId}:{sub}";

    /// <param name="roles">Every role the person has left over the whole organization; empty = none.</param>
    public async Task ApplyAsync(string tenantId, string sub, IReadOnlyList<string> roles, DateTimeOffset at, CancellationToken ct)
    {
        var cache = valkey.GetDatabase();
        await cache.StringSetAsync(Key(tenantId, sub), JsonSerializer.Serialize(new Entry(roles, at), Json), ValkeyAdminSessionStore.Absolute);
        // A role over a unit changes without changing the list: BlueID is asked again.
        await cache.KeyDeleteAsync(ValkeyUnitAccess.Key(tenantId, sub));
        // The tokens for the products still carry the old roles.
        await sessions.DropTokensAsync(sub, ct);
        await NotifyByRolesAsync(tenantId, sub, roles, ct);
    }

    /// <summary>The roles that hold instead of those of the sign-in; null when nothing changed since.</summary>
    public async Task<IReadOnlyList<string>?> SinceAsync(AdminSession session)
    {
        var saved = await valkey.GetDatabase().StringGetAsync(Key(session.TenantId, session.Sub));
        var entry = saved.IsNullOrEmpty ? null : JsonSerializer.Deserialize<Entry>(saved.ToString(), Json);
        return entry is not null && (session.RolesAt ?? session.IssuedAt) <= entry.At ? entry.Roles : session.Roles;
    }

    /// <summary>
    /// The roles in a token just refreshed (claim of every token, contract 5.3): they hold even when the event about them never came.
    /// The caller holds the session's lock and saves it. True when they are not those of the token before.
    /// </summary>
    public static bool Read(AdminSession session, string accessToken)
    {
        var jwt = new JsonWebToken(accessToken);
        // Without a role BlueID leaves the claim out.
        var roles = jwt.Claims.Where(c => c.Type == "bid_admin_roles").Select(c => c.Value).ToList();
        var changed = session.Roles is null || !session.Roles.ToHashSet(StringComparer.Ordinal).SetEquals(roles);
        session.Roles = roles;
        session.RolesAt = jwt.IssuedAt > DateTime.UnixEpoch ? new DateTimeOffset(jwt.IssuedAt, TimeSpan.Zero) : DateTimeOffset.UtcNow;
        return changed;
    }

    /// <summary>Emails and push notifications go only to those who may still read what they tell; the choices stay for when the role comes back.</summary>
    public async Task NotifyByRolesAsync(string tenantId, string sub, IReadOnlyList<string> roles, CancellationToken ct)
    {
        var set = roles.ToHashSet(StringComparer.Ordinal);
        var messages = PermissionMap.Has(set, Permission.MessagesRead);
        var health = PermissionMap.Has(set, Permission.HealthRead);
        await db.DigestPrefs.Where(p => p.TenantId == tenantId && p.UserSub == sub && (p.MessagesPaused == messages || p.HealthPaused == health))
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.MessagesPaused, !messages).SetProperty(p => p.HealthPaused, !health), ct);
        await db.PushSubscriptions.Where(p => p.TenantId == tenantId && p.UserSub == sub && p.Posts != messages)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Posts, messages), ct);
    }
}
