using System.Text.Json;
using System.Text.Json.Nodes;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Settings;

public sealed record ServiceEntry(string Key, string Name, string? AdminCenterUrl, bool CanEdit);

/// <summary>Settings → Services (spec 6.7): one entry per product, each opening its org settings (contract 9).</summary>
public sealed record ListServices : IRequest<IReadOnlyList<ServiceEntry>>;

public sealed class ListServicesHandler(IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<ListServices, IReadOnlyList<ServiceEntry>>
{
    public Task<IReadOnlyList<ServiceEntry>> Handle(ListServices request, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<ServiceEntry>>(products.Products
            .Select(p => new ServiceEntry(p.Key, p.Name, p.AdminCenterUrl, admin.Has(Permission.SettingsWrite) || admin.Has(ProductAccess.For(p.Key)))).ToList());
}

public sealed record ProductSettingsDto(string Product, string Name, string? AdminCenterUrl, SourceDto<JsonElement> Settings, bool CanEdit);

public sealed record GetProductSettings(string Product) : IRequest<ProductSettingsDto>;

public sealed class GetProductSettingsHandler(IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<GetProductSettings, ProductSettingsDto>
{
    public async Task<ProductSettingsDto> Handle(GetProductSettings r, CancellationToken ct)
    {
        var p = ProductAccess.Require(products, r.Product);
        var doc = await products.GetSettingsAsync(p.Key, ct);
        return new ProductSettingsDto(p.Key, p.Name, p.AdminCenterUrl, SourceDto.From(p.Key, doc, p.AdminCenterUrl),
            admin.Has(Permission.SettingsWrite) || admin.Has(ProductAccess.For(p.Key)));
    }
}

public sealed record PatchProductSettings(string Product, string? Etag, IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<JsonElement>;

public sealed class PatchProductSettingsHandler(IProductAdmin products, ICurrentAdmin admin, IClock clock, Health.IAppSettings settings) : IRequestHandler<PatchProductSettings, JsonElement>
{
    public async Task<JsonElement> Handle(PatchProductSettings r, CancellationToken ct)
    {
        var p = ProductAccess.Require(products, r.Product);
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(428, "if_match_required");
        ProductAccess.ValidateValues(r.Values);
        var current = (await products.GetSettingsAsync(p.Key, ct)).OrThrow();
        var full = admin.Has(Permission.SettingsWrite) || admin.Has(ProductAccess.For(p.Key));
        // A security admin may change only the fields the product tags "security" (contract 9).
        if (!full && !(admin.Has(Permission.SecuritySettingsWrite) && r.Values!.Keys.All(SecuritySettings.TaggedKeys(current).Contains))) throw new AppException(403, "forbidden");
        if (ProductAccess.SensitiveKeys(current).Overlaps(r.Values!.Keys)) ProductAccess.RequireRecentSignIn(admin, clock, settings);
        return (await products.PatchSettingsAsync(p.Key, r.Etag, r.Values!, ct)).OrThrow();
    }
}

// ---------- security and privacy (spec 6.7) ----------

public sealed record ProductSecurityDto(string Product, string Name, string? AdminCenterUrl, SourceDto<JsonElement> Settings, bool CanEdit);

public sealed record SecuritySettingsDto(
    SourceDto<JsonElement> TokenPolicy,
    SourceDto<object> PasswordPolicy,
    SourceDto<object> DefaultMfa,
    SourceDto<object> SelfServiceReset,
    IReadOnlyList<ProductSecurityDto> Products,
    bool CanEdit);

public sealed record GetSecuritySettings : IRequest<SecuritySettingsDto>;

public static class SecuritySettings
{
    public static IReadOnlySet<string> TaggedKeys(JsonElement doc, string tag = "security")
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        if (doc.ValueKind != JsonValueKind.Object || !doc.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Array) return keys;
        foreach (var f in fields.EnumerateArray())
        {
            if (f.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Array && tags.EnumerateArray().Any(t => t.GetString() == tag)
                && f.TryGetProperty("key", out var k))
            {
                keys.Add(k.GetString()!);
            }
        }
        return keys;
    }

    /// <summary>The settings document with only the fields carrying <paramref name="tag"/>.</summary>
    public static JsonElement Only(JsonElement doc, string tag)
    {
        var keys = TaggedKeys(doc, tag);
        var node = JsonNode.Parse(doc.GetRawText())!.AsObject();
        if (node["fields"] is JsonArray fields)
        {
            var kept = new JsonArray();
            foreach (var f in fields.ToList())
            {
                if (f?["key"]?.GetValue<string>() is { } k && keys.Contains(k)) kept.Add(f.DeepClone());
            }
            node["fields"] = kept;
        }
        return JsonSerializer.SerializeToElement(node);
    }
}

public sealed class GetSecuritySettingsHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetSecuritySettings, SecuritySettingsDto>
{
    public async Task<SecuritySettingsDto> Handle(GetSecuritySettings request, CancellationToken ct)
    {
        var token = blueIdAdmin.AdminApiEnabled
            ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetTokenPolicyAsync(ct))
            : SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-02");
        var perProduct = await Task.WhenAll(products.Products.Select(async p =>
        {
            var doc = await products.GetSettingsAsync(p.Key, ct);
            return new ProductSecurityDto(p.Key, p.Name, p.AdminCenterUrl,
                SourceDto.From(p.Key, doc.Map(d => SecuritySettings.Only(d, "security")), p.AdminCenterUrl),
                admin.Has(Permission.SecuritySettingsWrite) || admin.Has(ProductAccess.For(p.Key)));
        }));
        return new SecuritySettingsDto(token,
            SourceDto.Awaiting<object>(Systems.BlueId, "B-03"),
            SourceDto.Awaiting<object>(Systems.BlueId, "B-03"),
            SourceDto.Awaiting<object>(Systems.BlueId, "B-03"),
            perProduct.Where(x => x.Settings.State != "Ok" || (x.Settings.Value.TryGetProperty("fields", out var f) && f.GetArrayLength() > 0)).ToList(),
            admin.Has(Permission.SecuritySettingsWrite));
    }
}

// ---------- organization profile (spec 6.7) ----------

public sealed record TileDto(Guid Id, string Name, string Url, string? Description, string? IconUrl);

public sealed record OrgProfileDto(
    SourceDto<DirectoryTenant> Tenant,
    Capability EditTenant,
    Capability Branding,
    IReadOnlyList<TileDto> Tiles,
    bool ConcealNames,
    bool CanEdit);

public sealed record GetOrgProfile : IRequest<OrgProfileDto>;

public sealed class GetOrgProfileHandler(IBlueIdDirectory directory, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetOrgProfile, OrgProfileDto>
{
    public async Task<OrgProfileDto> Handle(GetOrgProfile request, CancellationToken ct)
    {
        var tenant = await directory.GetTenantAsync(ct);
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct) ?? new OrgPrefs();
        return new OrgProfileDto(SourceDto.From(Systems.BlueId, tenant),
            new Capability(false, "B-03"), new Capability(false, "B-03"),
            prefs.LauncherTiles.Select(t => new TileDto(t.Id, t.Name, t.Url, t.Description, t.IconUrl)).ToList(),
            prefs.ReportPrivacy.ConcealNames,
            admin.Has(Permission.OrgProfileWrite));
    }
}

public sealed record TileInput(string Name, string Url, string? Description, string? IconUrl);

/// <summary>Custom app-launcher tiles and report privacy — BlueAdmin's own data (spec 5), one audit row per change.</summary>
public sealed record UpdateOrgPrefs(IReadOnlyList<TileInput>? Tiles, bool? ConcealNames) : IRequest<OrgProfileDto>;

public sealed class UpdateOrgPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator) : IRequestHandler<UpdateOrgPrefs, OrgProfileDto>
{
    public const int MaxTiles = 24;

    public async Task<OrgProfileDto> Handle(UpdateOrgPrefs r, CancellationToken ct)
    {
        if (r.Tiles is null && r.ConcealNames is null) throw AppException.Invalid("no_changes", null);
        if (r.Tiles is { Count: > MaxTiles }) throw AppException.Invalid("too_many_tiles", "tiles");
        foreach (var (t, i) in (r.Tiles ?? []).Select((t, i) => (t, i)))
        {
            if (string.IsNullOrWhiteSpace(t.Name) || t.Name.Length > 64) throw AppException.Invalid("tile_name_invalid", $"tiles[{i}].name");
            if (!IsHttps(t.Url)) throw AppException.Invalid("url_must_be_https", $"tiles[{i}].url");
            if (t.IconUrl is not null && !IsHttps(t.IconUrl)) throw AppException.Invalid("url_must_be_https", $"tiles[{i}].iconUrl");
            if (t.Description is { Length: > 200 }) throw AppException.Invalid("too_long", $"tiles[{i}].description");
        }
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        if (r.Tiles is not null)
        {
            prefs.LauncherTiles = r.Tiles.Select(t => new LauncherTile { Name = t.Name.Trim(), Url = t.Url.Trim(), Description = t.Description?.Trim(), IconUrl = t.IconUrl?.Trim() }).ToList();
        }
        if (r.ConcealNames is { } conceal) prefs.ReportPrivacy = new ReportPrivacy { ConcealNames = conceal };
        await db.SaveChangesAsync(ct);
        if (r.Tiles is not null)
        {
            await recorder.RecordAsync("org.tiles.update", "org", admin.TenantId, null, true,
                details: new Dictionary<string, string> { ["count"] = r.Tiles.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct: ct);
        }
        if (r.ConcealNames is { } c)
        {
            await recorder.RecordAsync("org.reportPrivacy.update", "org", admin.TenantId, null, true,
                details: new Dictionary<string, string> { ["concealNames"] = c ? "true" : "false" }, ct: ct);
        }
        return await mediator.Send(new GetOrgProfile(), ct);
    }

    private static bool IsHttps(string url) =>
        url.Length <= 2048 && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);
}
