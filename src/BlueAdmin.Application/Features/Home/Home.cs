using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Groups;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Home;

/// <summary>One "recommended action" merged from a product's summary (contract 4); <c>Id</c> is stable so it can be dismissed.</summary>
public sealed record RecommendationDto(string Id, string Product, string ProductName, string Code, string Severity, string? Title, string? Description, int? Count,
    string? Path, string? Url, bool Dismissed);

public sealed record ProductMetricsDto(string Product, string Name, SourceDto<IReadOnlyList<Metric>> Metrics, string? AdminUrl);

public sealed record HomeSummaryDto(IReadOnlyList<ProductMetricsDto> Products, IReadOnlyList<RecommendationDto> Recommendations, SourceDto<bool> BlueIdRecommendations);

public static class Recommendations
{
    private static readonly string[] Order = ["CRITICAL", "WARNING", "INFO"];

    public static string Id(string product, SummaryAction a) => $"{product}:{a.Code}:{a.Target?.Type}:{a.Target?.Id}";

    /// <summary>Where BlueAdmin has its own page for the target it links there (contract 4), otherwise to the product's deep link.</summary>
    public static string? Path(TargetRef? t) => t switch
    {
        { Type: "user" } => "/users/" + Uri.EscapeDataString(t.Id),
        { Type: "group" } => "/groups/" + Uri.EscapeDataString(t.Id),
        { Type: "domain" } => "/setup/domains/" + Uri.EscapeDataString(t.Id),
        { Type: "tenant" } => "/settings/profile",
        _ => null,
    };

    public static int Rank(string severity) => Array.IndexOf(Order, severity) is var i and >= 0 ? i : Order.Length;

    /// <summary>Only https links, or http on a loopback address in development (contract 12).</summary>
    public static bool SafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));
}

/// <summary>Home (spec 6.1): product metrics and recommended actions from every product's summary, each source on its own.</summary>
public sealed record GetHomeSummary : IRequest<HomeSummaryDto>;

public sealed class GetHomeSummaryHandler(IProductAdmin products, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetHomeSummary, HomeSummaryDto>
{
    public async Task<HomeSummaryDto> Handle(GetHomeSummary request, CancellationToken ct)
    {
        var results = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await products.GetSummaryAsync(p.Key, CallIdentity.Admin, null, ct))));
        var prefs = await db.UserPrefs.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub, ct);
        var dismissed = new HashSet<string>(prefs?.DismissedActions ?? [], StringComparer.Ordinal);
        var cards = results.Select(x => new ProductMetricsDto(x.Product.Key, x.Product.Name,
            SourceDto.From(x.Product.Key, x.Result.Map<IReadOnlyList<Metric>>(s => s.Metrics ?? []), x.Product.AdminCenterUrl), x.Product.AdminCenterUrl)).ToList();
        var recs = results.Where(x => x.Result.IsOk)
            .SelectMany(x => (x.Result.Value!.Actions ?? []).Select(a =>
            {
                var id = Recommendations.Id(x.Product.Key, a);
                return new RecommendationDto(id, x.Product.Key, x.Product.Name, a.Code, a.Severity, a.Title, a.Description, a.Count,
                    Recommendations.Path(a.Target), Recommendations.SafeUrl(a.DeepLink) ? a.DeepLink : x.Product.AdminCenterUrl, dismissed.Contains(id));
            }))
            .OrderBy(r => r.Dismissed).ThenBy(r => Recommendations.Rank(r.Severity)).ThenBy(r => r.Product, StringComparer.Ordinal)
            .ToList();
        // BlueID has no summary in contract 1.21 (e.g. admins without MFA): request B-03.
        return new HomeSummaryDto(cards, recs, SourceDto.Awaiting<bool>(Systems.BlueId, "B-03"));
    }
}

// ---------- admin search (spec 6.1) ----------

public sealed record SearchHit(string Kind, string Id, string Title, string? Subtitle, string Path);

public sealed record SearchDto(string Query, SourceDto<IReadOnlyList<SearchHit>>? Users, SourceDto<IReadOnlyList<SearchHit>>? Groups);

/// <summary>Users and groups matching the text; pages and settings are matched in the browser against the admin's own navigation.</summary>
public sealed record AdminSearch(string Q) : IRequest<SearchDto>;

public sealed class AdminSearchHandler(IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<AdminSearch, SearchDto>
{
    public const int Top = 5;

    public async Task<SearchDto> Handle(AdminSearch r, CancellationToken ct)
    {
        var q = (r.Q ?? "").Trim();
        if (q.Length > 200) throw AppException.Invalid("search_too_long", "q");
        if (q.Length < 2) return new SearchDto(q, null, null);
        var users = admin.Has(Permission.UsersRead)
            ? directory.ListUsersAsync(new UserQuery { Filter = ListUsers.BuildFilter(UserViews.Active, q), OrderBy = "displayName", Top = Top }, ct)
            : null;
        var groups = admin.Has(Permission.GroupsRead)
            ? directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(null, q), Top = Top }, ct)
            : null;
        SourceDto<IReadOnlyList<SearchHit>>? u = null, g = null;
        if (users is not null)
        {
            u = SourceDto.From(Systems.BlueId, (await users).Map<IReadOnlyList<SearchHit>>(p =>
                p.Items.Select(x => new SearchHit("user", x.Id, x.DisplayName, x.UserPrincipalName, "/users/" + Uri.EscapeDataString(x.Id))).ToList()));
        }
        if (groups is not null)
        {
            g = SourceDto.From(Systems.BlueId, (await groups).Map<IReadOnlyList<SearchHit>>(p =>
                p.Items.Select(x => new SearchHit("group", x.Id, x.DisplayName, x.Mail, "/groups/" + Uri.EscapeDataString(x.Id))).ToList()));
        }
        return new SearchDto(q, u, g);
    }
}
