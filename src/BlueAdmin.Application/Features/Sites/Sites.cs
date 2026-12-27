using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Sites;

/// <summary>
/// Sites (admin center Resources › Sites, inventory A-027): BlueDrive's shared spaces (P-DRIVE-12). BlueAdmin lists, adds, changes
/// deletes and restores them through the admin contract, and names the owners from BlueID.
/// </summary>
public sealed record SiteOwner(string Id, string? DisplayName, string? UserPrincipalName);

/// <param name="DeletedBy">Who deleted it; deleted sites only, null from a BlueDrive that does not say.</param>
public sealed record SiteDto(DriveSite Site, IReadOnlyList<SiteOwner> Owners, SiteOwner? DeletedBy = null);

public sealed record SiteListDto(SourceDto<IReadOnlyList<SiteDto>> Sites, string? NextCursor, bool CanEdit, string? AdminCenterUrl);

public sealed record ListSites(string? Search, string? Cursor, int Top = 50, bool Deleted = false) : IRequest<SiteListDto>;
public sealed record GetSite(string Id) : IRequest<SiteDto>;
public sealed record CreateSite(string? Name, IReadOnlyList<string>? Owners) : IRequest<SiteDto>;
public sealed record UpdateSite(string Id, string? Etag, IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<SiteDto>;
public sealed record DeleteSite(string Id) : IRequest<Unit>;
public sealed record RestoreSite(string Id) : IRequest<SiteDto>;
public sealed record PurgeSite(string Id) : IRequest<Unit>;

public static class SiteRules
{
    public static readonly IReadOnlySet<string> Sharing = new HashSet<string>(StringComparer.Ordinal) { "ONLY_ORG", "EXISTING_GUESTS", "NEW_AND_EXISTING_GUESTS", "ANYONE" };
    private static readonly IReadOnlySet<string> Writable = new HashSet<string>(StringComparer.Ordinal) { "name", "storageQuotaBytes", "externalSharing", "owners" };
    public const int MaxOwners = 50;

    /// <summary>The longest name BlueDrive takes.</summary>
    public const int MaxName = 255;

    public static IReadOnlyDictionary<string, JsonElement> Check(IReadOnlyDictionary<string, JsonElement>? values)
    {
        if (values is null || values.Count == 0) throw AppException.Invalid("no_changes");
        if (values.Keys.FirstOrDefault(k => !Writable.Contains(k)) is { } unknown) throw AppException.Invalid("field_unknown", unknown);
        if (values.TryGetValue("name", out var n) && (n.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(n.GetString()) || n.GetString()!.Length > MaxName))
            throw AppException.Invalid("field_invalid", "name");
        if (values.TryGetValue("storageQuotaBytes", out var q) && (q.ValueKind != JsonValueKind.Number || !q.TryGetInt64(out var bytes) || bytes <= 0))
            throw AppException.Invalid("field_invalid", "storageQuotaBytes");
        if (values.TryGetValue("externalSharing", out var s) && s.ValueKind != JsonValueKind.Null && (s.ValueKind != JsonValueKind.String || !Sharing.Contains(s.GetString()!)))
            throw AppException.Invalid("field_invalid", "externalSharing");
        if (values.TryGetValue("owners", out var o)
            && (o.ValueKind != JsonValueKind.Array || o.GetArrayLength() is 0 or > MaxOwners || o.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(x.GetString()))))
            throw AppException.Invalid("field_invalid", "owners");
        return values;
    }
}

/// <summary>Owner subs to names, once per distinct id; an unknown id, and one past the most looked up at once, keeps only its id.</summary>
public sealed class SiteOwnerNames(IBlueIdDirectory directory)
{
    public async Task<IReadOnlyDictionary<string, SiteOwner>> ResolveAsync(IEnumerable<string> ids, CancellationToken ct)
    {
        var distinct = ids.Distinct(StringComparer.Ordinal).Take(200).ToList();
        var found = await Task.WhenAll(distinct.Select(async id =>
        {
            var u = await directory.GetUserAsync(id, ct);
            return u.IsOk ? new SiteOwner(id, u.Value!.DisplayName, u.Value.UserPrincipalName) : new SiteOwner(id, null, null);
        }));
        return found.ToDictionary(x => x.Id, StringComparer.Ordinal);
    }

    public static SiteOwner Of(IReadOnlyDictionary<string, SiteOwner> names, string id) => names.GetValueOrDefault(id) ?? new SiteOwner(id, null, null);

    public async Task<SiteDto> DtoAsync(DriveSite site, CancellationToken ct)
    {
        var names = await ResolveAsync(site.Owners, ct);
        return new SiteDto(site, site.Owners.Select(o => Of(names, o)).ToList());
    }
}

public sealed class ListSitesHandler(IDriveSites sites, SiteOwnerNames names, IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<ListSites, SiteListDto>
{
    public async Task<SiteListDto> Handle(ListSites r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var drive = products.Find(Systems.Drive);
        var result = r.Deleted ? await sites.ListDeletedAsync(r.Search, r.Cursor, r.Top, ct) : await sites.ListAsync(r.Search, r.Cursor, r.Top, ct);
        IReadOnlyDictionary<string, SiteOwner> owners = result.IsOk
            ? await names.ResolveAsync(result.Value!.Items.SelectMany(s => s.DeletedBy is null ? s.Owners : s.Owners.Append(s.DeletedBy)), ct)
            : new Dictionary<string, SiteOwner>();
        var mapped = result.Map<IReadOnlyList<SiteDto>>(p => p.Items.Select(s => new SiteDto(s, s.Owners.Select(o => SiteOwnerNames.Of(owners, o)).ToList(),
            s.DeletedBy is null ? null : SiteOwnerNames.Of(owners, s.DeletedBy))).ToList());
        return new SiteListDto(SourceDto.From(Systems.Drive, mapped, drive?.AdminCenterUrl), result.Value?.NextCursor, admin.Has(Permission.SitesWrite), drive?.AdminCenterUrl);
    }
}

public sealed class GetSiteHandler(IDriveSites sites, SiteOwnerNames names) : IRequestHandler<GetSite, SiteDto>
{
    public async Task<SiteDto> Handle(GetSite r, CancellationToken ct) => await names.DtoAsync((await sites.GetAsync(r.Id, ct)).OrThrow(), ct);
}

public sealed class CreateSiteHandler(IDriveSites sites, SiteOwnerNames names) : IRequestHandler<CreateSite, SiteDto>
{
    public async Task<SiteDto> Handle(CreateSite r, CancellationToken ct)
    {
        var name = r.Name?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > SiteRules.MaxName) throw AppException.Invalid("field_required", "name");
        var owners = (r.Owners ?? []).Where(o => !string.IsNullOrWhiteSpace(o)).Distinct(StringComparer.Ordinal).ToList();
        if (owners.Count == 0) throw AppException.Invalid("field_required", "owners");
        if (owners.Count > SiteRules.MaxOwners) throw AppException.Invalid("field_invalid", "owners");
        return await names.DtoAsync((await sites.CreateAsync(name, owners, ct)).OrThrow(), ct);
    }
}

public sealed class UpdateSiteHandler(IDriveSites sites, SiteOwnerNames names) : IRequestHandler<UpdateSite, SiteDto>
{
    public async Task<SiteDto> Handle(UpdateSite r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        var values = SiteRules.Check(r.Values);
        var name = values.TryGetValue("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return await names.DtoAsync((await sites.UpdateAsync(r.Id, r.Etag, values, name, ct)).OrThrow(), ct);
    }
}

public sealed class DeleteSiteHandler(IDriveSites sites) : IRequestHandler<DeleteSite, Unit>
{
    public async Task<Unit> Handle(DeleteSite r, CancellationToken ct)
    {
        // The name is read first so the audit row says which site it was.
        var current = await sites.GetAsync(r.Id, ct);
        if (current.State == SourceState.NotFound) throw AppException.NotFound("site_not_found");
        (await sites.DeleteAsync(r.Id, current.Value?.Name, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>BlueDrive reads one site only while it is active: the name for the audit row comes from the deleted ones.</summary>
internal static class DeletedSiteName
{
    private const int MaxPages = 10;

    public static async Task<string?> FindAsync(IDriveSites sites, string id, CancellationToken ct)
    {
        string? name = null;
        string? cursor = null;
        for (var i = 0; i < MaxPages && name is null; i++)
        {
            var page = (await sites.ListDeletedAsync(null, cursor, 200, ct)).OrThrow();
            name = page.Items.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase))?.Name;
            cursor = page.NextCursor;
            if (name is null && string.IsNullOrEmpty(cursor)) throw AppException.NotFound("site_not_found");
        }
        return name;
    }
}

public sealed class RestoreSiteHandler(IDriveSites sites, SiteOwnerNames names) : IRequestHandler<RestoreSite, SiteDto>
{
    public async Task<SiteDto> Handle(RestoreSite r, CancellationToken ct) =>
        await names.DtoAsync((await sites.RestoreAsync(r.Id, await DeletedSiteName.FindAsync(sites, r.Id, ct), ct)).OrThrow(), ct);
}

public sealed class PurgeSiteHandler(IDriveSites sites) : IRequestHandler<PurgeSite, Unit>
{
    public async Task<Unit> Handle(PurgeSite r, CancellationToken ct)
    {
        (await sites.PurgeAsync(r.Id, await DeletedSiteName.FindAsync(sites, r.Id, ct), ct)).OrThrow();
        return Unit.Value;
    }
}
