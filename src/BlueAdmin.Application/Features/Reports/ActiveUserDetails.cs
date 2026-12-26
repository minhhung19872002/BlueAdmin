using System.Globalization;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>
/// Active users by person, the grid under "Active users" in the Microsoft 365 admin center (docs/11 M-251): everyone in BlueID with their
/// licenses and, per product, the days they were active in the period and the last such day. The days come from each product's
/// <c>adoption</c> report (contract 10.3): the highest of its categories, so a person was active on at least that many days.
/// </summary>
/// <param name="ActivityOff">The organization turned the adoption score off (docs/11 M-215), so nothing is read from the products.</param>
/// <param name="Truncated">More people than the page shows; the CSV has everyone.</param>
public sealed record ActiveUserDetailsDto(
    string Period, bool Concealed, bool ActivityOff, SourceDto<IReadOnlyList<ActiveUserRow>> People, bool Truncated, IReadOnlyList<ActivitySource> Products);

/// <param name="HasLastDay">The product also says the last day of activity (optional column of contract 10.3).</param>
/// <param name="Partial">The product has more activity than is read: some people show fewer active days than they had.</param>
public sealed record ActivitySource(string Product, string Name, SourceDto<bool> Data, bool HasLastDay, bool Partial = false);

public sealed record ActiveUserRow(
    string Id, string DisplayName, string UserPrincipalName, IReadOnlyList<string> Licenses, DateTimeOffset? LastSignInAt, IReadOnlyDictionary<string, ProductActivity> Activity);

/// <param name="LastDay">UTC day, <c>yyyy-MM-dd</c>.</param>
public sealed record ProductActivity(long Days, string? LastDay);

public sealed record GetActiveUserDetails(string Period, int MaxPeople = GetActiveUserDetails.OnScreen) : IRequest<ActiveUserDetailsDto>
{
    /// <summary>People on the page; the export goes up to <see cref="ReportRules.MaxExportRows"/>.</summary>
    public const int OnScreen = 2000;

    /// <summary>The optional column with the last day of activity (contract 10.3).</summary>
    public const string LastDayColumn = "lastActivityDate";
}

public sealed class GetActiveUserDetailsHandler(IProductAdmin products, IBlueIdDirectory directory, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetActiveUserDetails, ActiveUserDetailsDto>
{
    public async Task<ActiveUserDetailsDto> Handle(GetActiveUserDetails r, CancellationToken ct)
    {
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var privacy = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.ReportPrivacy).FirstOrDefaultAsync(ct);
        var off = privacy is { AdoptionScore: false };
        var (conceal, salt) = await ReportRules.PrivacyAsync(db, admin.TenantId, ct);
        var peopleTask = PeopleAsync(r.MaxPeople, ct);
        var activity = off ? [] : await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await ReadAsync(products, p.Key, r.Period, ct))));
        var (people, truncated) = await peopleTask;

        var known = activity.Where(a => a.Result.IsOk).Select(a => (a.Product.Key, a.Result.Value!.Users)).ToList();
        var rows = people.Map<IReadOnlyList<ActiveUserRow>>(list => list.Select(u =>
        {
            var byProduct = new Dictionary<string, ProductActivity>(StringComparer.Ordinal);
            foreach (var (key, users) in known)
            {
                if (users.TryGetValue(u.Id, out var a)) byProduct[key] = a;
            }
            var code = conceal ? ReportRules.Pseudonym(salt, "user", u.Id) : null;
            return new ActiveUserRow(code ?? u.Id, code ?? u.DisplayName, code ?? u.UserPrincipalName, u.Licenses ?? [], u.LastSignInAt, byProduct);
        }).ToList());
        return new ActiveUserDetailsDto(r.Period, conceal, off, SourceDto.From(Systems.BlueId, rows), truncated,
            activity.Select(a => new ActivitySource(a.Product.Key, a.Product.Name, SourceDto.From(a.Product.Key, a.Result.Map(_ => true), a.Product.AdminCenterUrl),
                a.Result is { IsOk: true, Value.HasLastDay: true }, a.Result is { IsOk: true, Value.Partial: true })).ToList());
    }

    private async Task<(SourceResult<List<DirectoryUser>> People, bool Truncated)> PeopleAsync(int max, CancellationToken ct)
    {
        var list = new List<DirectoryUser>();
        string? cursor = null;
        do
        {
            var page = await directory.ListUsersAsync(new UserQuery { Filter = ListUsers.BuildFilter(UserViews.Active, null), OrderBy = "displayName", Top = 999, Cursor = cursor }, ct);
            if (!page.IsOk) return (page.Forward<List<DirectoryUser>>(), false);
            list.AddRange(page.Value!.Items);
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && list.Count < max);
        var truncated = cursor is not null || list.Count > max;
        return (SourceResult<List<DirectoryUser>>.Ok(list.Take(max).ToList()), truncated);
    }

    internal sealed record Activity(Dictionary<string, ProductActivity> Users, bool HasLastDay, bool Partial);

    /// <summary>Who was active in the product in the period, from all pages of its <c>adoption</c> report.</summary>
    internal static async Task<SourceResult<Activity>> ReadAsync(IProductAdmin products, string product, string period, CancellationToken ct)
    {
        var users = new Dictionary<string, ProductActivity>(StringComparer.Ordinal);
        var hasLastDay = false;
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await products.GetReportAsync(product, AdoptionRules.Report, period, cursor, ct);
            if (!page.IsOk) return page.Forward<Activity>();
            hasLastDay |= page.Value!.Columns.Any(c => c.Key == GetActiveUserDetails.LastDayColumn);
            foreach (var row in page.Value.Rows)
            {
                if (!row.TryGetValue("user", out var u) || u.ValueKind != JsonValueKind.Object || !u.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                var days = AdoptionRules.Categories.Max(c => row.TryGetValue(c, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0);
                if (days <= 0) continue;
                var last = row.TryGetValue(GetActiveUserDetails.LastDayColumn, out var d) && d.ValueKind == JsonValueKind.String
                    && DateOnly.TryParseExact(d.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
                        ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
                users[id.GetString()!] = new ProductActivity(days, last);
            }
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && ++pages < AdoptionRules.MaxPages);
        return SourceResult<Activity>.Ok(new Activity(users, hasLastDay, cursor is not null));
    }
}

/// <summary>The same grid with everyone in it, as CSV.</summary>
public sealed record ExportActiveUserDetails(string Period) : IRequest<string>;

public sealed class ExportActiveUserDetailsHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportActiveUserDetails, string>
{
    public async Task<string> Handle(ExportActiveUserDetails r, CancellationToken ct)
    {
        var d = await mediator.Send(new GetActiveUserDetails(r.Period, ReportRules.MaxExportRows), ct);
        if (!d.People.Ok) throw new AppException(503, d.People.Code ?? "source_unavailable");
        // Cut short, the file would leave people out or say they did nothing.
        if (d.Truncated || d.Products.Any(p => p.Partial)) throw AppException.Invalid("export_too_large");
        // A product that did not answer has no columns: an empty cell would read as "not active".
        var answered = d.Products.Where(p => p.Data.Ok).ToList();
        var sb = new StringBuilder(Csv.Bom);
        var head = new List<string> { "displayName", "userPrincipalName", "licenses", "lastSignInAt" };
        foreach (var p in answered)
        {
            head.Add(p.Name + " active days");
            if (p.HasLastDay) head.Add(p.Name + " last activity");
        }
        sb.AppendJoin(',', head.Select(Csv.Escape)).Append("\r\n");
        foreach (var u in d.People.Value!)
        {
            var cells = new List<string> { u.DisplayName, u.UserPrincipalName, string.Join(';', u.Licenses), u.LastSignInAt?.ToString("O", CultureInfo.InvariantCulture) ?? "" };
            foreach (var p in answered)
            {
                var a = u.Activity.GetValueOrDefault(p.Product);
                cells.Add((a?.Days ?? 0).ToString(CultureInfo.InvariantCulture));
                if (p.HasLastDay) cells.Add(a?.LastDay ?? "");
            }
            sb.AppendJoin(',', cells.Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("report.export", "report", "activeUserDetails", null, true, details: new Dictionary<string, string>
        {
            ["period"] = r.Period, ["rows"] = d.People.Value!.Count.ToString(CultureInfo.InvariantCulture), ["concealed"] = d.Concealed ? "true" : "false",
            ["missing"] = string.Join(' ', d.Products.Where(p => !p.Data.Ok).Select(p => p.Product)),
        }, ct: ct);
        return sb.ToString();
    }
}
