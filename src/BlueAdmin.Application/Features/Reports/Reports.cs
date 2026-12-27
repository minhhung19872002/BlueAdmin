using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Reports;

public sealed record ProductReportsDto(string Product, string Name, SourceDto<IReadOnlyList<ReportDefinition>> Reports, string? ReportsUrl);

/// <summary>Every product's reports, BlueID's first (sign-in activity, contract 1.23 B-13).</summary>
public sealed record ReportCatalogDto(IReadOnlyList<ProductReportsDto> Products, bool ConcealNames);

public sealed record ReportDto(string Product, ReportData Data, bool Concealed);

/// <summary>Active users of every product on one table: one row per day, one column per product (spec 6.9).</summary>
public sealed record ActiveUsersDto(string Period, IReadOnlyList<string> Dates, IReadOnlyList<ActiveUsersSeries> Series);

public sealed record ActiveUsersSeries(string Product, string Name, SourceDto<IReadOnlyList<long?>> Values);

public static class ReportRules
{
    public static readonly string[] Periods = ["D7", "D30", "D90", "D180"];

    /// <summary>Most rows a CSV export reads from a product (contract 10.2 allows up to 1 000 000; BlueAdmin keeps memory bounded).</summary>
    public const int MaxExportRows = 200_000;

    public static string Period(string? period) =>
        period is not null && Periods.Contains(period, StringComparer.Ordinal) ? period : throw AppException.Invalid("period_unsupported", "period");

    public static int Days(string period) => int.Parse(period[1..], CultureInfo.InvariantCulture);

    public static ProductInfo Product(IProductAdmin products, string key) => products.Find(key) ?? throw AppException.NotFound("product_not_found");

    /// <summary>One page of a report: BlueID's own (<see cref="IdentityReports"/>) or a product's (contract 10.2).</summary>
    public static async Task<SourceResult<ReportData>> FetchAsync(IProductAdmin products, IBlueIdAdmin blueId, IClock clock, string product, string name, string period, string? cursor, CancellationToken ct) =>
        product == IdentityReports.Product
            ? await IdentityReports.GetAsync(blueId, name, period, cursor, clock.UtcNow, ct)
            : await products.GetReportAsync(Product(products, product).Key, name, period, cursor, ct);

    public static async Task<(bool Conceal, string Salt)> PrivacyAsync(IBlueAdminDb db, string tenantId, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == tenantId, ct) ?? new OrgPrefs();
        return (prefs.ReportPrivacy.ConcealNames, prefs.ConcealSalt);
    }

    /// <summary>Stable per tenant (and salt) pseudonym: the same person gets the same code in every report and product (contract 10.2).</summary>
    public static string Pseudonym(string salt, string kind, string id)
    {
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(salt), Encoding.UTF8.GetBytes(kind + ":" + id));
        return Convert.ToHexString(hash, 0, 8);
    }

    /// <summary>Replaces <c>user</c>/<c>site</c>/<c>group</c> cells with pseudonyms; other columns never carry names (contract 10.2).</summary>
    public static ReportData Conceal(ReportData data, string salt)
    {
        var hidden = data.Columns.Where(c => c.Type is "user" or "site" or "group").Select(c => (c.Key, c.Type)).ToList();
        if (hidden.Count == 0) return data;
        var rows = data.Rows.Select(row =>
        {
            var copy = new Dictionary<string, JsonElement>(row, StringComparer.Ordinal);
            foreach (var (key, type) in hidden)
            {
                if (!row.TryGetValue(key, out var cell) || cell.ValueKind != JsonValueKind.Object) continue;
                var id = cell.TryGetProperty("id", out var i) ? i.ToString() : cell.GetRawText();
                var code = Pseudonym(salt, type, id);
                copy[key] = JsonSerializer.SerializeToElement(new { id = code, displayName = code, userPrincipalName = code });
            }
            return copy;
        }).ToList();
        return data with { Rows = rows };
    }

    private static readonly string[] PersonKeys = ["userPrincipalName", "displayName", "id"];

    public static string CellText(JsonElement cell, string type) => cell.ValueKind switch
    {
        // A product may not know the person's address: the name, then the id, still says who the row is about.
        JsonValueKind.Object when type == "user" => PersonKeys
            .Select(k => cell.TryGetProperty(k, out var v) ? v.ToString() : "").FirstOrDefault(v => v.Length > 0) ?? "",
        JsonValueKind.Object => cell.TryGetProperty("displayName", out var d) ? d.ToString() : cell.TryGetProperty("url", out var url) ? url.ToString() : "",
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.String => cell.GetString() ?? "",
        _ => cell.GetRawText(),
    };
}

/// <summary>Reports each product offers (contract 10.1) — one failing product only loses its own entry.</summary>
public sealed record GetReportCatalog : IRequest<ReportCatalogDto>;

public sealed class GetReportCatalogHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetReportCatalog, ReportCatalogDto>
{
    public async Task<ReportCatalogDto> Handle(GetReportCatalog request, CancellationToken ct)
    {
        var list = await Task.WhenAll(products.Products.Select(async p =>
            new ProductReportsDto(p.Key, p.Name, SourceDto.From(p.Key, await products.ListReportsAsync(p.Key, ct), p.AdminCenterUrl), p.AdminCenterUrl)));
        var (conceal, _) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        var identity = new ProductReportsDto(IdentityReports.Product, "BlueID", blueIdAdmin.AdminApiEnabled
            ? SourceDto.From(Systems.BlueId, SourceResult<IReadOnlyList<ReportDefinition>>.Ok(IdentityReports.Definitions))
            : SourceDto.Awaiting<IReadOnlyList<ReportDefinition>>(Systems.BlueId, "B-02"), null);
        return new ReportCatalogDto([identity, .. list], conceal);
    }
}

public sealed record GetReport(string Product, string Name, string Period, string? Cursor) : IRequest<ReportDto>;

public sealed class GetReportHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, IBlueAdminDb db, ICurrentAdmin admin, IClock clock) : IRequestHandler<GetReport, ReportDto>
{
    public async Task<ReportDto> Handle(GetReport r, CancellationToken ct)
    {
        var period = ReportRules.Period(r.Period);
        var data = (await ReportRules.FetchAsync(products, blueIdAdmin, clock, r.Product, r.Name, period, r.Cursor, ct)).OrThrow();
        var (conceal, salt) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        return new ReportDto(r.Product, conceal ? ReportRules.Conceal(data, salt) : data, conceal);
    }
}

/// <summary>Whole period as CSV, built by BlueAdmin from the JSON pages so that concealment applies (contract 10.2).</summary>
public sealed record ExportReport(string Product, string Name, string Period) : IRequest<string>;

public sealed class ExportReportHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, IBlueAdminDb db, ICurrentAdmin admin, IClock clock, IActionRecorder recorder) : IRequestHandler<ExportReport, string>
{
    public async Task<string> Handle(ExportReport r, CancellationToken ct)
    {
        var period = ReportRules.Period(r.Period);
        var (conceal, salt) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        var sb = new StringBuilder(Users.Csv.Bom);
        IReadOnlyList<ReportColumn>? columns = null;
        string? cursor = null;
        var count = 0;
        do
        {
            var page = (await ReportRules.FetchAsync(products, blueIdAdmin, clock, r.Product, r.Name, period, cursor, ct)).OrThrow();
            if (conceal) page = ReportRules.Conceal(page, salt);
            if (columns is null)
            {
                columns = page.Columns;
                sb.Append(string.Join(',', columns.Select(c => Users.Csv.Escape(c.Label ?? c.Key)))).Append("\r\n");
            }
            foreach (var row in page.Rows)
            {
                if (++count > ReportRules.MaxExportRows) throw AppException.Invalid("export_too_large", null);
                sb.Append(string.Join(',', columns.Select(c => Users.Csv.Escape(row.TryGetValue(c.Key, out var v) ? ReportRules.CellText(v, c.Type) : "")))).Append("\r\n");
            }
            // The same cursor again would read this page for ever.
            if (page.NextCursor is not null && page.NextCursor == cursor) throw new AppException(502, "source_incompatible");
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        await recorder.RecordAsync("report.export", "report", r.Product + "/" + r.Name, null, true, details: new Dictionary<string, string>
        {
            ["period"] = period, ["rows"] = count.ToString(CultureInfo.InvariantCulture), ["concealed"] = conceal ? "true" : "false",
        }, ct: ct);
        return sb.ToString();
    }
}

/// <summary>The common <c>activeUsers</c> report (contract 10.1, required of every product) merged into one table.</summary>
public sealed record GetActiveUsers(string Period) : IRequest<ActiveUsersDto>;

public sealed class GetActiveUsersHandler(IProductAdmin products, IClock clock) : IRequestHandler<GetActiveUsers, ActiveUsersDto>
{
    public async Task<ActiveUsersDto> Handle(GetActiveUsers r, CancellationToken ct)
    {
        var period = ReportRules.Period(r.Period);
        var days = ReportRules.Days(period);
        var to = DateOnly.FromDateTime(clock.UtcNow.UtcDateTime).AddDays(-1);
        var dates = Enumerable.Range(0, days).Select(i => to.AddDays(i - days + 1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToList();
        var series = await Task.WhenAll(products.Products.Select(async p =>
        {
            var result = await products.GetReportAsync(p.Key, "activeUsers", period, null, ct);
            var mapped = result.Map<IReadOnlyList<long?>>(data =>
            {
                var byDate = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var row in data.Rows)
                {
                    if (row.TryGetValue("date", out var d) && d.ValueKind == JsonValueKind.String && row.TryGetValue("activeUsers", out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n))
                    {
                        byDate[d.GetString()!] = n;
                    }
                }
                return dates.Select(x => byDate.TryGetValue(x, out var n) ? n : (long?)null).ToList();
            });
            return new ActiveUsersSeries(p.Key, p.Name, SourceDto.From(p.Key, mapped, p.AdminCenterUrl));
        }));
        return new ActiveUsersDto(period, dates, series);
    }
}
