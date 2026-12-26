using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Apps;

/// <summary>
/// Integrated apps (A-066): the software of the organization that signs in with BlueID — SAML apps BlueID is the IdP of, and OIDC apps —
/// who may use them and whether only assigned people may (contract 4.5). BlueID keeps the apps; BlueAdmin reads and changes them.
/// </summary>
public sealed record IntegratedAppsDto(SourceDto<EnterpriseApps> Apps, bool CanEdit);

public sealed record GetIntegratedApps : IRequest<IntegratedAppsDto>;

public sealed class GetIntegratedAppsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetIntegratedApps, IntegratedAppsDto>
{
    public async Task<IntegratedAppsDto> Handle(GetIntegratedApps r, CancellationToken ct) =>
        new(blueIdAdmin.AdminApiEnabled
                ? SourceDto.From(Systems.BlueId, await blueIdAdmin.ListEnterpriseAppsAsync(ct))
                : SourceDto.Awaiting<EnterpriseApps>(Systems.BlueId, "B-02"),
            admin.Has(Permission.AppsWrite));
}

public static class SamlAppRules
{
    public const int MaxName = 100;
    public static readonly string[] EncryptionMethods = ["aes256-gcm", "aes256-cbc"];

    /// <summary>What the admin must give: a name, and either the SP's metadata or its entity ID and ACS (contract 1.21: sent fields win).</summary>
    public static SamlAppChange Clean(SamlAppChange? c, bool creating)
    {
        if (c is null || string.IsNullOrWhiteSpace(c.Name) || c.Name.Trim().Length > MaxName) throw AppException.Invalid("field_invalid", "name");
        var metadata = string.IsNullOrWhiteSpace(c.MetadataXml) ? null : c.MetadataXml;
        var entityId = Blank(c.EntityId);
        var acs = Blank(c.AcsUrl);
        if (creating && metadata is null && (entityId is null || acs is null)) throw AppException.Invalid("field_required", entityId is null ? "entityId" : "acsUrl");
        if (acs is not null && !IsHttps(acs)) throw AppException.Invalid("field_invalid", "acsUrl");
        // For an existing app null keeps the single logout URL and "" removes it (contract 4.5); a new app has none to remove.
        var slo = c.SloUrl is null || (creating && string.IsNullOrWhiteSpace(c.SloUrl)) ? null : c.SloUrl.Trim();
        if (!string.IsNullOrEmpty(slo) && !IsHttps(slo)) throw AppException.Invalid("field_invalid", "sloUrl");
        if (c.EncryptionMethod is not null && !EncryptionMethods.Contains(c.EncryptionMethod, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "encryptionMethod");
        var attributes = (c.Attributes ?? []).Where(a => !string.IsNullOrWhiteSpace(a.Name)).Select(a => new SamlAttribute(a.Name.Trim(), a.Value?.Trim() ?? "")).ToList();
        return c with { Name = c.Name.Trim(), EntityId = entityId, AcsUrl = acs, MetadataXml = metadata, SloUrl = slo, Attributes = attributes };
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static bool IsHttps(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps;
}

public sealed record SaveSamlApp(string? Id, SamlAppChange? App) : IRequest<SamlApp>;

public sealed class SaveSamlAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SaveSamlApp, SamlApp>
{
    public async Task<SamlApp> Handle(SaveSamlApp r, CancellationToken ct) =>
        (await blueIdAdmin.SaveSamlAppAsync(r.Id, SamlAppRules.Clean(r.App, r.Id is null), ct)).OrThrow();
}

public sealed record DeleteSamlApp(string Id, string? Name) : IRequest<bool>;

public sealed class DeleteSamlAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DeleteSamlApp, bool>
{
    public async Task<bool> Handle(DeleteSamlApp r, CancellationToken ct) => (await blueIdAdmin.DeleteSamlAppAsync(r.Id, r.Name, ct)).OrThrow();
}

public sealed record SetOidcAssignmentRequired(string Id, bool Required, string? Name) : IRequest<bool>;

public sealed class SetOidcAssignmentRequiredHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetOidcAssignmentRequired, bool>
{
    public async Task<bool> Handle(SetOidcAssignmentRequired r, CancellationToken ct) =>
        (await blueIdAdmin.SetOidcAssignmentRequiredAsync(r.Id, r.Required, r.Name, ct)).OrThrow();
}

public sealed record ListAppAssignments(string AppId) : IRequest<SourceDto<IReadOnlyList<AppAssignment>>>;

public sealed class ListAppAssignmentsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<ListAppAssignments, SourceDto<IReadOnlyList<AppAssignment>>>
{
    public async Task<SourceDto<IReadOnlyList<AppAssignment>>> Handle(ListAppAssignments r, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, await blueIdAdmin.ListAppAssignmentsAsync(r.AppId, ct));
}

/// <summary>Assigns a user or a group (exactly one).</summary>
public sealed record AssignApp(string AppId, string? UserId, string? GroupId, string? Name) : IRequest<AppAssignment>;

public sealed class AssignAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<AssignApp, AppAssignment>
{
    public async Task<AppAssignment> Handle(AssignApp r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.UserId) == string.IsNullOrWhiteSpace(r.GroupId)) throw AppException.Invalid("field_invalid", "userId");
        return (await blueIdAdmin.AssignAppAsync(r.AppId, Blank(r.UserId), Blank(r.GroupId), r.Name, ct)).OrThrow();
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}

public sealed record UnassignApp(string AssignmentId, string? Name) : IRequest<bool>;

public sealed class UnassignAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<UnassignApp, bool>
{
    public async Task<bool> Handle(UnassignApp r, CancellationToken ct) => (await blueIdAdmin.UnassignAppAsync(r.AssignmentId, r.Name, ct)).OrThrow();
}

/// <summary>
/// SCIM push to an app (contract 4.4/4.5): https target, token write-only — null keeps the stored one (BlueID requires one for a new URL:
/// <c>outbound_token_required_for_new_url</c>).
/// </summary>
public sealed record SetAppProvisioning(string AppId, string? TargetUrl, string? Token, bool Enabled, string? Name) : IRequest<bool>;

public sealed class SetAppProvisioningHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetAppProvisioning, bool>
{
    public async Task<bool> Handle(SetAppProvisioning r, CancellationToken ct)
    {
        var url = r.TargetUrl?.Trim();
        if (string.IsNullOrEmpty(url) || url.Length > 2048 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)
        {
            throw AppException.Invalid("field_invalid", "targetUrl");
        }
        var token = string.IsNullOrWhiteSpace(r.Token) ? null : r.Token.Trim();
        if (token is { Length: > 4096 }) throw AppException.Invalid("field_invalid", "token");
        return (await blueIdAdmin.SetAppProvisioningAsync(r.AppId, url, token, r.Enabled, r.Name, ct)).OrThrow();
    }
}

public sealed record RemoveAppProvisioning(string AppId, string? Name) : IRequest<bool>;

public sealed class RemoveAppProvisioningHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RemoveAppProvisioning, bool>
{
    public async Task<bool> Handle(RemoveAppProvisioning r, CancellationToken ct) => (await blueIdAdmin.RemoveAppProvisioningAsync(r.AppId, r.Name, ct)).OrThrow();
}

public sealed record RotateSamlCertificate : IRequest<bool>;

public sealed class RotateSamlCertificateHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RotateSamlCertificate, bool>
{
    public async Task<bool> Handle(RotateSamlCertificate r, CancellationToken ct) => (await blueIdAdmin.RotateSamlCertificateAsync(ct)).OrThrow();
}

/// <summary>Permissions granted to apps and the other publishers' apps the organization added (contract 1.18).</summary>
public sealed record AppPermissionsDto(SourceDto<IReadOnlyList<AppConsent>> Consents, SourceDto<IReadOnlyList<ExternalApp>> External, bool CanEdit);

public sealed record GetAppPermissions : IRequest<AppPermissionsDto>;

public sealed class GetAppPermissionsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetAppPermissions, AppPermissionsDto>
{
    public async Task<AppPermissionsDto> Handle(GetAppPermissions r, CancellationToken ct)
    {
        var consents = blueIdAdmin.ListConsentsAsync(ct);
        var external = blueIdAdmin.ListExternalAppsAsync(ct);
        return new AppPermissionsDto(SourceDto.From(Systems.BlueId, await consents), SourceDto.From(Systems.BlueId, await external), admin.Has(Permission.AppsWrite));
    }
}

/// <summary>Admin consent: scopes are OAuth scope names (no spaces), 1–50 of them.</summary>
public sealed record GrantAppConsent(string? ApplicationId, IReadOnlyList<string>? Scopes, string? Name) : IRequest<AppConsent>;

public sealed class GrantAppConsentHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GrantAppConsent, AppConsent>
{
    public async Task<AppConsent> Handle(GrantAppConsent r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.ApplicationId, out _)) throw AppException.Invalid("field_invalid", "applicationId");
        var scopes = (r.Scopes ?? []).Select(s => s?.Trim() ?? "").Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        if (scopes.Count is 0 or > 50 || scopes.Any(s => s.Length > 200 || s.Any(char.IsWhiteSpace))) throw AppException.Invalid("field_invalid", "scopes");
        return (await blueIdAdmin.GrantConsentAsync(r.ApplicationId!, scopes, r.Name, ct)).OrThrow();
    }
}

public sealed record RevokeAppConsent(string Id, string? Name) : IRequest<bool>;

public sealed class RevokeAppConsentHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RevokeAppConsent, bool>
{
    public async Task<bool> Handle(RevokeAppConsent r, CancellationToken ct) => (await blueIdAdmin.RevokeConsentAsync(r.Id, r.Name, ct)).OrThrow();
}

/// <summary>The platform's app catalog (A-066 "Get apps", contract 1.35, B-30).</summary>
public static class CatalogRules
{
    public static readonly string[] Categories = ["PRODUCTIVITY", "COMMUNICATION", "FINANCE", "HR", "SALES", "IT", "SECURITY", "EDUCATION", "OTHER"];
}

public sealed record AppCatalogDto(SourceDto<Page<CatalogApp>> Apps, bool CanEdit);

public sealed record ListAppCatalog(string? Search, string? Category, string? Cursor) : IRequest<AppCatalogDto>;

public sealed class ListAppCatalogHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<ListAppCatalog, AppCatalogDto>
{
    public async Task<AppCatalogDto> Handle(ListAppCatalog r, CancellationToken ct)
    {
        var search = string.IsNullOrWhiteSpace(r.Search) ? null : r.Search.Trim();
        if (search is { Length: > 100 }) throw AppException.Invalid("field_too_long", "search");
        if (r.Category is not null && !CatalogRules.Categories.Contains(r.Category, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "category");
        if (r.Cursor is { Length: > 500 }) throw AppException.Invalid("field_invalid", "cursor");
        return new(SourceDto.From(Systems.BlueId, await blueIdAdmin.ListCatalogAsync(search, r.Category, r.Cursor, ct)), admin.Has(Permission.AppsWrite));
    }
}

/// <summary>The catalog listing of one of the organization's own apps (B-30).</summary>
public sealed record GetAppListing(string AppId) : IRequest<SourceDto<AppListing>>;

public sealed class GetAppListingHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetAppListing, SourceDto<AppListing>>
{
    public async Task<SourceDto<AppListing>> Handle(GetAppListing r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.AppId, out _)) throw AppException.Invalid("field_invalid", "appId");
        return SourceDto.From(Systems.BlueId, await blueIdAdmin.GetAppListingAsync(r.AppId, ct));
    }
}

/// <summary>Lists (or withdraws) an app in the catalog: description, category and website are required to list (contract 1.35); URLs are absolute https.</summary>
public sealed record SaveAppListing(string AppId, AppListingChange? Change, string? Name) : IRequest<AppListing>;

public sealed class SaveAppListingHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SaveAppListing, AppListing>
{
    public async Task<AppListing> Handle(SaveAppListing r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.AppId, out _)) throw AppException.Invalid("field_invalid", "appId");
        var c = r.Change ?? throw AppException.Invalid("field_invalid", "listed");
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
        var change = new AppListingChange(c.Listed, Clean(c.Description), Clean(c.Category), Clean(c.HomepageUrl), Clean(c.PrivacyUrl), Clean(c.TermsUrl));
        if (change.Description is { Length: > 1000 }) throw AppException.Invalid("field_too_long", "description");
        if (change.Category is not null && !CatalogRules.Categories.Contains(change.Category, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "category");
        foreach (var (field, url) in new[] { ("homepageUrl", change.HomepageUrl), ("privacyUrl", change.PrivacyUrl), ("termsUrl", change.TermsUrl) })
        {
            if (url is not null && (url.Length > 2000 || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps)) throw AppException.Invalid("field_invalid", field);
        }
        if (change.Listed)
        {
            if (change.Description is null) throw AppException.Invalid("field_required", "description");
            if (change.Category is null) throw AppException.Invalid("field_required", "category");
            if (change.HomepageUrl is null) throw AppException.Invalid("field_required", "homepageUrl");
        }
        var name = r.Name is { Length: > 200 } ? r.Name[..200] : r.Name;
        return (await blueIdAdmin.PutAppListingAsync(r.AppId, change, name, ct)).OrThrow();
    }
}

/// <summary>Apps blocked for the whole organization (A-066 "Blocked apps", contract 1.34, B-29).</summary>
public sealed record BlockedAppsDto(SourceDto<IReadOnlyList<BlockedApp>> Apps, bool CanEdit);

public sealed record ListBlockedApps : IRequest<BlockedAppsDto>;

public sealed class ListBlockedAppsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<ListBlockedApps, BlockedAppsDto>
{
    public async Task<BlockedAppsDto> Handle(ListBlockedApps r, CancellationToken ct) =>
        new(SourceDto.From(Systems.BlueId, await blueIdAdmin.ListBlockedAppsAsync(ct)), admin.Has(Permission.AppsWrite));
}

/// <summary>Block (reason up to 500 characters) or unblock an app by its BlueID application id.</summary>
public sealed record SetAppBlocked(string? ApplicationId, bool Blocked, string? Reason, string? Name) : IRequest<BlockedApp?>;

public sealed class SetAppBlockedHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetAppBlocked, BlockedApp?>
{
    public async Task<BlockedApp?> Handle(SetAppBlocked r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.ApplicationId, out _)) throw AppException.Invalid("field_invalid", "applicationId");
        var reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim();
        if (reason is { Length: > 500 }) throw AppException.Invalid("field_too_long", "reason");
        var name = r.Name is { Length: > 200 } ? r.Name[..200] : r.Name;
        if (!r.Blocked)
        {
            (await blueIdAdmin.UnblockAppAsync(r.ApplicationId!, name, ct)).OrThrow();
            return null;
        }
        return (await blueIdAdmin.BlockAppAsync(r.ApplicationId!, reason, name, ct)).OrThrow();
    }
}

/// <summary>Admin consent requests (A-066 "Requested apps", contract 1.33, B-28).</summary>
public sealed record ConsentRequestsDto(SourceDto<IReadOnlyList<ConsentRequest>> Requests, bool CanEdit);

public sealed record ListConsentRequests(string? Status) : IRequest<ConsentRequestsDto>;

public sealed class ListConsentRequestsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<ListConsentRequests, ConsentRequestsDto>
{
    public static readonly string[] Statuses = ["PENDING", "APPROVED", "DENIED"];

    public async Task<ConsentRequestsDto> Handle(ListConsentRequests r, CancellationToken ct)
    {
        var status = string.IsNullOrWhiteSpace(r.Status) ? null : r.Status.Trim().ToUpperInvariant();
        if (status is not null && !Statuses.Contains(status, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "status");
        return new ConsentRequestsDto(SourceDto.From(Systems.BlueId, await blueIdAdmin.ListConsentRequestsAsync(status, ct)), admin.Has(Permission.AppsWrite));
    }
}

/// <summary>Approve (organization-wide consent) or deny (every pending request for the app; reason up to 500 characters).</summary>
public sealed record DecideConsentRequest(string Id, bool Approve, string? Reason, string? Application) : IRequest<ConsentRequest>;

public sealed class DecideConsentRequestHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DecideConsentRequest, ConsentRequest>
{
    public async Task<ConsentRequest> Handle(DecideConsentRequest r, CancellationToken ct)
    {
        if (!Guid.TryParse(r.Id, out _)) throw AppException.Invalid("field_invalid", "id");
        var reason = string.IsNullOrWhiteSpace(r.Reason) ? null : r.Reason.Trim();
        if (reason is { Length: > 500 }) throw AppException.Invalid("field_too_long", "reason");
        var application = r.Application is { Length: > 200 } ? r.Application[..200] : r.Application;
        return (r.Approve
            ? await blueIdAdmin.ApproveConsentRequestAsync(r.Id, application, ct)
            : await blueIdAdmin.DenyConsentRequestAsync(r.Id, reason, application, ct)).OrThrow();
    }
}

public sealed record AddExternalApp(string? ClientId) : IRequest<ExternalApp>;

public sealed class AddExternalAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<AddExternalApp, ExternalApp>
{
    public async Task<ExternalApp> Handle(AddExternalApp r, CancellationToken ct)
    {
        var clientId = r.ClientId?.Trim();
        if (string.IsNullOrEmpty(clientId) || clientId.Length > 200) throw AppException.Invalid("field_invalid", "clientId");
        return (await blueIdAdmin.AddExternalAppAsync(clientId, ct)).OrThrow();
    }
}

public sealed record RemoveExternalApp(string ApplicationId, string? Name) : IRequest<bool>;

public sealed class RemoveExternalAppHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RemoveExternalApp, bool>
{
    public async Task<bool> Handle(RemoveExternalApp r, CancellationToken ct) => (await blueIdAdmin.RemoveExternalAppAsync(r.ApplicationId, r.Name, ct)).OrThrow();
}
