using System.Text.Json;
using BlueAdmin.Infrastructure.Sessions;
using BlueAdmin.Infrastructure.Persistence;
using BlueID.AspNetCore;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Api.Events;

/// <summary>
/// BlueID events to BlueAdmin's resource (request B-01): end the admin's BlueAdmin sessions when BlueID ends theirs (contract 7.5), and
/// change what they may do when their admin roles change (contract 1.85, request B-56).
/// Idempotent: deleting a missing session or push subscription is a no-op.
/// </summary>
public sealed class SessionEndingEvents(IAdminSessionStore sessions, AdminRoleChanges roles, BlueAdminDbContext db, ILogger<SessionEndingEvents> log) : IBlueIdEventHandler
{
    public async Task HandleAsync(BlueIdEvent e, CancellationToken ct)
    {
        switch (e.Type)
        {
            case "user.sessions_revoked" when e.Payload.TryGetProperty("sessionIds", out var ids) && ids.ValueKind == JsonValueKind.Array:
                // Only these BlueID sessions ended (contract 7.5); the person's others go on.
                var ended = 0;
                foreach (var sid in ids.EnumerateArray()) ended += await sessions.DeleteByBlueIdSidAsync(sid.GetString() ?? "", ct);
                await StopPushAsync(e, ct);
                log.LogInformation("{Type}: ended {Count} BlueAdmin session(s)", e.Type, ended);
                break;
            case "user.disabled":
            case "user.deleted":
            case "user.sessions_revoked":
            case "user.credentials_changed" when e.Payload.TryGetProperty("kind", out var k) && k.GetString() == "password":
                var n = await sessions.DeleteBySubAsync(e.SubjectId, e.Toe, ct);
                await StopPushAsync(e, ct);
                log.LogInformation("{Type}: ended {Count} BlueAdmin session(s)", e.Type, n);
                break;
            case "user.admin_roles_changed" when e.Payload.TryGetProperty("adminRoles", out var left) && left.ValueKind == JsonValueKind.Array:
                await roles.ApplyAsync(e.TenantId, e.SubjectId, left.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).ToList(), e.Toe, ct);
                break;
            case "tenant.suspended":
            case "tenant.deleted":
                // Everyone of the organization is shut out by the revocation the package recorded; their devices stop getting notifications.
                await db.PushSubscriptions.Where(p => p.TenantId == e.TenantId).ExecuteDeleteAsync(ct);
                break;
        }
    }

    // A push subscription does not say which session made it, so any revocation ends them all (docs/11 M-021); the person turns
    // notifications on again after signing in.
    private Task<int> StopPushAsync(BlueIdEvent e, CancellationToken ct) => db.PushSubscriptions.Where(p => p.UserSub == e.SubjectId).ExecuteDeleteAsync(ct);
}
