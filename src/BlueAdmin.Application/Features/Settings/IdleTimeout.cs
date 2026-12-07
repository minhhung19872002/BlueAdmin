using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Settings;

/// <summary>
/// Idle session timeout (A-063): admins of the organization are signed out of BlueAdmin after this many minutes without activity.
/// The platform's own limit (60 minutes idle, 12 hours absolute) stays the ceiling; other Blue apps follow BlueID's token policy.
/// </summary>
public sealed record IdleTimeoutDto(int? Minutes, IReadOnlyList<int> Choices, int PlatformMinutes);

public sealed record GetIdleTimeout : IRequest<IdleTimeoutDto>;

public sealed record SetIdleTimeout(int? Minutes) : IRequest<IdleTimeoutDto>;

public static class IdleTimeoutRules
{
    public const int PlatformMinutes = 60;
    public static readonly int[] Choices = [15, 30, 60];

    public static IdleTimeoutDto Dto(int? minutes) => new(minutes, Choices, PlatformMinutes);
}

/// <summary>Reads a tenant's limit for every request (cached briefly by the caller).</summary>
public interface IIdleTimeouts
{
    Task<TimeSpan> ForTenantAsync(string tenantId, CancellationToken ct);

    /// <summary>Forget a cached limit after it changes.</summary>
    void Forget(string tenantId);
}

public sealed class GetIdleTimeoutHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetIdleTimeout, IdleTimeoutDto>
{
    public async Task<IdleTimeoutDto> Handle(GetIdleTimeout r, CancellationToken ct) =>
        IdleTimeoutRules.Dto(await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.IdleTimeoutMinutes).FirstOrDefaultAsync(ct));
}

public sealed class SetIdleTimeoutHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, IIdleTimeouts timeouts) : IRequestHandler<SetIdleTimeout, IdleTimeoutDto>
{
    public async Task<IdleTimeoutDto> Handle(SetIdleTimeout r, CancellationToken ct)
    {
        if (r.Minutes is { } m && !IdleTimeoutRules.Choices.Contains(m)) throw AppException.Invalid("field_invalid", "minutes");
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        prefs.IdleTimeoutMinutes = r.Minutes;
        await db.SaveChangesAsync(ct);
        timeouts.Forget(admin.TenantId);
        await recorder.RecordAsync("setting.idleTimeout.update", "setting", "idleTimeout", null, true,
            details: new Dictionary<string, string> { ["minutes"] = r.Minutes?.ToString(CultureInfo.InvariantCulture) ?? "off" }, ct: ct);
        return IdleTimeoutRules.Dto(r.Minutes);
    }
}
