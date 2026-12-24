using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Reports;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Health;

public sealed record QualityDay(string Date, long Sessions, long PoorSessions);

public sealed record OfficeQuality(Guid Id, string Name, long Sessions, long PoorSessions, IReadOnlyList<QualityDay> Days);

public sealed record NetworkUse(string Network, long Sessions, long PoorSessions);

/// <summary>
/// Real-time sessions of the period by where they came from (docs/11 M-291 to M-293; contract 10.4 with <c>groupBy=network</c>).
/// <paramref name="Networks"/> are the busiest address ranges that belong to no office; <paramref name="Unknown"/> counts sessions whose
/// range the product did not give. <paramref name="Products"/> measured by range; <paramref name="Sources"/> lists those that failed.
/// </summary>
public sealed record NetworkQualityDto(string Period, long Sessions, long PoorSessions, IReadOnlyList<OfficeQuality> Offices, IReadOnlyList<NetworkUse> Networks,
    NetworkUse Unknown, IReadOnlyList<string> Products, IReadOnlyList<SourceDto<bool>> Sources);

public sealed record GetNetworkQuality(string Period) : IRequest<NetworkQualityDto>
{
    /// <summary>Address ranges without an office shown at most.</summary>
    public const int MaxNetworks = 20;
}

public sealed class GetNetworkQualityHandler(IProductAdmin products, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetNetworkQuality, NetworkQualityDto>
{
    private sealed record Row(string Date, string? Network, long Sessions, long Poor);

    public async Task<NetworkQualityDto> Handle(GetNetworkQuality r, CancellationToken ct)
    {
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var reads = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await ReadAsync(p.Key, r.Period, ct))));
        var offices = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.NetworkLocations).FirstOrDefaultAsync(ct) ?? [];
        var measured = new List<string>();
        var failed = new List<SourceDto<bool>>();
        var rows = new List<Row>();
        foreach (var (product, result) in reads)
        {
            if (result is { IsOk: true, Value: { } value })
            {
                measured.Add(product.Name);
                rows.AddRange(value);
            }
            // A product without the report, or one that cannot tell address ranges apart, simply does not take part.
            else if (!result.IsOk && result.ErrorCode is not ("report_not_found" or "group_by_unsupported"))
            {
                failed.Add(SourceDto.From(product.Key, result.Map(_ => false), product.AdminCenterUrl));
            }
        }
        var owner = rows.Where(x => x.Network is not null).Select(x => x.Network!).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(n => n, n => NetworkLocationRules.OfficeOfNetwork(n, offices)?.Id, StringComparer.OrdinalIgnoreCase);
        var perOffice = rows.Where(x => x.Network is not null && owner[x.Network] is not null).ToLookup(x => owner[x.Network!]!.Value);
        return new NetworkQualityDto(r.Period, rows.Sum(x => x.Sessions), rows.Sum(x => x.Poor),
            offices.OrderBy(o => o.Name, StringComparer.CurrentCultureIgnoreCase).Select(o => new OfficeQuality(o.Id, o.Name, perOffice[o.Id].Sum(x => x.Sessions), perOffice[o.Id].Sum(x => x.Poor),
                perOffice[o.Id].GroupBy(x => x.Date, StringComparer.Ordinal).OrderByDescending(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new QualityDay(g.Key, g.Sum(x => x.Sessions), g.Sum(x => x.Poor))).ToList())).ToList(),
            rows.Where(x => x.Network is not null && owner[x.Network] is null).GroupBy(x => x.Network!, StringComparer.OrdinalIgnoreCase)
                .Select(g => new NetworkUse(g.Key, g.Sum(x => x.Sessions), g.Sum(x => x.Poor))).OrderByDescending(n => n.Sessions).Take(GetNetworkQuality.MaxNetworks).ToList(),
            new NetworkUse("", rows.Where(x => x.Network is null).Sum(x => x.Sessions), rows.Where(x => x.Network is null).Sum(x => x.Poor)), measured, failed);
    }

    /// <summary>All rows of the report, or null when the product answered without the <c>network</c> column (an older one ignores groupBy).</summary>
    private async Task<SourceResult<List<Row>?>> ReadAsync(string product, string period, CancellationToken ct)
    {
        var rows = new List<Row>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, AdoptionRules.ExperienceReport, period, cursor, ct, "network");
            if (!page.IsOk) return page.Forward<List<Row>?>();
            if (!page.Value!.Columns.Any(c => c.Key == "network")) return SourceResult<List<Row>?>.Ok(null);
            foreach (var row in page.Value.Rows)
            {
                var sessions = Count(row, "sessions");
                if (sessions > 0) rows.Add(new Row(Text(row, "date") ?? "", Text(row, "network"), sessions, Math.Min(sessions, Count(row, "poorSessions"))));
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<List<Row>?>.Ok(rows);
    }

    private static string? Text(IReadOnlyDictionary<string, JsonElement> row, string key) =>
        row.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

    private static long Count(IReadOnlyDictionary<string, JsonElement> row, string key) =>
        row.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) && n > 0 ? n : 0;
}
