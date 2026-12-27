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
    string? Path, string? Url, bool Dismissed, string? TitleKey = null, string? DescriptionKey = null);

public sealed record ProductMetricsDto(string Product, string Name, SourceDto<IReadOnlyList<Metric>> Metrics, string? AdminUrl);

public sealed record HomeSummaryDto(IReadOnlyList<ProductMetricsDto> Products, IReadOnlyList<RecommendationDto> Recommendations, SourceDto<bool> BlueIdRecommendations);

public static class Recommendations
{
    private static readonly string[] Order = ["CRITICAL", "WARNING", "INFO"];

    public static string Id(string product, SummaryAction a) => $"{product}:{a.Code}:{a.Target?.Type}:{a.Target?.Id}";

    /// <summary>Where BlueAdmin has its own page for the target it links there (contract 4), otherwise to the product's deep link.</summary>
    public static string? Path(TargetRef? t, string? deepLink = null) => t switch
    {
        { Type: "user" } => "/users/" + Uri.EscapeDataString(t.Id),
        { Type: "group" } => "/groups/" + Uri.EscapeDataString(t.Id),
        { Type: "domain" } => "/setup/domains/" + Uri.EscapeDataString(t.Id),
        // What concerns the whole organization is done where the product says; without a link its profile is the nearest page.
        { Type: "tenant" } => SafeUrl(deepLink) ? null : "/settings/profile",
        _ => null,
    };

    public static int Rank(string severity) => Array.IndexOf(Order, severity) is var i and >= 0 ? i : Order.Length;

    /// <summary>Only https links, or http on a loopback address in development (contract 12).</summary>
    public static bool SafeUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || (u.Scheme == Uri.UriSchemeHttp && u.IsLoopback));
}

/// <summary>BlueID's figures and the actions BlueAdmin derives from them (contract 1.23 has no list of actions for BlueID).</summary>
public static class IdentityInsights
{
    public static IReadOnlyList<Metric> Metrics(TenantOverview o) =>
    [
        new("members", "home.id.members", "Members", o.Members, null, null),
        new("guests", "home.id.guests", "Guests", o.Guests, null, null),
        new("disabled", "home.id.disabled", "Sign-in blocked", o.Disabled, null, null),
        new("groups", "home.id.groups", "Groups", o.Groups, null, null),
        new("mfaPercent", "home.id.mfaPercent", "Multifactor coverage", Math.Round(o.MfaPercent, 1), "percent", null),
        new("signInsLast7Days", "home.id.signIns", "Sign-ins, 7 days", o.SignInsLast7Days, null, null),
        new("failedSignInsLast7Days", "home.id.failedSignIns", "Failed sign-ins, 7 days", o.FailedSignInsLast7Days, null, null),
    ];

    /// <summary>(code, severity, count, path) for each thing an admin should look at; codes are stable so they can be dismissed.</summary>
    public static IReadOnlyList<(string Code, string Severity, int? Count, string Path)> Actions(TenantOverview o)
    {
        var list = new List<(string, string, int?, string)>();
        if (o.Domains > o.VerifiedDomains) list.Add(("unverifiedDomains", "WARNING", o.Domains - o.VerifiedDomains, "/setup/domains"));
        if (o.Members > 0 && o.MfaPercent < 100) list.Add(("mfaCoverage", o.MfaPercent < 80 ? "WARNING" : "INFO", (int)Math.Round(100 - o.MfaPercent), "/settings/security"));
        if (o.FailedSignInsLast7Days > 0) list.Add(("failedSignIns", "INFO", o.FailedSignInsLast7Days, "/reports"));
        if (o.ExpiringSecrets > 0) list.Add(("expiringSecrets", "WARNING", o.ExpiringSecrets, "/reports/audit"));
        foreach (var l in o.Licences ?? [])
        {
            if (l.Seats > 0 && l.Used >= l.Seats) list.Add(("seatsFull:" + l.Sku, "WARNING", l.Used, "/billing"));
        }
        return list;
    }
}

/// <summary>Home (spec 6.1): product metrics and recommended actions from every product's summary, each source on its own.</summary>
public sealed record GetHomeSummary : IRequest<HomeSummaryDto>;

public sealed class GetHomeSummaryHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetHomeSummary, HomeSummaryDto>
{
    public async Task<HomeSummaryDto> Handle(GetHomeSummary request, CancellationToken ct)
    {
        var overviewTask = blueIdAdmin.AdminApiEnabled ? blueIdAdmin.GetOverviewAsync(ct) : Task.FromResult(SourceResult<TenantOverview>.Fail(SourceState.AwaitingBlueId, "B-02"));
        var results = await Task.WhenAll(products.OpenTo(admin).Select(async p => (Product: p, Result: await products.GetSummaryAsync(p.Key, CallIdentity.Admin, null, ct))));
        var overview = await overviewTask;
        var prefs = await db.UserPrefs.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub, ct);
        var dismissed = new HashSet<string>(prefs?.DismissedActions ?? [], StringComparer.Ordinal);
        var cards = results.Select(x => new ProductMetricsDto(x.Product.Key, x.Product.Name,
            SourceDto.From(x.Product.Key, x.Result.Map<IReadOnlyList<Metric>>(s => s.Metrics ?? []), x.Product.AdminCenterUrl), x.Product.AdminCenterUrl)).ToList();
        cards.Insert(0, new ProductMetricsDto(Systems.BlueId, "BlueID", SourceDto.From(Systems.BlueId, overview.Map(IdentityInsights.Metrics)), null));
        var identity = overview.IsOk
            ? IdentityInsights.Actions(overview.Value!).Select(a =>
            {
                var id = $"{Systems.BlueId}:{a.Code}::";
                var key = a.Code.Split(':')[0];
                return new RecommendationDto(id, Systems.BlueId, "BlueID", a.Code, a.Severity, null, null, a.Count, a.Path, null, dismissed.Contains(id),
                    "home.id.action." + key + ".title", "home.id.action." + key + ".description");
            })
            : [];
        var recs = identity.Concat(results.Where(x => x.Result.IsOk)
            .SelectMany(x => (x.Result.Value!.Actions ?? []).Select(a =>
            {
                var id = Recommendations.Id(x.Product.Key, a);
                return new RecommendationDto(id, x.Product.Key, x.Product.Name, a.Code, a.Severity, a.Title, a.Description, a.Count,
                    Recommendations.Path(a.Target, a.DeepLink), Recommendations.SafeUrl(a.DeepLink) ? a.DeepLink : x.Product.AdminCenterUrl, dismissed.Contains(id), a.TitleKey, a.DescriptionKey);
            })))
            .OrderBy(r => r.Dismissed).ThenBy(r => Recommendations.Rank(r.Severity)).ThenBy(r => r.Product, StringComparer.Ordinal)
            .ToList();
        return new HomeSummaryDto(cards, recs, SourceDto.From(Systems.BlueId, overview.Map(_ => true)));
    }
}

// ---------- admin search (spec 6.1) ----------

public sealed record SearchHit(string Kind, string Id, string Title, string? Subtitle, string Path);

public sealed record SearchDto(string Query, SourceDto<IReadOnlyList<SearchHit>>? Users, SourceDto<IReadOnlyList<SearchHit>>? Groups,
    SourceDto<IReadOnlyList<SearchHit>>? Domains = null, IReadOnlyList<SearchHit>? Articles = null);

/// <summary>
/// Users, groups, domains (docs/11 M-013) and help articles (message center posts, as Help &amp; support finds them) matching the text;
/// pages and settings are matched in the browser against the admin's own navigation.
/// </summary>
public sealed record AdminSearch(string Q) : IRequest<SearchDto>;

public sealed class AdminSearchHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, ISender mediator) : IRequestHandler<AdminSearch, SearchDto>
{
    public const int Top = 5;

    public async Task<SearchDto> Handle(AdminSearch r, CancellationToken ct)
    {
        var q = (r.Q ?? "").Trim();
        if (q.Length > 200) throw AppException.Invalid("search_too_long", "q");
        if (q.Length < 2) return new SearchDto(q, null, null);
        var users = admin.HasInUnit(Permission.UsersRead)
            ? directory.ListUsersAsync(new UserQuery { Filter = ListUsers.BuildFilter(UserViews.Active, q), OrderBy = "displayName", Top = Top }, ct)
            : null;
        var groups = admin.HasInUnit(Permission.GroupsRead)
            ? directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(null, q), Top = Top }, ct)
            : null;
        var domains = admin.Has(Permission.DomainsRead) ? blueIdAdmin.ListDomainsAsync(ct) : null;
        SourceDto<IReadOnlyList<SearchHit>>? u = null, g = null, d = null;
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
        if (domains is not null)
        {
            d = SourceDto.From(Systems.BlueId, (await domains).Map<IReadOnlyList<SearchHit>>(list => list
                .Where(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || (x.UnicodeName?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
                .OrderBy(x => x.Name, StringComparer.Ordinal).Take(Top)
                .Select(x => new SearchHit("domain", x.Id, x.UnicodeName ?? x.Name, null, "/setup/domains/" + Uri.EscapeDataString(x.Name))).ToList()));
        }
        IReadOnlyList<SearchHit>? articles = null;
        if (admin.Has(Permission.MessagesRead))
        {
            articles = (await mediator.Send(new Support.SuggestArticles(q), ct))
                .Take(Top).Select(p => new SearchHit("article", p.Id.ToString("D"), p.Title, null, "/messages/" + p.Id.ToString("D"))).ToList();
        }
        return new SearchDto(q, u, g, d, articles);
    }
}
