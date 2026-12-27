using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Me;

public sealed record MeDto(
    string Sub,
    string TenantId,
    string? DisplayName,
    string? Email,
    string? UserPrincipalName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<NavItemDto> Navigation,
    PrefsDto Prefs,
    string Locale,
    string TimeZone,
    bool IsSupportSession,
    bool IsTenantAdmin,
    int? IdleTimeoutMinutes = null,
    IReadOnlyList<UnitAccessDto>? Units = null,
    PartnerDto? Partner = null);

/// <summary>The partner this session works for, in the customer's organization (contract 1.87).</summary>
public sealed record PartnerDto(string Name);

/// <summary>A role over some organizational units (docs/11 M-146): what it allows on their people.</summary>
public sealed record UnitAccessDto(string Name, IReadOnlyList<string> UnitIds, IReadOnlyList<string> Permissions);

public sealed record NavItemDto(string Key, string Module, string Path, bool InSimplifiedView, IReadOnlyList<NavItemDto> Children)
{
    public static NavItemDto From(NavItem n) => new(n.Key, n.Module, n.Path, n.InSimplifiedView, n.Children.Select(From).ToList());
}

public sealed record PrefsDto(IReadOnlyList<HomeCard> HomeLayout, IReadOnlyList<string> PinnedNav, bool SimplifiedView, string? Locale, string? TimeZone, IReadOnlyList<string> DismissedActions, bool NavPinnedOnly = false, IReadOnlyList<string>? FavoriteSetupSteps = null);

public sealed record GetMe : IRequest<MeDto>;

public sealed class GetMeHandler(ICurrentAdmin admin, IBlueAdminDb db, Integrations.Products.IProductAdmin products) : IRequestHandler<GetMe, MeDto>
{
    public async Task<MeDto> Handle(GetMe request, CancellationToken ct)
    {
        var prefs = await db.UserPrefs.AsNoTracking().FirstOrDefaultAsync(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub, ct);
        var roles = admin.Roles;
        var org = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == admin.TenantId)
            .Select(o => new { o.IdleTimeoutMinutes, o.ReportPrivacy }).FirstOrDefaultAsync(ct);
        var nav = Navigation.For(roles, admin.UnitScope);
        // M-215: an organization that turned the adoption score off does not see its page.
        if (org is { ReportPrivacy.AdoptionScore: false }) nav = Navigation.Without(nav, "reports.adoption");
        // Add-ins are BlueOffice's: no page where it is not connected.
        if (products.Find(Systems.Office) is null) nav = Navigation.Without(nav, "settings.addins");
        return new MeDto(
            admin.Sub,
            admin.TenantId,
            admin.DisplayName,
            admin.Email,
            admin.UserPrincipalName,
            roles.OrderBy(r => r, StringComparer.Ordinal).ToList(),
            PermissionMap.All(roles).Select(p => p.ToString()).ToList(),
            nav.Select(NavItemDto.From).ToList(),
            ToDto(prefs),
            // English until the admin picks a language in settings (not the browser, not the BlueID profile or tenant).
            prefs?.Locale ?? "en",
            prefs?.TimeZone ?? admin.TimeZone,
            admin.IsSupportSession,
            AdminRoles.IsAnyTenantAdmin(roles),
            org?.IdleTimeoutMinutes,
            admin.UnitScope?.Units.Select(u => new UnitAccessDto(u.Name, u.UnitIds, u.Permissions.Select(p => p.ToString()).Order(StringComparer.Ordinal).ToList())).ToList(),
            admin.Partner is { } partner ? new PartnerDto(partner.Name) : null);
    }

    public static PrefsDto ToDto(UserPrefs? p) => p is null
        ? new PrefsDto(DefaultHome, [], false, null, null, [], false, [])
        : new PrefsDto(p.HomeLayout.Count > 0 ? WithNewCards(p.HomeLayout) : DefaultHome, p.PinnedNav, p.SimplifiedView, p.Locale, p.TimeZone, p.DismissedActions, p.NavPinnedOnly, p.FavoriteSetupSteps);

    /// <summary>Home cards (spec 6.1) in their default order.</summary>
    public static readonly IReadOnlyList<HomeCard> DefaultHome =
    [
        new() { Key = "users" }, new() { Key = "billing" }, new() { Key = "domains" }, new() { Key = "health" },
        new() { Key = "messages" }, new() { Key = "recommended" }, new() { Key = "support" }, new() { Key = "setup" },
        new() { Key = "products" }, new() { Key = "dataLocation" },
    ];

    /// <summary>A layout saved before a card existed shows the new card at the end, so admins find it without resetting.</summary>
    private static IReadOnlyList<HomeCard> WithNewCards(IReadOnlyList<HomeCard> saved) =>
        [.. saved, .. DefaultHome.Where(d => saved.All(s => s.Key != d.Key)).Select(d => new HomeCard { Key = d.Key })];
}
