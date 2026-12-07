using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace BlueAdmin.Infrastructure.Sessions;

/// <summary>The organization's idle limit (A-063), cached for a minute: it is read on every signed-in request.</summary>
public sealed class IdleTimeouts(IBlueAdminDb db, IMemoryCache cache) : IIdleTimeouts
{
    public async Task<TimeSpan> ForTenantAsync(string tenantId, CancellationToken ct)
    {
        var minutes = await cache.GetOrCreateAsync("idle:" + tenantId, async e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            return await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == tenantId).Select(o => o.IdleTimeoutMinutes).FirstOrDefaultAsync(ct);
        });
        return TimeSpan.FromMinutes(Math.Min(minutes ?? IdleTimeoutRules.PlatformMinutes, IdleTimeoutRules.PlatformMinutes));
    }

    /// <summary>Forget a tenant's cached limit after it changes on this instance.</summary>
    public void Forget(string tenantId) => cache.Remove("idle:" + tenantId);
}
