using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>One product report's row for one person: the columns other than the person, and their values (null: no row in the period). <c>Partial</c>: the report goes on past what was read, so the person may still be in it.</summary>
public sealed record UserUsageReport(string Name, string? TitleKey, string? Title, IReadOnlyList<ReportColumn> Columns, IReadOnlyDictionary<string, JsonElement>? Row, bool Partial = false);

public sealed record UserUsageProduct(string Product, string Name, SourceDto<IReadOnlyList<UserUsageReport>> Reports);

/// <summary>Usage of one person across the products (docs/11 M-268); empty when names are concealed in reports.</summary>
public sealed record UserUsageDto(string Period, bool Concealed, IReadOnlyList<UserUsageProduct> Products);

/// <summary>
/// The "Usage" tab of a person: each product's <c>PER_USER</c> reports (contract 10.1) read page by page until that person's row turns
/// up. The adoption report is left out (it has its own page). When the organization conceals names in reports, nothing is shown: a
/// per-person view would undo the pseudonyms.
/// </summary>
public sealed record GetUserUsage(string UserId, string Period) : IRequest<UserUsageDto>
{
    /// <summary>Pages of one report read at most while looking for the person.</summary>
    public const int MaxPages = AdoptionRules.MaxPages;
}

public sealed class GetUserUsageHandler(IProductAdmin products, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetUserUsage, UserUsageDto>
{
    public async Task<UserUsageDto> Handle(GetUserUsage r, CancellationToken ct)
    {
        var period = ReportRules.Period(r.Period);
        if (string.IsNullOrWhiteSpace(r.UserId) || r.UserId.Length > 200) throw AppException.Invalid("user_id_invalid", "id");
        var (conceal, _) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        if (conceal) return new UserUsageDto(period, true, []);
        var list = await Task.WhenAll(products.Products.Select(async p =>
        {
            var defs = await products.ListReportsAsync(p.Key, ct);
            if (!defs.IsOk) return new UserUsageProduct(p.Key, p.Name, SourceDto.From(p.Key, defs.Map<IReadOnlyList<UserUsageReport>>(_ => []), p.AdminCenterUrl));
            var mine = defs.Value!.Where(d => d.Kind == "PER_USER" && d.Name != "adoption" && (d.Periods.Count == 0 || d.Periods.Contains(period, StringComparer.Ordinal))).ToList();
            var reports = new List<UserUsageReport>();
            foreach (var d in mine)
            {
                var found = await FindAsync(p.Key, d, period, r.UserId, ct);
                if (!found.IsOk) return new UserUsageProduct(p.Key, p.Name, SourceDto.From(p.Key, found.Map<IReadOnlyList<UserUsageReport>>(_ => []), p.AdminCenterUrl));
                reports.Add(found.Value!);
            }
            return new UserUsageProduct(p.Key, p.Name, SourceDto.From(p.Key, SourceResult<IReadOnlyList<UserUsageReport>>.Ok(reports), p.AdminCenterUrl));
        }));
        return new UserUsageDto(period, false, list);
    }

    private async Task<SourceResult<UserUsageReport>> FindAsync(string product, ReportDefinition d, string period, string userId, CancellationToken ct)
    {
        string? cursor = null;
        IReadOnlyList<ReportColumn> columns = d.Columns;
        for (var i = 0; i < GetUserUsage.MaxPages; i++)
        {
            var page = await products.GetReportAsync(product, d.Name, period, cursor, ct);
            if (!page.IsOk) return page.Map(_ => (UserUsageReport)null!);
            columns = page.Value!.Columns.Count > 0 ? page.Value.Columns : columns;
            var userKey = columns.FirstOrDefault(c => c.Type == "user")?.Key;
            if (userKey is null) break;
            var row = page.Value.Rows.FirstOrDefault(x => x.TryGetValue(userKey, out var u) && u.ValueKind == JsonValueKind.Object
                && u.TryGetProperty("id", out var id) && string.Equals(id.ToString(), userId, StringComparison.Ordinal));
            if (row is not null) return SourceResult<UserUsageReport>.Ok(Report(d, columns, userKey, row));
            cursor = page.Value.NextCursor;
            if (cursor is null) break;
        }
        var key = columns.FirstOrDefault(c => c.Type == "user")?.Key;
        return SourceResult<UserUsageReport>.Ok(new UserUsageReport(d.Name, d.TitleKey, d.Title, columns.Where(c => c.Key != key).ToList(), null, cursor is not null));
    }

    private static UserUsageReport Report(ReportDefinition d, IReadOnlyList<ReportColumn> columns, string userKey, IReadOnlyDictionary<string, JsonElement> row) =>
        new(d.Name, d.TitleKey, d.Title, columns.Where(c => c.Key != userKey).ToList(), row.Where(kv => kv.Key != userKey).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal));
}
