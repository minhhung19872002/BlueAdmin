using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Audit;

namespace BlueAdmin.Infrastructure.Audit;

/// <summary>Records what was already done, so a browser that leaves in between does not cancel it (spec 8: every write has its row).</summary>
public sealed class ActionRecorder(ICurrentAdmin admin, IAdminActionLog log) : IActionRecorder
{
    public Task RecordAsync(string action, string? targetType, string? target, string? targetName, bool success, string? errorCode = null,
        IReadOnlyDictionary<string, string>? details = null, CancellationToken ct = default) =>
        log.AppendAsync(new AdminAction
        {
            TenantId = admin.IsAuthenticated ? admin.TenantId : null,
            ActorSub = admin.IsAuthenticated ? admin.Sub : "system",
            ActorName = admin.IsAuthenticated ? admin.DisplayName : null,
            Ip = admin.IsAuthenticated ? admin.Ip : null,
            Action = action,
            TargetType = targetType,
            Target = target,
            TargetName = targetName,
            Result = success ? ActionResult.Success : ActionResult.Failure,
            ErrorCode = errorCode,
            Downstream = new DownstreamCall { System = "ADMIN" },
            Details = details?.ToDictionary(kv => kv.Key, kv => kv.Value) ?? [],
        }, CancellationToken.None);
}

public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
