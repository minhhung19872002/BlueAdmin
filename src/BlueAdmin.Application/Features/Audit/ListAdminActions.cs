using BlueAdmin.Application.Abstractions;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Audit;

public sealed record AdminActionDto(Guid Id, long Seq, DateTimeOffset At, string ActorSub, string? ActorName, string Action, string? TargetType,
    string? Target, string? TargetName, string? System, int? DownstreamStatus, string Result, string? ErrorCode, string? Ip, IReadOnlyDictionary<string, string> Details);

public sealed record AdminActionPage(IReadOnlyList<AdminActionDto> Items, string? NextCursor);

/// <summary>BlueAdmin's own action log of the tenant (newest first). Cursor = last sequence number seen.</summary>
public sealed record ListAdminActions(DateTimeOffset? From, DateTimeOffset? To, string? Actor, string? Action, string? Q, int Top, string? Cursor) : IRequest<AdminActionPage>;

public sealed class ListAdminActionsHandler(ICurrentAdmin admin, IBlueAdminDb db) : IRequestHandler<ListAdminActions, AdminActionPage>
{
    public async Task<AdminActionPage> Handle(ListAdminActions r, CancellationToken ct)
    {
        var top = Math.Clamp(r.Top, 1, 500);
        var q = db.AdminActions.AsNoTracking().Where(a => a.TenantId == admin.TenantId);
        if (r.From is not null) q = q.Where(a => a.CreatedAt >= r.From);
        if (r.To is not null) q = q.Where(a => a.CreatedAt < r.To);
        if (!string.IsNullOrEmpty(r.Actor)) q = q.Where(a => a.ActorSub == r.Actor);
        if (!string.IsNullOrEmpty(r.Action)) q = q.Where(a => a.Action.StartsWith(r.Action));
        if (!string.IsNullOrWhiteSpace(r.Q))
        {
            var like = "%" + r.Q.Trim().Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
            q = q.Where(a => EF.Functions.ILike(a.Action, like) || EF.Functions.ILike(a.ActorName ?? "", like) || EF.Functions.ILike(a.TargetName ?? "", like) || EF.Functions.ILike(a.Target ?? "", like));
        }
        if (r.Cursor is not null)
        {
            if (!long.TryParse(r.Cursor, out var before)) throw AppException.Invalid("cursor_invalid", "cursor");
            q = q.Where(a => a.Seq < before);
        }
        var rows = await q.OrderByDescending(a => a.Seq).Take(top + 1).ToListAsync(ct);
        var items = rows.Take(top).Select(a => new AdminActionDto(a.Id, a.Seq, a.CreatedAt, a.ActorSub, a.ActorName, a.Action, a.TargetType, a.Target,
            a.TargetName, a.Downstream?.System, a.Downstream?.Status, a.Result.ToString().ToUpperInvariant(), a.ErrorCode, a.Ip, a.Details)).ToList();
        return new AdminActionPage(items, rows.Count > top ? items[^1].Seq.ToString(System.Globalization.CultureInfo.InvariantCulture) : null);
    }
}
