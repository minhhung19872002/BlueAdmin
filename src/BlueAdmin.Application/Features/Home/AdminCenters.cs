using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Home;

public sealed record AdminCenterLink(string Key, string? Label, string Url);

public sealed record AdminCenterDto(string System, string Name, IReadOnlyList<AdminCenterLink> Links, SourceDto<bool> Source);

/// <summary>Specialist admin centers (spec 6.11): each product's own links (contract 12). A product returns only what the caller may open,
/// and one that refuses the caller (403) is left out — the admin sees only centers they have a role in.</summary>
public sealed record ListAdminCenters : IRequest<IReadOnlyList<AdminCenterDto>>;

public sealed class ListAdminCentersHandler(IProductAdmin products, IAppSettings settings, ICurrentAdmin admin) : IRequestHandler<ListAdminCenters, IReadOnlyList<AdminCenterDto>>
{
    public async Task<IReadOnlyList<AdminCenterDto>> Handle(ListAdminCenters request, CancellationToken ct)
    {
        var list = new List<AdminCenterDto>();
        // BlueID's own admin portal: operator configuration, shown to directory admins (BlueID checks again when opened).
        if (settings.BlueIdAdminUrl is { } idUrl && admin.Has(Permission.UsersRead))
        {
            list.Add(new AdminCenterDto(Systems.BlueId, "BlueID", [new AdminCenterLink("admin_center", null, idUrl)], new SourceDto<bool>(Systems.BlueId, "Ok", true, null, null, null, null)));
        }
        var results = await Task.WhenAll(products.Products.Select(async p => (Product: p, Result: await products.GetLinksAsync(p.Key, ct))));
        foreach (var (p, r) in results)
        {
            if (r.State == SourceState.Forbidden) continue;
            var links = r.IsOk
                ? r.Value!.Where(l => l.Url is not null && Recommendations.SafeUrl(l.Url)).Select(l => new AdminCenterLink(l.Key, l.Label, l.Url!)).OrderBy(l => l.Key == "admin_center" ? 0 : 1).ToList()
                : (IReadOnlyList<AdminCenterLink>)[];
            list.Add(new AdminCenterDto(p.Key, p.Name, links, SourceDto.From(p.Key, r.Map(_ => true), p.AdminCenterUrl)));
        }
        return list;
    }
}
