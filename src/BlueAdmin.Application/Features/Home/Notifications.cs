using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Operations;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Home;

/// <summary>
/// The bell of the top bar (admin center, A-005): unread message center posts (for admins who may read them) and this admin's own
/// background operations of the last seven days. Nothing new is stored: posts keep their read state, operations their own.
/// </summary>
public sealed record NotificationOperation(Guid Id, string Kind, string State, int Total, int Done, int Failed, DateTimeOffset CreatedAt, DateTimeOffset? FinishedAt);

public sealed record NotificationsDto(int UnreadPosts, IReadOnlyList<PostDto> Posts, IReadOnlyList<NotificationOperation> Operations);

public sealed record GetNotifications : IRequest<NotificationsDto>;

public sealed class GetNotificationsHandler(ISender mediator, IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetNotifications, NotificationsDto>
{
    public async Task<NotificationsDto> Handle(GetNotifications r, CancellationToken ct)
    {
        var posts = admin.Has(Permission.MessagesRead) ? await mediator.Send(new ListPosts("unread", null, null, null, null, 5, 0), ct) : null;
        var since = clock.UtcNow.AddDays(-7);
        var ops = await db.Operations.AsNoTracking()
            .Where(o => o.TenantId == admin.TenantId && o.StartedBy == admin.Sub && o.CreatedAt >= since)
            .OrderByDescending(o => o.CreatedAt).Take(10)
            .Select(o => new { o.Id, o.Kind, o.State, o.Total, o.Done, o.Failed, o.CreatedAt, o.FinishedAt })
            .ToListAsync(ct);
        return new NotificationsDto(
            posts?.Unread ?? 0, posts?.Items ?? [],
            ops.Select(o => new NotificationOperation(o.Id, o.Kind, o.State.ToString(), o.Total, o.Done, o.Failed, o.CreatedAt, o.FinishedAt)).ToList());
    }
}
