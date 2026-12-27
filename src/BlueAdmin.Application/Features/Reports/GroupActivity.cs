using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>
/// Activity of the collaboration groups, as "Microsoft 365 Groups activity" in the Microsoft 365 admin center (docs/11 M-260): every such
/// group of BlueID with what the products count for it (their <c>groupActivity</c> report, contract 10.6).
/// </summary>
/// <param name="Truncated">More groups than are read.</param>
public sealed record GroupActivityDto(string Period, bool Concealed, SourceDto<IReadOnlyList<GroupActivityRow>> Groups, bool Truncated, IReadOnlyList<GroupActivitySource> Products);

/// <param name="Columns">The numbers this product counts, in the order of the contract.</param>
/// <param name="Partial">The product has more groups than are read.</param>
public sealed record GroupActivitySource(string Product, string Name, SourceDto<bool> Data, IReadOnlyList<string> Columns, bool Partial);

/// <param name="LastActivity">UTC day, <c>yyyy-MM-dd</c>: the latest of the products.</param>
/// <param name="Values">By column; a missing one means that product has nothing open for the group.</param>
public sealed record GroupActivityRow(string Id, string DisplayName, string? Mail, string? Visibility, string? LastActivity, IReadOnlyDictionary<string, long> Values);

public sealed record GetGroupActivity(string Period) : IRequest<GroupActivityDto>
{
    public const string Report = "groupActivity";
    public const int MaxGroups = 5000;

    public static readonly IReadOnlyDictionary<string, string[]> Columns = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        [Systems.Mail] = ["mailReceived"],
        [Systems.Chat] = ["channelMessages", "activeUsers"],
        [Systems.Drive] = ["files", "activeFiles", "storageUsed"],
    };
}

public sealed class GetGroupActivityHandler(IProductAdmin products, IBlueIdDirectory directory, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetGroupActivity, GroupActivityDto>
{
    private sealed record Counted(Dictionary<string, (string? Last, Dictionary<string, long> Values)> Groups, bool Partial);

    public async Task<GroupActivityDto> Handle(GetGroupActivity r, CancellationToken ct)
    {
        var period = ReportRules.Period(r.Period);
        var (conceal, salt) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        var groupsTask = GroupsAsync(ct);
        var counted = await Task.WhenAll(products.Products.Where(p => GetGroupActivity.Columns.ContainsKey(p.Key))
            .Select(async p => (Product: p, Result: await ReadAsync(p.Key, period, ct))));
        var (groups, truncated) = await groupsTask;
        var rows = groups.Map<IReadOnlyList<GroupActivityRow>>(list => list.Select(g =>
        {
            var values = new Dictionary<string, long>(StringComparer.Ordinal);
            string? last = null;
            foreach (var c in counted.Where(c => c.Result.IsOk))
            {
                if (!c.Result.Value!.Groups.TryGetValue(g.Id, out var found)) continue;
                foreach (var (k, v) in found.Values) values[k] = v;
                if (string.CompareOrdinal(found.Last, last) > 0) last = found.Last;
            }
            var code = conceal ? ReportRules.Pseudonym(salt, "group", g.Id) : null;
            return new GroupActivityRow(code ?? g.Id, code ?? g.DisplayName, conceal ? null : g.Mail, g.Visibility, last, values);
        }).ToList());
        return new GroupActivityDto(period, conceal, SourceDto.From(Systems.BlueId, rows), truncated,
            counted.Select(c => new GroupActivitySource(c.Product.Key, c.Product.Name, SourceDto.From(c.Product.Key, c.Result.Map(_ => true), c.Product.AdminCenterUrl),
                GetGroupActivity.Columns[c.Product.Key], c.Result is { IsOk: true, Value.Partial: true })).ToList());
    }

    private async Task<(SourceResult<List<DirectoryGroup>> Groups, bool Truncated)> GroupsAsync(CancellationToken ct)
    {
        var list = new List<DirectoryGroup>();
        string? cursor = null;
        do
        {
            var page = await directory.ListGroupsAsync(new UserQuery { Filter = Features.Groups.ListGroups.BuildFilter("COLLABORATION", null), Top = 999, Cursor = cursor }, ct);
            if (!page.IsOk) return (page.Forward<List<DirectoryGroup>>(), false);
            list.AddRange(page.Value!.Items);
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && list.Count < GetGroupActivity.MaxGroups);
        return (SourceResult<List<DirectoryGroup>>.Ok(list.OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList()), cursor is not null);
    }

    private async Task<SourceResult<Counted>> ReadAsync(string product, string period, CancellationToken ct)
    {
        var groups = new Dictionary<string, (string?, Dictionary<string, long>)>(StringComparer.Ordinal);
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, GetGroupActivity.Report, period, cursor, ct);
            if (!page.IsOk) return page.Forward<Counted>();
            foreach (var row in page.Value!.Rows)
            {
                if (!row.TryGetValue("group", out var g) || g.ValueKind != JsonValueKind.Object || !g.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                var values = new Dictionary<string, long>(StringComparer.Ordinal);
                foreach (var c in GetGroupActivity.Columns[product])
                {
                    if (row.TryGetValue(c, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n)) values[c] = n;
                }
                var last = row.TryGetValue(GetActiveUserDetails.LastDayColumn, out var d) && d.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ? d.GetString() : null;
                groups[id.GetString()!] = (last, values);
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<Counted>.Ok(new Counted(groups, cursor is not null));
    }
}

/// <summary>The same table as CSV.</summary>
public sealed record ExportGroupActivity(string Period) : IRequest<string>;

public sealed class ExportGroupActivityHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportGroupActivity, string>
{
    public async Task<string> Handle(ExportGroupActivity r, CancellationToken ct)
    {
        var d = await mediator.Send(new GetGroupActivity(r.Period), ct);
        if (!d.Groups.Ok) throw new AppException(503, d.Groups.Code ?? "source_unavailable");
        // Cut short, the file would leave groups out or say nothing happened in them.
        if (d.Truncated || d.Products.Any(p => p.Partial)) throw AppException.Invalid("export_too_large");
        // A product that did not answer has no columns: an empty cell would read as "no activity".
        var columns = d.Products.Where(p => p.Data.Ok).SelectMany(p => p.Columns).ToList();
        var sb = new StringBuilder(Csv.Bom);
        sb.AppendJoin(',', new[] { "displayName", "mail", "visibility", GetActiveUserDetails.LastDayColumn }.Concat(columns).Select(Csv.Escape)).Append("\r\n");
        foreach (var g in d.Groups.Value!)
        {
            sb.AppendJoin(',', new[] { g.DisplayName, g.Mail ?? "", g.Visibility ?? "", g.LastActivity ?? "" }
                .Concat(columns.Select(c => g.Values.TryGetValue(c, out var n) ? n.ToString(CultureInfo.InvariantCulture) : "")).Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("report.export", "report", GetGroupActivity.Report, null, true, details: new Dictionary<string, string>
        {
            ["period"] = r.Period, ["rows"] = d.Groups.Value!.Count.ToString(CultureInfo.InvariantCulture), ["concealed"] = d.Concealed ? "true" : "false",
            ["missing"] = string.Join(' ', d.Products.Where(p => !p.Data.Ok).Select(p => p.Product)),
        }, ct: ct);
        return sb.ToString();
    }
}
