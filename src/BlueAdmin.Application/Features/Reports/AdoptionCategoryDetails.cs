using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Reports;

/// <summary>
/// One category of the adoption score (docs/11 M-271, like Adoption Score › Communication › View details): how many people, in which
/// product, how often, and in which departments, offices and countries.
/// </summary>
/// <param name="Groups">Group level aggregates; null when BlueID has more people than are read (<paramref name="TooManyPeople"/>).</param>
public sealed record AdoptionCategoryDto(
    string Period, string Category, SourceDto<int> People, int ActiveUsers, double? Percent, IReadOnlyList<AdoptionProduct> Products,
    IReadOnlyList<AdoptionFrequency> Frequency, SourceDto<IReadOnlyList<AdoptionBreakdown>> Groups, bool TooManyPeople);

/// <param name="Measured">The product's report has the category; without it <paramref name="ActiveUsers"/> says nothing.</param>
/// <param name="Partial">The product has more activity than is read.</param>
public sealed record AdoptionProduct(string Product, string Name, SourceDto<bool> Data, bool Measured, int ActiveUsers, double? Percent, bool Partial = false);

/// <summary>People active on <paramref name="From"/> to <paramref name="To"/> days of the period.</summary>
public sealed record AdoptionFrequency(int From, int To, int People);

/// <param name="Attribute"><c>department</c>, <c>office</c> or <c>country</c>.</param>
/// <param name="Hidden">Groups left out because they have fewer than <see cref="GetAdoptionCategory.MinGroup"/> people.</param>
public sealed record AdoptionBreakdown(string Attribute, IReadOnlyList<AdoptionGroup> Groups, int Hidden);

public sealed record AdoptionGroup(string Name, int People, int ActiveUsers, double Percent);

public sealed record GetAdoptionCategory(string Category, string Period) : IRequest<AdoptionCategoryDto>
{
    /// <summary>Fewest people a group needs to be shown, as in the Microsoft 365 admin center: smaller ones would point at persons.</summary>
    public const int MinGroup = 10;

    /// <summary>Most people read from BlueID for the breakdown.</summary>
    public const int MaxPeople = 20_000;
}

public sealed class GetAdoptionCategoryHandler(IProductAdmin products, IBlueIdAdmin blueId, IBlueIdDirectory directory, IBlueAdminDb db, ICurrentAdmin admin)
    : IRequestHandler<GetAdoptionCategory, AdoptionCategoryDto>
{
    public async Task<AdoptionCategoryDto> Handle(GetAdoptionCategory r, CancellationToken ct)
    {
        if (!AdoptionRules.Categories.Contains(r.Category, StringComparer.Ordinal)) throw AppException.NotFound("adoption_category_unknown");
        if (!AdoptionRules.Periods.Contains(r.Period, StringComparer.Ordinal)) throw AppException.Invalid("period_unsupported", "period");
        var privacy = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId).Select(o => o.ReportPrivacy).FirstOrDefaultAsync(ct);
        if (privacy is { AdoptionScore: false }) throw AppException.Conflict("adoption_score_off");

        var overviewTask = blueId.GetOverviewAsync(ct);
        var membersTask = MembersAsync(ct);
        var perProduct = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await GetAdoptionHandler.ReadAsync(products, p.Key, r.Period, ct))));
        var people = (await overviewTask).Map(o => Math.Max(0, o.Members - o.Disabled));
        var (members, tooMany) = await membersTask;
        double? Share(int n) => people is { IsOk: true, Value: > 0 } ? Percent(n, people.Value) : null;

        // Days per person: the most any product saw. Days in two products may be the same days, so they are not added up.
        var days = new Dictionary<string, long>(StringComparer.Ordinal);
        var rows = new List<AdoptionProduct>();
        foreach (var (product, result) in perProduct)
        {
            var measured = result.IsOk && result.Value!.Categories.Contains(r.Category, StringComparer.Ordinal);
            var here = new HashSet<string>(StringComparer.Ordinal);
            if (measured)
            {
                foreach (var (user, did) in result.Value!.Active)
                {
                    if (!did.TryGetValue(r.Category, out var n)) continue;
                    here.Add(user);
                    days[user] = Math.Max(n, days.GetValueOrDefault(user));
                }
            }
            rows.Add(new AdoptionProduct(product.Key, product.Name, SourceDto.From(product.Key, result.Map(_ => true), product.AdminCenterUrl), measured, here.Count, measured ? Share(here.Count) : null, measured && result.Value!.Partial));
        }

        var any = rows.Any(p => p.Measured);
        (int From, int To)[] bands = r.Period == "D7" ? [(1, 1), (2, 3), (4, 7)] : [(1, 3), (4, 7), (8, 14), (15, 30)];
        // A product that counts more days than the period has still belongs in the last band.
        var frequency = bands.Select((b, i) => new AdoptionFrequency(b.From, b.To, days.Values.Count(n => n >= b.From && (i == bands.Length - 1 || n <= b.To)))).ToList();
        var groups = members.Map<IReadOnlyList<AdoptionBreakdown>>(list => tooMany || !any ? [] :
        [
            Break("department", list, u => u.Department, days),
            Break("office", list, u => u.Office, days),
            Break("country", list, u => u.UsageLocation, days),
        ]);
        return new AdoptionCategoryDto(r.Period, r.Category, SourceDto.From(Systems.BlueId, people), days.Count, any ? Share(days.Count) : null, rows, any ? frequency : [],
            SourceDto.From(Systems.BlueId, groups), tooMany);
    }

    private static double Percent(int n, int of) => Math.Round(Math.Min(100.0, n * 100.0 / of), 1);

    private static AdoptionBreakdown Break(string attribute, List<DirectoryUser> members, Func<DirectoryUser, string?> value, Dictionary<string, long> days)
    {
        var all = members.Where(u => !string.IsNullOrWhiteSpace(value(u))).GroupBy(u => value(u)!.Trim(), StringComparer.OrdinalIgnoreCase).ToList();
        var shown = all.Where(g => g.Count() >= GetAdoptionCategory.MinGroup)
            .Select(g =>
            {
                var active = g.Count(u => days.ContainsKey(u.Id));
                return new AdoptionGroup(g.Key, g.Count(), active, Percent(active, g.Count()));
            })
            .OrderBy(g => g.Percent).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList();
        return new AdoptionBreakdown(attribute, shown, all.Count - shown.Count);
    }

    /// <summary>The enabled members, the same people the score counts: no guests, rooms or blocked accounts.</summary>
    private async Task<(SourceResult<List<DirectoryUser>> People, bool TooMany)> MembersAsync(CancellationToken ct)
    {
        var list = new List<DirectoryUser>();
        string? cursor = null;
        do
        {
            var page = await directory.ListUsersAsync(new UserQuery { Filter = ListUsers.BuildFilter(UserViews.Active, null), OrderBy = "displayName", Top = 999, Cursor = cursor }, ct);
            if (!page.IsOk) return (page.Forward<List<DirectoryUser>>(), false);
            list.AddRange(page.Value!.Items.Where(u => u is { IsGuest: false, IsResource: false, AccountEnabled: true }));
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && list.Count < GetAdoptionCategory.MaxPeople);
        return (SourceResult<List<DirectoryUser>>.Ok(list), cursor is not null);
    }
}
