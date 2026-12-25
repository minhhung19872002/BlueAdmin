using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Reports;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Reports;

public sealed record AdoptionDay(string Day, double Score, IReadOnlyDictionary<string, double> Categories);

/// <summary>
/// The organization's score over the last 180 days (docs/11 M-270), oldest first. The products only tell the current period, so a day is
/// known when an administrator opened the score that day.
/// </summary>
public sealed record GetAdoptionHistory(string Period) : IRequest<IReadOnlyList<AdoptionDay>>
{
    public const int Days = 180;
}

public sealed class GetAdoptionHistoryHandler(IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetAdoptionHistory, IReadOnlyList<AdoptionDay>>
{
    public async Task<IReadOnlyList<AdoptionDay>> Handle(GetAdoptionHistory r, CancellationToken ct)
    {
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var privacy = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.ReportPrivacy).FirstOrDefaultAsync(ct);
        if (privacy is { AdoptionScore: false }) throw AppException.Conflict("adoption_score_off");
        var from = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(-GetAdoptionHistory.Days);
        var rows = await db.AdoptionSnapshots.AsNoTracking().Where(s => s.TenantId == admin.TenantId && s.Period == r.Period && s.Day > from).OrderBy(s => s.Day).ToListAsync(ct);
        return rows.Select(s => new AdoptionDay(s.Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), s.Score, s.Categories)).ToList();
    }
}

/// <summary>People active in each product in the last 30 days, shown on message center posts (docs/11 M-282). Only products that say it.</summary>
public sealed record GetMonthlyActiveUsers : IRequest<IReadOnlyList<MonthlyActiveUsers>>;

public sealed record MonthlyActiveUsers(string Product, string Name, int Users);

public sealed class GetMonthlyActiveUsersHandler(IProductAdmin products, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetMonthlyActiveUsers, IReadOnlyList<MonthlyActiveUsers>>
{
    public async Task<IReadOnlyList<MonthlyActiveUsers>> Handle(GetMonthlyActiveUsers r, CancellationToken ct)
    {
        var privacy = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.ReportPrivacy).FirstOrDefaultAsync(ct);
        if (privacy is { AdoptionScore: false }) return [];
        var all = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await GetActiveUserDetailsHandler.ReadAsync(products, p.Key, "D30", ct))));
        return all.Where(x => x.Result.IsOk).Select(x => new MonthlyActiveUsers(x.Product.Key, x.Product.Name, x.Result.Value!.Users.Count)).ToList();
    }
}
