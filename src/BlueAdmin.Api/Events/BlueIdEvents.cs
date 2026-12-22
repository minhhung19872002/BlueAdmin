using BlueAdmin.Infrastructure.Sessions;
using BlueAdmin.Infrastructure.Persistence;
using BlueID.AspNetCore;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Api.Events;

/// <summary>
/// BlueID events to BlueAdmin's resource (request B-01): end the admin's BlueAdmin sessions when BlueID ends theirs (contract 7.5).
/// Idempotent: deleting a missing session or push subscription is a no-op.
/// </summary>
public sealed class SessionEndingEvents(IAdminSessionStore sessions, BlueAdminDbContext db, ILogger<SessionEndingEvents> log) : IBlueIdEventHandler
{
    public async Task HandleAsync(BlueIdEvent e, CancellationToken ct)
    {
        switch (e.Type)
        {
            case "user.disabled":
            case "user.deleted":
            case "user.sessions_revoked":
            case "user.credentials_changed" when e.Payload.TryGetProperty("kind", out var k) && k.GetString() == "password":
                var n = await sessions.DeleteBySubAsync(e.SubjectId, ct);
                // Their devices stop getting the bell's notifications too (docs/11 M-021); they turn it on again after signing in.
                await db.PushSubscriptions.Where(p => p.UserSub == e.SubjectId).ExecuteDeleteAsync(ct);
                log.LogInformation("{Type}: ended {Count} BlueAdmin session(s)", e.Type, n);
                break;
        }
    }
}
