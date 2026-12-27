using System.Text.Json;
using System.Text.Json.Serialization;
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
    SourceDto<JsonElement> PasswordPolicy,
    SourceDto<JsonElement> DefaultMfa,
    SourceDto<JsonElement> SelfServiceReset,
    IReadOnlyList<ProductSecurityDto> Products,
    SourceDto<JsonElement> GuestInvitations,
    bool CanEdit,
    SourceDto<JsonElement>? ProfileFields = null,
    SourceDto<JsonElement>? ProfileCard = null,
    SourceDto<JsonElement>? CollaborationGroups = null);

/// <summary>BlueID's tenant policies (contract 1.23, B-03) and the fields BlueAdmin lets an admin change in each.</summary>
public static class BlueIdPolicies
{
    public static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Fields = new Dictionary<string, IReadOnlySet<string>>(StringComparer.Ordinal)
    {
        ["password"] = new HashSet<string>(StringComparer.Ordinal) { "minLength", "requireClasses", "blocklistEnabled", "maxAgeDays", "history" },
        ["mfa"] = new HashSet<string>(StringComparer.Ordinal) { "required", "emailOtpAllowed", "rememberDeviceDays", "passkeyAttestation", "appPasswordsAllowed", "allowedAaguids" },
        ["tokens"] = new HashSet<string>(StringComparer.Ordinal) { "accessTokenMinutes", "refreshTokenDays" },
        // Contract 1.25 (B-20): who may reset their own password and how they prove it.
        ["self-service-reset"] = new HashSet<string>(StringComparer.Ordinal) { "enabled", "appliesTo", "groupIds", "emailMethods", "secondFactor" },
        // Contract 1.26: who may invite guests and to which domains (A-064).
        ["guest-invitations"] = new HashSet<string>(StringComparer.Ordinal) { "whoMayInvite", "ownersMayInvite", "domainMode", "domains" },
        // Contract 1.30 (B-24): pronouns and name pronunciation on profiles. Turning one off erases the stored values (D69).
        ["profile-fields"] = new HashSet<string>(StringComparer.Ordinal) { "pronouns", "namePronunciation" },
        // Contract 1.52 (B-44): what a person's card shows in the Blue apps, in order; null is BlueID's usual list.
        ["profile-card"] = new HashSet<string>(StringComparer.Ordinal) { "fields" },
        // Contract 1.83 (B-60): who gets new features of the Blue apps early.
        ["release-track"] = new HashSet<string>(StringComparer.Ordinal) { "track", "groupIds" },
        // Contract 1.89 (B-61): whether guests reach what is in the collaboration groups they belong to.
        ["collaboration-groups"] = new HashSet<string>(StringComparer.Ordinal) { "guestsMayAccess" },
    };
}

/// <summary>Change some fields of one BlueID policy: the rest are sent as BlueID has them (PUT takes the whole policy).</summary>
public sealed record SetBlueIdPolicy(string Kind, IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<JsonElement>;

public sealed class SetBlueIdPolicyHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, Health.IAppSettings settings) : IRequestHandler<SetBlueIdPolicy, JsonElement>
{
    public async Task<JsonElement> Handle(SetBlueIdPolicy r, CancellationToken ct)
    {
        if (!BlueIdPolicies.Fields.TryGetValue(r.Kind, out var fields)) throw AppException.NotFound("policy_not_found");
        if (r.Values is null || r.Values.Count == 0) throw AppException.Invalid("no_changes", null);
        if (r.Values.Keys.FirstOrDefault(k => !fields.Contains(k)) is { } unknown) throw AppException.Invalid("field_unknown", unknown);
        // Weakening sign-in for everyone is a sensitive change: a recent sign-in is required, as for roles.
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        var current = (await blueIdAdmin.GetPolicyAsync(r.Kind, ct)).OrThrow();
        var policy = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (current.ValueKind == JsonValueKind.Object)
        {
            foreach (var p in current.EnumerateObject().Where(p => fields.Contains(p.Name))) policy[p.Name] = p.Value.Clone();
        }
        foreach (var (k, v) in r.Values) policy[k] = v;
        var changed = r.Values.Where(v => current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(v.Key, out var old) || old.GetRawText() != v.Value.GetRawText())
            .Select(v => v.Key).ToList();
        if (changed.Count == 0) return current;
        return (await blueIdAdmin.PutPolicyAsync(r.Kind, policy, changed, ct)).OrThrow();
    }
}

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
        async Task<SourceDto<JsonElement>> Policy(string kind) => blueIdAdmin.AdminApiEnabled
            ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetPolicyAsync(kind, ct))
            : SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-02");
        var token = await Policy("tokens");
        var password = await Policy("password");
        var mfa = await Policy("mfa");
        var selfServiceReset = await Policy("self-service-reset");
        var guestInvitations = await Policy("guest-invitations");
        var profileFields = await Policy("profile-fields");
        var profileCard = await Policy("profile-card");
        // A BlueID before contract 1.52 does not have it.
        if (profileCard.State is nameof(SourceState.NotFound) or nameof(SourceState.Unsupported)) profileCard = SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-44");
        var collaborationGroups = await Policy("collaboration-groups");
        // A BlueID before contract 1.89 does not have it.
        if (collaborationGroups.State is nameof(SourceState.NotFound) or nameof(SourceState.Unsupported)) collaborationGroups = SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-61");
        var perProduct = await Task.WhenAll(products.Products.Select(async p =>
        {
            var doc = await products.GetSettingsAsync(p.Key, ct);
            return new ProductSecurityDto(p.Key, p.Name, p.AdminCenterUrl,
                SourceDto.From(p.Key, doc.Map(d => SecuritySettings.Only(d, "security")), p.AdminCenterUrl),
                admin.Has(Permission.SecuritySettingsWrite) || admin.Has(ProductAccess.For(p.Key)));
        }));
        return new SecuritySettingsDto(token, password, mfa, selfServiceReset,
            perProduct.Where(x => x.Settings.State != "Ok" || (x.Settings.Value.TryGetProperty("fields", out var f) && f.GetArrayLength() > 0)).ToList(),
            guestInvitations,
            admin.Has(Permission.SecuritySettingsWrite),
            profileFields,
            profileCard,
            collaborationGroups);
    }
}

// ---------- organization profile (spec 6.7) ----------

public sealed record TileDto(Guid Id, string Name, string Url, string? Description, string? IconUrl);

public sealed record OrgProfileDto(
    SourceDto<DirectoryTenant> Tenant,
    SourceDto<TenantSettings> Settings,
    SourceDto<TenantBranding> BrandingValue,
    Capability EditTenant,
    Capability Branding,
    IReadOnlyList<TileDto> Tiles,
    bool ConcealNames,
    bool CanEdit,
    bool AdoptionScore = true,
    string? TilesVersion = null,
    SourceDto<JsonElement>? ReleaseTrack = null,
    bool CanEditReleaseTrack = false);

public sealed record GetOrgProfile : IRequest<OrgProfileDto>;

public sealed class GetOrgProfileHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetOrgProfile, OrgProfileDto>
{
    public async Task<OrgProfileDto> Handle(GetOrgProfile request, CancellationToken ct)
    {
        var tenant = await directory.GetTenantAsync(ct);
        var api = blueIdAdmin.AdminApiEnabled;
        var settings = api ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetTenantSettingsAsync(ct)) : SourceDto.Awaiting<TenantSettings>(Systems.BlueId, "B-02");
        var branding = api ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetBrandingAsync(ct)) : SourceDto.Awaiting<TenantBranding>(Systems.BlueId, "B-02");
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct) ?? new OrgPrefs();
        var track = api ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetPolicyAsync("release-track", ct)) : SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-02");
        // A BlueID before contract 1.83 does not have it.
        if (track.State is nameof(SourceState.NotFound) or nameof(SourceState.Unsupported)) track = SourceDto.Awaiting<JsonElement>(Systems.BlueId, "B-60");
        // Name, address, contact and branding are BlueID's, through /admin/v1 (contract 1.23, B-03).
        var edit = api ? new Capability(admin.Has(Permission.OrgProfileWrite), null) : new Capability(false, "B-02");
        return new OrgProfileDto(SourceDto.From(Systems.BlueId, tenant), settings, branding, edit, edit,
            prefs.LauncherTiles.Select(t => new TileDto(t.Id, t.Name, t.Url, t.Description, t.IconUrl)).ToList(),
            prefs.ReportPrivacy.ConcealNames,
            admin.Has(Permission.OrgProfileWrite),
            prefs.ReportPrivacy.AdoptionScore, Versions.Of(prefs.LauncherTiles), track,
            api && admin.Has(Permission.SecuritySettingsWrite));
    }
}

/// <summary>Change the organization's name, defaults, address or technical contact in BlueID.</summary>
public sealed record UpdateOrgSettings(string? Name, string? DefaultLocale, string? DefaultTimeZone, bool? UsersMayConsent, TenantProfile? Profile) : IRequest<OrgProfileDto>;

public sealed class UpdateOrgSettingsHandler(IBlueIdAdmin blueIdAdmin, ISender mediator) : IRequestHandler<UpdateOrgSettings, OrgProfileDto>
{
    public static readonly IReadOnlySet<string> Locales = new HashSet<string>(StringComparer.Ordinal) { "vi", "en" };

    public async Task<OrgProfileDto> Handle(UpdateOrgSettings r, CancellationToken ct)
    {
        var current = (await blueIdAdmin.GetTenantSettingsAsync(ct)).OrThrow();
        var name = r.Name?.Trim();
        if (name is not null && (name.Length is 0 or > 128)) throw AppException.Invalid("name_invalid", "name");
        if (r.DefaultLocale is not null && !Locales.Contains(r.DefaultLocale)) throw AppException.Invalid("locale_invalid", "defaultLocale");
        if (r.DefaultTimeZone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(r.DefaultTimeZone, out _)) throw AppException.Invalid("time_zone_invalid", "defaultTimeZone");
        var profile = r.Profile is null ? null : Merge(r.Profile, current.Profile ?? new TenantProfile());
        if (profile?.TechnicalContactEmail is { } email && !System.Net.Mail.MailAddress.TryCreate(email, out _)) throw AppException.Invalid("email_invalid", "profile.technicalContactEmail");
        if (profile?.Helpdesk?.Email is { } hdEmail && !System.Net.Mail.MailAddress.TryCreate(hdEmail, out _)) throw AppException.Invalid("email_invalid", "profile.helpdesk.email");
        if (profile?.Helpdesk?.Url is { } hdUrl && !(Uri.TryCreate(hdUrl, UriKind.Absolute, out var hu) && hu.Scheme == Uri.UriSchemeHttps)) throw AppException.Invalid("profile_url_invalid", "profile.helpdesk.url");
        var change = new TenantChange(
            name == current.Name ? null : name,
            r.DefaultLocale == current.DefaultLocale ? null : r.DefaultLocale,
            r.DefaultTimeZone == current.DefaultTimeZone ? null : r.DefaultTimeZone,
            r.UsersMayConsent == current.UsersMayConsent ? null : r.UsersMayConsent,
            profile is null || profile == (current.Profile ?? new TenantProfile()) ? null : profile);
        var changed = new[] { ("name", (object?)change.Name), ("defaultLocale", change.DefaultLocale), ("defaultTimeZone", change.DefaultTimeZone), ("usersMayConsent", change.UsersMayConsent), ("profile", change.Profile) }
            .Where(x => x.Item2 is not null).Select(x => x.Item1).ToList();
        if (changed.Count > 0) (await blueIdAdmin.UpdateTenantSettingsAsync(change, changed, ct)).OrThrow();
        return await mediator.Send(new GetOrgProfile(), ct);
    }

    /// <summary>BlueID replaces the whole profile: a field not sent keeps its value, an empty one is cleared.</summary>
    private static TenantProfile Merge(TenantProfile p, TenantProfile current)
    {
        static string? C(string? s, string? old, int max, string field) =>
            s is null ? old : string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length <= max ? s.Trim() : throw AppException.Invalid("too_long", "profile." + field);
        return new TenantProfile
        {
            Street = C(p.Street, current.Street, 200, "street"), City = C(p.City, current.City, 100, "city"), Region = C(p.Region, current.Region, 100, "region"),
            PostalCode = C(p.PostalCode, current.PostalCode, 20, "postalCode"), Country = C(p.Country, current.Country, 2, "country")?.ToUpperInvariant(),
            Phone = C(p.Phone, current.Phone, 32, "phone"),
            TechnicalContactName = C(p.TechnicalContactName, current.TechnicalContactName, 128, "technicalContactName"),
            TechnicalContactEmail = C(p.TechnicalContactEmail, current.TechnicalContactEmail, 254, "technicalContactEmail"),
            Helpdesk = Helpdesk(p.Helpdesk, current.Helpdesk),
        };

        // Not sent: keep. Every field emptied: clear (sent as {}), or nothing to do when there was none.
        static TenantHelpdesk? Helpdesk(TenantHelpdesk? h, TenantHelpdesk? old)
        {
            if (h is null) return old;
            var merged = new TenantHelpdesk
            {
                Title = C(h.Title, old?.Title, 100, "helpdesk.title"), Phone = C(h.Phone, old?.Phone, 32, "helpdesk.phone"),
                Email = C(h.Email, old?.Email, 254, "helpdesk.email"), Url = C(h.Url, old?.Url, 2048, "helpdesk.url"),
            };
            return merged.IsEmpty && old is null ? null : merged;
        }
    }
}

/// <summary>BlueID's sign-in page look: name, accent colour, message, terms and privacy links.</summary>
public sealed record UpdateBranding(string? DisplayName, string? AccentColor, string? SignInMessage, string? TermsUrl, string? PrivacyUrl) : IRequest<OrgProfileDto>;

public sealed class UpdateBrandingHandler(IBlueIdAdmin blueIdAdmin, ISender mediator) : IRequestHandler<UpdateBranding, OrgProfileDto>
{
    public async Task<OrgProfileDto> Handle(UpdateBranding r, CancellationToken ct)
    {
        static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var color = N(r.AccentColor);
        if (color is not null && !System.Text.RegularExpressions.Regex.IsMatch(color, "^#[0-9A-Fa-f]{6}$", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(1)))
            throw AppException.Invalid("color_invalid", "accentColor");
        if (N(r.DisplayName) is { Length: > 128 }) throw AppException.Invalid("too_long", "displayName");
        if (N(r.SignInMessage) is { Length: > 500 }) throw AppException.Invalid("too_long", "signInMessage");
        foreach (var (url, field) in new[] { (N(r.TermsUrl), "termsUrl"), (N(r.PrivacyUrl), "privacyUrl") })
        {
            if (url is not null && !(Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && url.Length <= 2048)) throw AppException.Invalid("url_must_be_https", field);
        }
        (await blueIdAdmin.SetBrandingAsync(new BrandingChange(N(r.DisplayName), color?.ToLowerInvariant(), N(r.SignInMessage), N(r.TermsUrl), N(r.PrivacyUrl)), ct)).OrThrow();
        return await mediator.Send(new GetOrgProfile(), ct);
    }
}

/// <summary>Logo (PNG) or sign-in background (PNG/JPEG) as base64; null removes it.</summary>
public sealed record SetBrandingImage(string Kind, string? Base64) : IRequest<OrgProfileDto>;

public sealed class SetBrandingImageHandler(IBlueIdAdmin blueIdAdmin, ISender mediator) : IRequestHandler<SetBrandingImage, OrgProfileDto>
{
    public async Task<OrgProfileDto> Handle(SetBrandingImage r, CancellationToken ct)
    {
        if (r.Kind is not ("logo" or "logo-dark" or "background")) throw AppException.NotFound("image_not_found");
        if (r.Base64 is not null) BrandingImages.Check(r.Base64, r.Kind);
        (await blueIdAdmin.SetBrandingImageAsync(r.Kind, r.Base64, ct)).OrThrow();
        return await mediator.Send(new GetOrgProfile(), ct);
    }
}

internal static class BrandingImages
{
    /// <summary>BlueID's limits (contract 8.7): a logo is a PNG of at most 256 KB; the background a PNG or JPEG of at most 1 MB.</summary>
    public static void Check(string base64, string kind)
    {
        var logo = kind != "background";
        var bytes = new byte[base64.Length];
        if (!Convert.TryFromBase64String(base64, bytes, out var n)) throw AppException.Invalid("image_invalid", "image");
        if (n > (logo ? 256 : 1024) * 1024) throw AppException.Invalid(logo ? "logo_too_large" : "image_too_large", "image");
        var png = n > 8 && bytes[0] == 0x89 && bytes[1] == 0x50 && bytes[2] == 0x4E && bytes[3] == 0x47;
        var jpeg = n > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;
        if (!(png || (!logo && jpeg))) throw AppException.Invalid(logo ? "logo_must_be_png" : "image_invalid", "image");
    }
}

public sealed record TileInput(string Name, string Url, string? Description, string? IconUrl);

/// <summary>Custom app-launcher tiles and report privacy — BlueAdmin's own data (spec 5), one audit row per change.</summary>
public sealed record UpdateOrgPrefs(IReadOnlyList<TileInput>? Tiles, bool? ConcealNames, bool? AdoptionScore = null, [property: JsonIgnore] string? IfMatch = null) : IRequest<OrgProfileDto>;

public sealed class UpdateOrgPrefsHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, ISender mediator) : IRequestHandler<UpdateOrgPrefs, OrgProfileDto>
{
    public const int MaxTiles = 24;

    public async Task<OrgProfileDto> Handle(UpdateOrgPrefs r, CancellationToken ct)
    {
        if (r.Tiles is null && r.ConcealNames is null && r.AdoptionScore is null) throw AppException.Invalid("no_changes", null);
        if (r.Tiles is { Count: > MaxTiles }) throw AppException.Invalid("too_many_tiles", "tiles");
        foreach (var (t, i) in (r.Tiles ?? []).Select((t, i) => (t, i)))
        {
            if (string.IsNullOrWhiteSpace(t.Name) || t.Name.Length > 64) throw AppException.Invalid("tile_name_invalid", $"tiles[{i}].name");
            if (!IsHttps(t.Url)) throw AppException.Invalid("url_must_be_https", $"tiles[{i}].url");
            if (t.IconUrl is not null && !IsHttps(t.IconUrl)) throw AppException.Invalid("url_must_be_https", $"tiles[{i}].iconUrl");
            if (t.Description is { Length: > 200 }) throw AppException.Invalid("too_long", $"tiles[{i}].description");
        }
        await db.ChangeOrgPrefsAsync(admin.TenantId, admin.Sub, prefs =>
        {
            if (r.Tiles is not null)
            {
                // The page sends every tile: over a list another admin saved meanwhile, theirs would be gone.
                Versions.Check(r.IfMatch, Versions.Of(prefs.LauncherTiles));
                prefs.LauncherTiles = r.Tiles.Select(t => new LauncherTile { Name = t.Name.Trim(), Url = t.Url.Trim(), Description = t.Description?.Trim(), IconUrl = t.IconUrl?.Trim() }).ToList();
            }
            if (r.ConcealNames is not null || r.AdoptionScore is not null)
            {
                prefs.ReportPrivacy = new ReportPrivacy
                {
                    ConcealNames = r.ConcealNames ?? prefs.ReportPrivacy.ConcealNames,
                    AdoptionScore = r.AdoptionScore ?? prefs.ReportPrivacy.AdoptionScore,
                };
            }
        }, ct);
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
        if (r.AdoptionScore is { } a)
        {
            await recorder.RecordAsync("org.adoptionScore.update", "org", admin.TenantId, null, true,
                details: new Dictionary<string, string> { ["enabled"] = a ? "true" : "false" }, ct: ct);
        }
        return await mediator.Send(new GetOrgProfile(), ct);
    }

    private static bool IsHttps(string url) =>
        url.Length <= 2048 && Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && !string.IsNullOrEmpty(u.Host);
}

// ---------- custom tiles in every product's app launcher (A-062/A-068, BlueID contract 1.38, B-31) ----------

public sealed record LauncherTilesDto(IReadOnlyList<TileDto> Items);

/// <summary>The custom tiles of <paramref name="TenantId"/> — the organisation of a verified <c>launcher.read</c> token, not of an admin.</summary>
public sealed record GetLauncherTiles(string TenantId) : IRequest<LauncherTilesDto>;

public sealed class GetLauncherTilesHandler(IBlueAdminDb db) : IRequestHandler<GetLauncherTiles, LauncherTilesDto>
{
    public async Task<LauncherTilesDto> Handle(GetLauncherTiles r, CancellationToken ct)
    {
        var tiles = await db.OrgPrefs.AsNoTracking().Where(o => o.TenantId == r.TenantId).Select(o => o.LauncherTiles).FirstOrDefaultAsync(ct) ?? [];
        return new LauncherTilesDto(tiles.Select(t => new TileDto(t.Id, t.Name, t.Url, t.Description, t.IconUrl)).ToList());
    }
}
