using System.Globalization;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Home;

/// <summary>
/// The bell on the admin's devices (docs/11 M-021): the server key a browser subscribes with, and the endpoints of this admin's own
/// subscriptions, so the browser can tell whether it is one of them.
/// </summary>
public sealed record PushStateDto(string PublicKey, IReadOnlyList<string> Endpoints);

public static class PushRules
{
    /// <summary>A device whose admin has not opened BlueAdmin for this long gets nothing more (they may no longer be an admin).</summary>
    public static readonly TimeSpan MaxAbsence = TimeSpan.FromDays(30);

    public const int MaxDevices = 10;

    private static readonly string[] Hosts = ["fcm.googleapis.com", "jmt17.google.com"];
    private static readonly string[] HostSuffixes = [".push.services.mozilla.com", ".notify.windows.com", ".push.apple.com"];

    /// <summary>Only the browsers' own push services: the address comes from the browser and the server posts to it.</summary>
    public static bool IsPushService(string? endpoint) =>
        endpoint is { Length: > 0 and <= 1000 } && Uri.TryCreate(endpoint, UriKind.Absolute, out var u)
        && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && u.UserInfo.Length == 0
        && (Hosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase) || HostSuffixes.Any(s => u.Host.EndsWith(s, StringComparison.OrdinalIgnoreCase)));
}

public sealed record GetPushState : IRequest<PushStateDto>;

public sealed class GetPushStateHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IPushSender push) : IRequestHandler<GetPushState, PushStateDto>
{
    public async Task<PushStateDto> Handle(GetPushState r, CancellationToken ct)
    {
        var mine = await db.PushSubscriptions.Where(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub && p.ServerKey == push.PublicKey).ToListAsync(ct);
        foreach (var p in mine)
        {
            p.LastSeenAt = clock.UtcNow;
            p.Locale = admin.Locale;
            p.Posts = admin.Has(Permission.MessagesRead);
        }
        await db.SaveChangesAsync(ct);
        return new PushStateDto(push.PublicKey, mine.Select(p => p.Endpoint).ToList());
    }
}

public sealed record EnablePush(string? Endpoint, string? P256dh, string? Auth) : IRequest<PushStateDto>, IRetryOnConflict;

public sealed class EnablePushHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IPushSender push, IActionRecorder recorder, ISender mediator) : IRequestHandler<EnablePush, PushStateDto>
{
    public async Task<PushStateDto> Handle(EnablePush r, CancellationToken ct)
    {
        // A support session of a platform operator ends with the session; it leaves nothing behind.
        if (admin.IsSupportSession || admin.Partner is not null) throw AppException.Forbidden();
        if (!PushRules.IsPushService(r.Endpoint)) throw AppException.Invalid("push_endpoint_invalid", "endpoint");
        if (r.P256dh is null || r.Auth is null || !push.AreKeysValid(r.P256dh, r.Auth)) throw AppException.Invalid("push_keys_invalid", "p256dh");
        var now = clock.UtcNow;
        // The browser is the device: when somebody else signs in on it, it is theirs from then on.
        var row = await db.PushSubscriptions.FirstOrDefaultAsync(p => p.Endpoint == r.Endpoint, ct);
        if (row is null)
        {
            row = new PushSubscription { Endpoint = r.Endpoint! };
            db.PushSubscriptions.Add(row);
        }
        row.TenantId = admin.TenantId;
        row.UserSub = admin.Sub;
        row.CreatedBy = admin.Sub;
        row.P256dh = r.P256dh;
        row.Auth = r.Auth;
        row.ServerKey = push.PublicKey;
        row.Locale = admin.Locale;
        row.Posts = admin.Has(Permission.MessagesRead);
        row.LastSeenAt = now;
        row.CheckedAt = now;
        var others = await db.PushSubscriptions.Where(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub && p.Endpoint != r.Endpoint)
            .OrderByDescending(p => p.LastSeenAt).Skip(PushRules.MaxDevices - 1).ToListAsync(ct);
        db.PushSubscriptions.RemoveRange(others);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("notifications.push.enable", "user", admin.Sub, admin.DisplayName, true,
            details: new Dictionary<string, string> { ["service"] = new Uri(r.Endpoint!).Host }, ct: ct);
        return await mediator.Send(new GetPushState(), ct);
    }
}

public sealed record DisablePush(string? Endpoint) : IRequest<Unit>, IRetryOnConflict;

public sealed class DisablePushHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder) : IRequestHandler<DisablePush, Unit>
{
    public async Task<Unit> Handle(DisablePush r, CancellationToken ct)
    {
        var row = await db.PushSubscriptions.FirstOrDefaultAsync(p => p.Endpoint == r.Endpoint && p.TenantId == admin.TenantId && p.UserSub == admin.Sub, ct);
        if (row is null) return Unit.Value;
        db.PushSubscriptions.Remove(row);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("notifications.push.disable", "user", admin.Sub, admin.DisplayName, true, ct: ct);
        return Unit.Value;
    }
}

/// <summary>Looks for what is new in the bell of every subscribed device and sends it (Hangfire job, every minute).</summary>
public static class PushNotifications
{
    private const int MaxSinglePosts = 3;

    public static async Task<int> SendDueAsync(IBlueAdminDb db, IPushSender push, ITextResources text, DateTimeOffset now, CancellationToken ct)
    {
        var oldest = now - PushRules.MaxAbsence;
        await db.PushSubscriptions.Where(p => p.LastSeenAt < oldest || p.ServerKey != push.PublicKey).ExecuteDeleteAsync(ct);
        var devices = await db.PushSubscriptions.AsNoTracking().ToListAsync(ct);
        var due = new List<(PushSubscription Device, List<object> Messages)>();
        foreach (var d in devices)
        {
            var messages = await NewForAsync(db, text, d, now, ct);
            if (messages.Count > 0) due.Add((d, messages));
        }
        // Saved before sending: a slow push service or a restart never makes a device ring twice.
        await db.PushSubscriptions.Where(p => p.CheckedAt < now).ExecuteUpdateAsync(s => s.SetProperty(p => p.CheckedAt, now), ct);

        var sent = 0;
        foreach (var (device, messages) in due)
        {
            foreach (var m in messages)
            {
                var outcome = await push.SendAsync(device.Endpoint, device.P256dh, device.Auth, JsonSerializer.SerializeToUtf8Bytes(m, JsonSerializerOptions.Web), ct);
                if (outcome == PushOutcome.Sent) sent++;
                if (outcome != PushOutcome.Gone) continue;
                await db.PushSubscriptions.Where(p => p.Id == device.Id).ExecuteDeleteAsync(ct);
                break;
            }
        }
        return sent;
    }

    private static async Task<List<object>> NewForAsync(IBlueAdminDb db, ITextResources text, PushSubscription d, DateTimeOffset now, CancellationToken ct)
    {
        var messages = new List<object>();
        var ops = await db.Operations.AsNoTracking()
            .Where(o => o.TenantId == d.TenantId && o.StartedBy == d.UserSub && o.FinishedAt > d.CheckedAt && o.FinishedAt <= now
                && o.State != OperationState.Queued && o.State != OperationState.Running)
            .OrderBy(o => o.FinishedAt).Take(5).Select(o => new { o.Id, o.Kind, o.State, o.Total, o.Done, o.Failed }).ToListAsync(ct);
        foreach (var o in ops)
        {
            var counts = text.Get(d.Locale, "operation.counts", new Dictionary<string, string> { ["done"] = N(o.Done), ["total"] = N(o.Total), ["failed"] = N(o.Failed) });
            messages.Add(new { title = text.Get(d.Locale, "operation.kind." + o.Kind), body = text.Get(d.Locale, "operation.state." + o.State) + " · " + counts, url = "/", tag = "op-" + o.Id });
        }
        if (!d.Posts) return messages;
        var fresh = await db.Posts.AsNoTracking().Where(p => p.DeletedAt == null && p.PublishedAt > d.CheckedAt && p.PublishedAt <= now).OrderBy(p => p.PublishedAt).ToListAsync(ct);
        var ids = fresh.Select(p => p.Id).ToList();
        var seen = await db.PostReads.AsNoTracking().Where(x => x.UserSub == d.UserSub && ids.Contains(x.PostId) && (x.ReadAt != null || x.Archived)).Select(x => x.PostId).ToListAsync(ct);
        var posts = fresh.Where(p => p.VisibleTo(d.TenantId!, now) && !seen.Contains(p.Id)).ToList();
        var heading = text.Get(d.Locale, "nav.health.messages");
        if (posts.Count > MaxSinglePosts)
        {
            messages.Add(new { title = heading, body = text.Get(d.Locale, "notifications.push.manyPosts", new Dictionary<string, string> { ["count"] = N(posts.Count) }), url = "/messages", tag = "posts" });
        }
        else
        {
            messages.AddRange(posts.Select(p => new { title = heading, body = Short(p.Title.Resolve(d.Locale)), url = "/messages/" + p.Id, tag = "post-" + p.Id }));
        }
        return messages;
    }

    private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>A push message holds about 4 KB (RFC 8291): titles are cut, never the whole message refused.</summary>
    private static string Short(string s) => s.Length <= 300 ? s : string.Concat(s.AsSpan(0, char.IsHighSurrogate(s[298]) ? 298 : 299), "…");
}
