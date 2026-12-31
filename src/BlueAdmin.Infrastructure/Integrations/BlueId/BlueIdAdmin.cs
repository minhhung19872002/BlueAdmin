using System.Globalization;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.BlueId;

/// <summary>Documented parts of BlueID /admin/v1 (see <see cref="IBlueIdAdmin"/>). Needs the delegated admin scope (request B-02).</summary>
public sealed class BlueIdAdmin(IDownstream downstream, IOptions<BlueAdminOptions> options) : IBlueIdAdmin
{
    private const string Base = "/admin/v1";

    public bool AdminApiEnabled => !string.IsNullOrWhiteSpace(options.Value.BlueId.AdminScope);

    private async Task<SourceResult<DownstreamResponse>> Send(HttpMethod method, string path, object? body, AuditInfo? audit, CancellationToken ct, string? ifMatch = null, TimeSpan? timeout = null)
    {
        if (!AdminApiEnabled) return SourceResult<DownstreamResponse>.Fail(SourceState.AwaitingBlueId, "B-02");
        return await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.BlueId, Method = method, Path = Base + path, Body = body, Audit = audit,
            Scope = options.Value.BlueId.AdminScope, IfMatch = ifMatch, Timeout = timeout,
        }, ct);
    }

    private static SourceResult<GroupPolicyDoc> PolicyDoc(SourceResult<DownstreamResponse> r) =>
        r.IsOk ? r.As<GroupPolicy>().Map(p => new GroupPolicyDoc(p, r.Value!.ETag)) : r.As<GroupPolicyDoc>();

    public async Task<SourceResult<GroupPolicyDoc>> GetGroupPolicyAsync(CancellationToken ct) =>
        PolicyDoc(await Send(HttpMethod.Get, "/policies/groups", null, null, ct));

    public async Task<SourceResult<GroupPolicyDoc>> PutGroupPolicyAsync(GroupPolicy policy, string? ifMatch, IReadOnlyCollection<string> changed, CancellationToken ct) =>
        PolicyDoc(await Send(HttpMethod.Put, "/policies/groups", new
        {
            naming = new { prefix = policy.Naming.Prefix ?? "", suffix = policy.Naming.Suffix ?? "", blockedWords = policy.Naming.BlockedWords ?? [] },
            expiration = new { enabled = policy.Expiration.Enabled, days = policy.Expiration.Days, appliesTo = policy.Expiration.AppliesTo, groupIds = policy.Expiration.GroupIds ?? [] },
        }, new AuditInfo("policy.groups.update", "setting", "groups", null, new Dictionary<string, string> { ["fields"] = string.Join(",", changed) }), ct, ifMatch));

    public async Task<SourceResult<FederationSetup>> GetFederationAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/federation", null, null, ct)).As<FederationSetup>();

    public async Task<SourceResult<ProvisioningSetup>> GetProvisioningAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/provisioning", null, null, ct)).As<ProvisioningSetup>();

    public async Task<SourceResult<CrossTenantPolicy>> GetCrossTenantAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/policies/cross-tenant", null, null, ct)).As<CrossTenantPolicy>();

    public async Task<SourceResult<CrossTenantPolicy>> PutCrossTenantAsync(CrossTenantChange change, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/policies/cross-tenant", change,
            new AuditInfo("policy.cross-tenant.update", "setting", change.PartnerTenantId ?? change.PartnerDomain ?? "default", change.PartnerDomain), ct)).As<CrossTenantPolicy>();

    public async Task<SourceResult<CrossTenantPolicy>> DeleteCrossTenantPartnerAsync(string partnerTenantId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/policies/cross-tenant/partners/" + Q(partnerTenantId), null,
            new AuditInfo("policy.cross-tenant.partner.delete", "setting", partnerTenantId, name), ct)).As<CrossTenantPolicy>();

    public async Task<SourceResult<EnterpriseApps>> ListEnterpriseAppsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/enterprise-apps", null, null, ct)).As<EnterpriseApps>();

    public async Task<SourceResult<SamlApp>> SaveSamlAppAsync(string? id, SamlAppChange change, CancellationToken ct) =>
        (await Send(id is null ? HttpMethod.Post : HttpMethod.Put, "/enterprise-apps/saml" + (id is null ? "" : "/" + Q(id)), change,
            new AuditInfo(id is null ? "app.saml.create" : "app.saml.update", "application", id ?? change.EntityId ?? change.Name, change.Name), ct)).As<SamlApp>();

    public async Task<SourceResult<bool>> DeleteSamlAppAsync(string id, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/enterprise-apps/saml/" + Q(id), null, new AuditInfo("app.saml.delete", "application", id, name), ct)).AsDone();

    public async Task<SourceResult<bool>> SetOidcAssignmentRequiredAsync(string id, bool required, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/enterprise-apps/oidc/" + Q(id) + "/assignment-required", new { required },
            new AuditInfo("app.assignmentRequired.update", "application", id, name, new Dictionary<string, string> { ["required"] = required ? "true" : "false" }), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<AppAssignment>>> ListAppAssignmentsAsync(string appId, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/enterprise-apps/" + Q(appId) + "/assignments", null, null, ct)).As<IReadOnlyList<AppAssignment>>();

    public async Task<SourceResult<AppAssignment>> AssignAppAsync(string appId, string? userId, string? groupId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/enterprise-apps/" + Q(appId) + "/assignments", new { userId, groupId },
            new AuditInfo("app.assign", "application", appId, name, new Dictionary<string, string> { [userId is null ? "groupId" : "userId"] = userId ?? groupId ?? "" }), ct)).As<AppAssignment>();

    public async Task<SourceResult<bool>> SetAppProvisioningAsync(string appId, string targetUrl, string? token, bool enabled, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/enterprise-apps/" + Q(appId) + "/provisioning", new { targetUrl, token, enabled },
            new AuditInfo("app.provisioning.update", "application", appId, name, new Dictionary<string, string>
            {
                ["targetUrl"] = targetUrl, ["enabled"] = enabled ? "true" : "false", ["tokenChanged"] = token is null ? "false" : "true",
            }), ct)).AsDone();

    public async Task<SourceResult<bool>> RemoveAppProvisioningAsync(string appId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/enterprise-apps/" + Q(appId) + "/provisioning", null, new AuditInfo("app.provisioning.delete", "application", appId, name), ct)).AsDone();

    public async Task<SourceResult<bool>> RotateSamlCertificateAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/enterprise-apps/saml-certificate/rotate", new { }, new AuditInfo("app.saml.certificate.rotate", "setting", "saml-idp", "SAML IdP"), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<AppConsent>>> ListConsentsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/consents", null, null, ct)).As<IReadOnlyList<AppConsent>>();

    public async Task<SourceResult<AppConsent>> GrantConsentAsync(string applicationId, IReadOnlyList<string> scopes, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/consents", new { applicationId, scopes },
            new AuditInfo("app.consent.grant", "application", applicationId, name, new Dictionary<string, string> { ["scopes"] = string.Join(' ', scopes) }), ct)).As<AppConsent>();

    public async Task<SourceResult<bool>> RevokeConsentAsync(string id, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/consents/" + Q(id), null, new AuditInfo("app.consent.revoke", "application", id, name), ct)).AsDone();

    public async Task<SourceResult<Page<CatalogApp>>> ListCatalogAsync(string? search, string? category, string? cursor, CancellationToken ct)
    {
        var q = new List<string>();
        if (!string.IsNullOrEmpty(search)) q.Add("search=" + Q(search));
        if (!string.IsNullOrEmpty(category)) q.Add("category=" + Q(category));
        if (!string.IsNullOrEmpty(cursor)) q.Add("cursor=" + Q(cursor));
        var result = (await Send(HttpMethod.Get, "/applications/catalog" + (q.Count > 0 ? "?" + string.Join('&', q) : ""), null, null, ct)).As<Page<CatalogApp>>();
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<Page<CatalogApp>>.Fail(SourceState.AwaitingBlueId, "B-30") : result;
    }

    public async Task<SourceResult<AppListing>> GetAppListingAsync(string applicationId, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/applications/" + Q(applicationId) + "/listing", null, null, ct)).As<AppListing>();
        // An unknown route (BlueID before 1.35) answers 404 without a code of its own; an unknown app has its own code.
        return result.State is SourceState.Unsupported || (result.State == SourceState.NotFound && result.ErrorCode is null or "not_found")
            ? SourceResult<AppListing>.Fail(SourceState.AwaitingBlueId, "B-30") : result;
    }

    public async Task<SourceResult<AppListing>> PutAppListingAsync(string applicationId, AppListingChange change, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/applications/" + Q(applicationId) + "/listing",
            new { listed = change.Listed, description = change.Description, category = change.Category, homepageUrl = change.HomepageUrl, privacyUrl = change.PrivacyUrl, termsUrl = change.TermsUrl },
            new AuditInfo("app.listing.update", "application", applicationId, name, new Dictionary<string, string> { ["listed"] = change.Listed ? "true" : "false" }), ct)).As<AppListing>();

    public async Task<SourceResult<IReadOnlyList<CatalogReview>>> ListCatalogReviewsAsync(string status, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/platform/catalog-reviews?status=" + Q(status), null, null, ct)).As<IReadOnlyList<CatalogReview>>();
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<IReadOnlyList<CatalogReview>>.Fail(SourceState.AwaitingBlueId, "B-30") : result;
    }

    public async Task<SourceResult<CatalogReview>> DecideCatalogReviewAsync(string applicationId, bool approve, string? reason, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/platform/catalog-reviews/" + Q(applicationId) + (approve ? "/approve" : "/reject"), approve ? new { } : new { reason },
            new AuditInfo(approve ? "app.catalogReview.approve" : "app.catalogReview.reject", "application", applicationId, name,
                reason is null ? null : new Dictionary<string, string> { ["reason"] = reason }), ct)).As<CatalogReview>();

    public async Task<SourceResult<IReadOnlyList<BlockedApp>>> ListBlockedAppsAsync(CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/applications/blocked", null, null, ct)).As<IReadOnlyList<BlockedApp>>();
        // A BlueID before 1.34 has no such endpoint (404, with or without a code): say what it waits for.
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<IReadOnlyList<BlockedApp>>.Fail(SourceState.AwaitingBlueId, "B-29") : result;
    }

    public async Task<SourceResult<BlockedApp>> BlockAppAsync(string applicationId, string? reason, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/applications/blocked", new { applicationId, reason },
            new AuditInfo("app.block", "application", applicationId, name, reason is null ? null : new Dictionary<string, string> { ["reason"] = reason }), ct)).As<BlockedApp>();

    public async Task<SourceResult<bool>> UnblockAppAsync(string applicationId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/applications/blocked/" + Q(applicationId), null, new AuditInfo("app.unblock", "application", applicationId, name), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<ConsentRequest>>> ListConsentRequestsAsync(string? status, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/consent-requests" + Query(("status", status)), null, null, ct)).As<IReadOnlyList<ConsentRequest>>();
        // A BlueID before 1.33 has no such endpoint (404, with or without a code): say what it waits for. The list has no id to miss.
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<IReadOnlyList<ConsentRequest>>.Fail(SourceState.AwaitingBlueId, "B-28") : result;
    }

    public async Task<SourceResult<ConsentRequest>> ApproveConsentRequestAsync(string id, string? application, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/consent-requests/" + Q(id) + "/approve", new { }, new AuditInfo("app.consentRequest.approve", "consentRequest", id, application), ct)).As<ConsentRequest>();

    public async Task<SourceResult<ConsentRequest>> DenyConsentRequestAsync(string id, string? reason, string? application, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/consent-requests/" + Q(id) + "/deny", new { reason },
            new AuditInfo("app.consentRequest.deny", "consentRequest", id, application, reason is null ? null : new Dictionary<string, string> { ["reason"] = reason }), ct)).As<ConsentRequest>();

    public async Task<SourceResult<IReadOnlyList<ExternalApp>>> ListExternalAppsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/applications/external", null, null, ct)).As<IReadOnlyList<ExternalApp>>();

    public async Task<SourceResult<ExternalApp>> AddExternalAppAsync(string clientId, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/applications/external", new { clientId }, new AuditInfo("app.external.add", "application", clientId, clientId), ct)).As<ExternalApp>();

    public async Task<SourceResult<bool>> RemoveExternalAppAsync(string applicationId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/applications/external/" + Q(applicationId), null, new AuditInfo("app.external.remove", "application", applicationId, name), ct)).AsDone();

    public async Task<SourceResult<bool>> UnassignAppAsync(string assignmentId, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/enterprise-apps/assignments/" + Q(assignmentId), null, new AuditInfo("app.unassign", "application", assignmentId, name), ct)).AsDone();

    public async Task<SourceResult<GroupExpiration>> GetGroupExpirationAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id) + "/expiration", null, null, ct)).As<GroupExpiration>();

    public async Task<SourceResult<GroupExpiration>> RenewGroupAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/groups/" + Q(id) + "/renew", null, new AuditInfo("group.renew", "group", id, displayName), ct)).As<GroupExpiration>();

    public async Task<SourceResult<Guest>> InviteGuestAsync(string email, string? displayName, int expiresInDays, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/guests/invitations", new { email, displayName, expiresInDays }, new AuditInfo("guest.invite", "user", email, displayName), ct)).As<Guest>();

    public async Task<SourceResult<IReadOnlyList<Guest>>> ListGuestsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/guests", null, null, ct)).AsItems<Guest>();

    public async Task<SourceResult<Guest>> ReviewGuestAsync(string id, int expiresInDays, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/guests/" + Q(id) + "/review", new { expiresInDays },
            new AuditInfo("guest.review", "user", id, displayName, new Dictionary<string, string> { ["days"] = expiresInDays.ToString(CultureInfo.InvariantCulture) }), ct)).As<Guest>();

    public async Task<SourceResult<DirectoryUser>> CreateResourceAccountAsync(string kind, string userPrincipalName, string displayName, int? capacity, string? location, string? managerId, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/resource-accounts", new { kind, userPrincipalName, displayName, capacity, location, managerId },
            new AuditInfo("resource.create", "user", userPrincipalName, displayName, new Dictionary<string, string> { ["kind"] = kind }), ct)).As<DirectoryUser>();

    public async Task<SourceResult<bool>> DisableUserAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/disable", null, new AuditInfo("user.signin.block", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<bool>> ConvertToSharedMailboxAsync(string id, string? ownerId, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/convert-to-shared-mailbox",
            ownerId is null ? new Dictionary<string, object>() : new Dictionary<string, object> { ["managerId"] = ownerId },
            new AuditInfo("user.convertToShared", "user", id, displayName, ownerId is null ? null : new Dictionary<string, string> { ["owner"] = ownerId }), ct)).AsDone();

    public async Task<SourceResult<bool>> EnableUserAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/enable", null, new AuditInfo("user.signin.unblock", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<int>> RevokeSessionsAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/revoke-sessions", null, new AuditInfo("user.sessions.revoke", "user", id, displayName), ct))
            .Map(r => r.Data.ValueKind == JsonValueKind.Number ? r.Data.GetInt32() : 0);

    public async Task<SourceResult<bool>> ResetMfaAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/reset-mfa", null, new AuditInfo("user.mfa.reset", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<string?>> ResetPasswordAsync(string id, string? password, bool mustChange, string? displayName, CancellationToken ct) =>
        // The audit row keeps who and whether it was generated, never the password (only metadata is audited).
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/reset-password",
            password is null ? new Dictionary<string, object> { ["mustChange"] = mustChange } : new Dictionary<string, object> { ["password"] = password, ["mustChange"] = mustChange },
            new AuditInfo("user.password.reset", "user", id, displayName, new Dictionary<string, string>
            {
                ["generated"] = (password is null).ToString().ToLowerInvariant(), ["mustChange"] = mustChange.ToString().ToLowerInvariant(),
            }), ct))
            .Map(r => r.Data.ValueKind == JsonValueKind.Object && r.Data.TryGetProperty("password", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null);

    public async Task<SourceResult<Page<DirectoryUser>>> ListUsersAsync(UserQuery query, bool? isAdmin, bool? licensed, CancellationToken ct)
    {
        static string? B(bool? v) => v is null ? null : v.Value ? "true" : "false";
        var q = Query(("filter", query.Filter), ("top", query.Top.ToString(CultureInfo.InvariantCulture)), ("cursor", query.Cursor), ("count", query.Count ? "true" : null),
            ("isAdmin", B(isAdmin)), ("licensed", B(licensed)));
        return (await Send(HttpMethod.Get, "/users" + q, null, null, ct)).As<Page<DirectoryUser>>();
    }

    public async Task<SourceResult<DirectoryUser>> RenameUserAsync(string id, string userPrincipalName, string oldUserPrincipalName, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/rename", new { userPrincipalName },
            new AuditInfo("user.rename", "user", id, displayName, new Dictionary<string, string> { ["from"] = oldUserPrincipalName, ["to"] = userPrincipalName }), ct)).As<DirectoryUser>();

    public async Task<SourceResult<TenantOverview>> GetOverviewAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/overview", null, null, ct)).As<TenantOverview>();

    public async Task<SourceResult<TenantSettings>> GetTenantSettingsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/tenant", null, null, ct)).As<TenantSettings>();

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new(System.Text.Json.JsonSerializerDefaults.Web);

    public async Task<SourceResult<TenantSettings>> UpdateTenantSettingsAsync(TenantChange change, IReadOnlyCollection<string> changed, CancellationToken ct)
    {
        var body = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (change.Name is not null) body["name"] = change.Name;
        if (change.DefaultLocale is not null) body["defaultLocale"] = change.DefaultLocale;
        if (change.DefaultTimeZone is not null) body["defaultTimeZone"] = change.DefaultTimeZone;
        if (change.UsersMayConsent is not null) body["usersMayConsent"] = change.UsersMayConsent;
        if (change.Profile is not null)
        {
            // A profile without "helpdesk" keeps BlueID's; an empty one ({}) clears it (contract 1.30).
            var profile = System.Text.Json.JsonSerializer.SerializeToNode(change.Profile with { Helpdesk = null }, JsonOptions)!.AsObject();
            profile.Remove("helpdesk");
            if (change.Profile.Helpdesk is { } h)
            {
                profile["helpdesk"] = h.IsEmpty ? new System.Text.Json.Nodes.JsonObject() : System.Text.Json.JsonSerializer.SerializeToNode(h, JsonOptions);
            }
            body["profile"] = profile;
        }
        return (await Send(HttpMethod.Patch, "/tenant", body,
            new AuditInfo("org.profile.update", "org", "profile", change.Name, new Dictionary<string, string> { ["fields"] = string.Join(",", changed) }), ct)).As<TenantSettings>();
    }

    public async Task<SourceResult<TenantBranding>> GetBrandingAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/branding", null, null, ct)).As<TenantBranding>();

    public async Task<SourceResult<TenantBranding>> SetBrandingAsync(BrandingChange change, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/branding", change, new AuditInfo("org.branding.update", "org", "branding", change.DisplayName), ct)).As<TenantBranding>();

    public async Task<SourceResult<TenantBranding>> SetBrandingImageAsync(string kind, string? base64, CancellationToken ct)
    {
        var path = "/branding/" + Q(kind);
        object body = kind is "logo" or "logo-dark" ? new { png = base64 } : new { image = base64 };
        var audit = new AuditInfo(base64 is null ? "org.branding." + kind + ".remove" : "org.branding." + kind + ".set", "org", kind, kind);
        return (base64 is null ? await Send(HttpMethod.Delete, path, null, audit, ct) : await Send(HttpMethod.Put, path, body, audit, ct)).As<TenantBranding>();
    }

    public async Task<SourceResult<OwnerClaims>> IssueOwnerClaimsAsync(string groupId, IReadOnlyList<string> userIds, int days, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/groups/" + Q(groupId) + "/owner-claims", new { userIds, expiresInDays = days },
            new AuditInfo("group.ownerClaims.issue", "group", groupId, null, new Dictionary<string, string> { ["people"] = userIds.Count.ToString(CultureInfo.InvariantCulture) }), ct)).As<OwnerClaims>();

    public async Task<SourceResult<IReadOnlyList<BrandingTheme>>> ListThemesAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/branding/themes", null, null, ct)).AsItems<BrandingTheme>();

    public async Task<SourceResult<BrandingTheme>> SaveThemeAsync(string? id, string name, string accentColor, IReadOnlyList<string> groupIds, CancellationToken ct) =>
        (await Send(id is null ? HttpMethod.Post : HttpMethod.Put, "/branding/themes" + (id is null ? "" : "/" + Q(id)), new { name, accentColor, groupIds },
            new AuditInfo(id is null ? "org.theme.create" : "org.theme.update", "theme", id ?? name, name, new Dictionary<string, string> { ["groups"] = string.Join(",", groupIds) }), ct)).As<BrandingTheme>();

    public async Task<SourceResult<bool>> DeleteThemeAsync(string id, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/branding/themes/" + Q(id), null, new AuditInfo("org.theme.delete", "theme", id, name), ct)).AsDone();

    public async Task<SourceResult<bool>> OrderThemesAsync(IReadOnlyList<string> ids, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/branding/themes/order", new { ids }, new AuditInfo("org.theme.order", "theme", "order", null, new Dictionary<string, string> { ["ids"] = string.Join(",", ids) }), ct)).AsDone();

    public async Task<SourceResult<bool>> SetThemeLogoAsync(string id, string kind, string? base64, CancellationToken ct)
    {
        var path = "/branding/themes/" + Q(id) + "/" + Q(kind);
        var audit = new AuditInfo("org.theme." + kind + (base64 is null ? ".remove" : ".set"), "theme", id);
        return (base64 is null ? await Send(HttpMethod.Delete, path, null, audit, ct) : await Send(HttpMethod.Put, path, new { png = base64 }, audit, ct)).AsDone();
    }

    public async Task<SourceResult<IReadOnlyList<AdminDomain>>> ListDomainsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/domains", null, null, ct)).AsItems<AdminDomain>();

    public async Task<SourceResult<AdminDomain>> AddDomainAsync(string domain, IReadOnlyList<string> services, bool confirmMixedScript, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/domains", new { domain, supportedServices = services, confirmMixedScript },
            new AuditInfo("domain.add", "domain", domain, domain, new Dictionary<string, string> { ["services"] = string.Join(",", services) }), ct)).As<AdminDomain>();

    /// <summary>
    /// BlueID looks the TXT record up in public DNS while the admin waits; a slow resolver must not turn its answer
    /// ("record not found yet") into "BlueID unavailable", so this call waits longer than other writes.
    /// </summary>
    private static readonly TimeSpan DomainVerifyTimeout = TimeSpan.FromSeconds(30);

    public async Task<SourceResult<AdminDomain>> VerifyDomainAsync(AdminDomain domain, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/domains/" + Q(domain.Id) + "/verify", null, new AuditInfo("domain.verify", "domain", domain.Name, domain.Name), ct,
            timeout: DomainVerifyTimeout)).As<AdminDomain>();

    public async Task<SourceResult<AdminDomain>> SetDomainServicesAsync(AdminDomain domain, IReadOnlyList<string> services, CancellationToken ct) =>
        (await Send(HttpMethod.Patch, "/domains/" + Q(domain.Id), new { supportedServices = services },
            new AuditInfo("domain.services", "domain", domain.Name, domain.Name, new Dictionary<string, string> { ["services"] = string.Join(",", services) }), ct)).As<AdminDomain>();

    public async Task<SourceResult<bool>> SetDefaultDomainAsync(AdminDomain domain, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/domains/" + Q(domain.Id) + "/default", null, new AuditInfo("domain.default", "domain", domain.Name, domain.Name), ct)).AsDone();

    public async Task<SourceResult<DomainUsage>> DomainUsageAsync(AdminDomain domain, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/domains/" + Q(domain.Id) + "/usage", null, null, ct)).As<DomainUsage>();

    public async Task<SourceResult<PlatformDomainInfo>> PlatformDomainsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/domains/platform", null, null, ct)).As<PlatformDomainInfo>();

    public async Task<SourceResult<AdminDomain>> AddPlatformDomainAsync(string name, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/domains/platform", new { name }, new AuditInfo("domain.platform.add", "domain", name, name), ct)).As<AdminDomain>();

    public async Task<SourceResult<bool>> SetFallbackDomainAsync(AdminDomain domain, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/domains/" + Q(domain.Id) + "/fallback", null, new AuditInfo("domain.fallback", "domain", domain.Name, domain.Name), ct)).AsDone();

    public async Task<SourceResult<bool>> RemoveDomainAsync(AdminDomain domain, bool useFallback, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/domains/" + Q(domain.Id) + (useFallback ? "?useFallback=true" : ""), null, new AuditInfo("domain.remove", "domain", domain.Name, domain.Name), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<SignInEntry>>> ListSignInsAsync(string? userId, string? result, DateTimeOffset? from, DateTimeOffset? to, int top, CancellationToken ct, long? before = null) =>
        (await Send(HttpMethod.Get, "/sign-in-logs" + Query(("userId", userId), ("result", result), ("from", Time(from)), ("to", Time(to)),
            ("before", before?.ToString(CultureInfo.InvariantCulture)), ("top", top.ToString(CultureInfo.InvariantCulture))), null, null, ct)).AsItems<SignInEntry>();

    public async Task<SourceResult<IReadOnlyList<FailedSignIns>>> FailedSignInsReportAsync(int days, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/reports/failed-sign-ins?days=" + days.ToString(CultureInfo.InvariantCulture) + "&minimum=1", null, null, ct)).AsItems<FailedSignIns>();

    public async Task<SourceResult<IReadOnlyList<PersonRef>>> InactiveUsersReportAsync(int days, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/reports/inactive-users?days=" + days.ToString(CultureInfo.InvariantCulture), null, null, ct)).AsItems<PersonRef>();

    public async Task<SourceResult<MfaCoverage>> MfaCoverageReportAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/reports/mfa-coverage", null, null, ct)).As<MfaCoverage>();

    public async Task<SourceResult<IReadOnlyList<ApplicationUse>>> ApplicationUsageReportAsync(int days, CancellationToken ct) =>
        Since158((await Send(HttpMethod.Get, "/reports/application-usage?days=" + days.ToString(CultureInfo.InvariantCulture), null, null, ct)).AsItems<ApplicationUse>());

    public async Task<SourceResult<AuthenticationMethods>> AuthenticationMethodsReportAsync(CancellationToken ct) =>
        Since158((await Send(HttpMethod.Get, "/reports/authentication-methods", null, null, ct)).As<AuthenticationMethods>());

    private static SourceResult<T> Since158<T>(SourceResult<T> r) =>
        r.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<T>.Fail(SourceState.AwaitingBlueId, "B-50") : r;

    public async Task<SourceResult<IReadOnlyList<BlueIdAuditEntry>>> ListAuditLogsAsync(string? action, string? actorId, DateTimeOffset from, DateTimeOffset to, int top, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/audit-logs" + Query(("action", action), ("actorId", actorId), ("from", Time(from)), ("to", Time(to)), ("top", top.ToString(CultureInfo.InvariantCulture))), null, null, ct))
            .AsItems<BlueIdAuditEntry>();

    private static string? Time(DateTimeOffset? t) => t?.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static string Query(params (string Key, string? Value)[] parts)
    {
        var given = parts.Where(p => !string.IsNullOrEmpty(p.Value)).Select(p => p.Key + "=" + Q(p.Value!)).ToList();
        return given.Count == 0 ? "" : "?" + string.Join("&", given);
    }

    public async Task<SourceResult<IReadOnlyList<AdminRoleDefinition>>> ListAdminRolesAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/admin-roles", null, null, ct)).AsItems<AdminRoleDefinition>();

    public async Task<SourceResult<IReadOnlyList<AdminRoleAssignment>>> ListAdminRoleAssignmentsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/admin-role-assignments", null, null, ct)).AsItems<AdminRoleAssignment>();

    public async Task<SourceResult<bool>> AssignAdminRoleAsync(string userId, string role, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/admin-role-assignments", new { userId, role, scope = "TENANT" },
            new AuditInfo("role.assign", "user", userId, displayName, new Dictionary<string, string> { ["role"] = role }), ct)).AsDone();

    public async Task<SourceResult<bool>> AssignAdminRoleToGroupAsync(string groupId, string role, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/admin-role-assignments", new { groupId, role, scope = "TENANT" },
            new AuditInfo("role.assign", "group", groupId, displayName, new Dictionary<string, string> { ["role"] = role }), ct)).AsDone();

    public async Task<SourceResult<bool>> AssignAdminRoleInOrgUnitAsync(string userId, string role, string orgUnitId, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/admin-role-assignments", new { userId, role, scope = "ORG_UNIT", orgUnitId },
            new AuditInfo("role.assign", "user", userId, displayName, new Dictionary<string, string> { ["role"] = role, ["orgUnitId"] = orgUnitId }), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<OrgUnit>>> ListOrgUnitsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/org-units", null, null, ct)).AsItems<OrgUnit>();

    public async Task<SourceResult<OrgUnit>> CreateOrgUnitAsync(string name, string? parentId, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/org-units", new { name, parentId }, new AuditInfo("orgUnit.create", "orgUnit", null, name,
            parentId is null ? null : new Dictionary<string, string> { ["parentId"] = parentId }), ct)).As<OrgUnit>();

    public async Task<SourceResult<OrgUnit>> UpdateOrgUnitAsync(string id, string? name, string? parentId, bool moveToRoot, string? currentName, CancellationToken ct)
    {
        var details = new Dictionary<string, string>();
        if (name is not null) details["name"] = name;
        if (parentId is not null) details["parentId"] = parentId;
        if (moveToRoot) details["moveToRoot"] = "true";
        return (await Send(HttpMethod.Patch, "/org-units/" + Q(id), new { name, parentId, moveToRoot },
            new AuditInfo("orgUnit.update", "orgUnit", id, currentName, details), ct)).As<OrgUnit>();
    }

    public async Task<SourceResult<bool>> DeleteOrgUnitAsync(string id, string? name, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/org-units/" + Q(id), null, new AuditInfo("orgUnit.delete", "orgUnit", id, name), ct)).AsDone();

    public async Task<SourceResult<bool>> SetUserOrgUnitAsync(string userId, string? orgUnitId, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/users/" + Q(userId) + "/org-unit", new { orgUnitId },
            new AuditInfo("user.orgUnit.set", "user", userId, displayName, new Dictionary<string, string> { ["orgUnitId"] = orgUnitId ?? "" }), ct)).AsDone();

    public async Task<SourceResult<bool>> RemoveAdminRoleAsync(AdminRoleAssignment a, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/admin-role-assignments/" + Q(a.Id), null,
            new AuditInfo("role.remove", a.UserId is null && a.GroupId is not null ? "group" : "user", a.UserId ?? a.GroupId ?? a.Id, a.UserPrincipalName ?? a.GroupName,
                new Dictionary<string, string> { ["role"] = a.Role }), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<AppRoleAssignment>>> ListAppRoleAssignmentsAsync(string resourceId, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/app-role-assignments?resourceId=" + Q(resourceId), null, null, ct)).AsItems<AppRoleAssignment>();

    public async Task<SourceResult<bool>> ChangeAppRoleAsync(string resourceId, string role, string? userId, string? groupId, bool assign, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/app-role-assignments" + (assign ? "" : "/remove"), new { resourceId, role, userId, groupId },
            new AuditInfo(assign ? "product_role.assign" : "product_role.remove", groupId is null ? "user" : "group", userId ?? groupId!, displayName,
                new Dictionary<string, string> { ["role"] = role, ["resource"] = resourceId }), ct)).AsDone();

    /// <summary>visibility is a non-nullable enum in admin-v1 (CreateGroup): left out when not chosen, so BlueID uses its default.</summary>
    private static Dictionary<string, object?> CreateGroupBody(NewGroup group)
    {
        var body = new Dictionary<string, object?>
        {
            ["displayName"] = group.DisplayName, ["type"] = group.Type, ["description"] = group.Description, ["mail"] = group.Mail,
            ["membership"] = group.Membership, ["dynamicRule"] = group.DynamicRule,
        };
        if (group.Visibility is not null) body["visibility"] = group.Visibility;
        if (group.OrgUnitId is not null) body["orgUnitId"] = group.OrgUnitId;
        if (group.AllowGuests is not null) body["allowGuests"] = group.AllowGuests;
        if (group.IsAssignableToRole) body["isAssignableToRole"] = true;
        return body;
    }

    public async Task<SourceResult<DirectoryGroup>> CreateGroupAsync(NewGroup group, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/groups", CreateGroupBody(group), new AuditInfo("group.create", "group", group.Mail ?? group.DisplayName, group.DisplayName, new Dictionary<string, string> { ["type"] = group.Type, ["membership"] = group.Membership }), ct)).As<DirectoryGroup>();

    public async Task<SourceResult<DirectoryGroup>> UpdateGroupAsync(string id, IReadOnlyDictionary<string, object?> changes, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Patch, "/groups/" + Q(id), changes,
            new AuditInfo("group.update", "group", id, displayName, changes.TryGetValue("mail", out var mail)
                ? new Dictionary<string, string> { ["fields"] = string.Join(",", changes.Keys), ["mail"] = mail?.ToString() ?? "" }
                : new Dictionary<string, string> { ["fields"] = string.Join(",", changes.Keys) }), ct)).As<DirectoryGroup>();

    public async Task<SourceResult<DirectoryGroup>> SetGroupOrgUnitAsync(string id, string? orgUnitId, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/groups/" + Q(id) + "/org-unit", new { orgUnitId },
            new AuditInfo("group.orgUnit.set", "group", id, displayName, new Dictionary<string, string> { ["orgUnitId"] = orgUnitId ?? "" }), ct)).As<DirectoryGroup>();

    public async Task<SourceResult<bool>> DeleteGroupAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/groups/" + Q(id), null, new AuditInfo("group.delete", "group", id, displayName), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<DeletedGroup>>> ListDeletedGroupsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/deleted", null, null, ct)).AsItems<DeletedGroup>();

    public async Task<SourceResult<RestoredGroup>> RestoreGroupAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/groups/" + Q(id) + "/restore", null, new AuditInfo("group.restore", "group", id, displayName), ct)).As<RestoredGroup>();

    public async Task<SourceResult<bool>> DeleteGroupPermanentlyAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/groups/" + Q(id) + "/permanent", null, new AuditInfo("group.delete.permanent", "group", id, displayName), ct)).AsDone();

    public async Task<SourceResult<bool>> ChangeGroupOwnerAsync(string id, string userId, bool add, string? displayName, CancellationToken ct) =>
        (await Send(add ? HttpMethod.Post : HttpMethod.Delete, "/groups/" + Q(id) + "/owners" + (add ? "" : "/" + Q(userId)), add ? new { userId } : null,
            new AuditInfo(add ? "group.owner.add" : "group.owner.remove", "group", id, displayName, new Dictionary<string, string> { ["owner"] = userId }), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<string>>> ListGroupLicensesAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id) + "/licenses", null, null, ct)).AsItems<string>();

    public async Task<SourceResult<bool>> ChangeGroupLicenseAsync(string id, string sku, bool assign, string? displayName, CancellationToken ct, IReadOnlyList<string>? disabledPlans = null) =>
        (await Send(assign ? HttpMethod.Post : HttpMethod.Delete, "/groups/" + Q(id) + "/licenses" + (assign ? "" : "/" + Q(sku)), assign ? LicenseBody.For(sku, disabledPlans) : null,
            new AuditInfo(assign ? "group.license.assign" : "group.license.remove", "group", id, displayName, LicenseBody.Details(sku, disabledPlans)), ct)).AsDone();

    public async Task<SourceResult<IReadOnlyList<GroupLicensePlans>>> ListGroupLicensePlansAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id) + "/license-plans", null, null, ct)).AsItems<GroupLicensePlans>();

    public async Task<SourceResult<IReadOnlyList<GroupLicensePlans>>> SetGroupLicensePlansAsync(string id, string sku, IReadOnlyList<string> disabledPlans, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/groups/" + Q(id) + "/licenses/" + Q(sku), new { disabledPlans },
            new AuditInfo("group.license.plans", "group", id, displayName, LicenseBody.Details(sku, disabledPlans)), ct)).AsItems<GroupLicensePlans>();

    public async Task<SourceResult<IReadOnlyList<Subscription>>> ListSubscriptionsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/subscriptions", null, null, ct)).AsItems<Subscription>(); // fresh: "used" must match the licence lists (lesson 5)

    public async Task<SourceResult<IReadOnlyList<DirectoryUser>>> ListDeletedUsersAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/users/deleted", null, null, ct)).AsItems<DirectoryUser>();

    public async Task<SourceResult<DirectoryUser>> RestoreUserAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/restore", null, new AuditInfo("user.restore", "user", id, displayName), ct)).As<DirectoryUser>();

    public async Task<SourceResult<bool>> DeleteUserPermanentlyAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/users/" + Q(id) + "/permanent", null, new AuditInfo("user.delete.permanent", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<DirectoryUser>> CreateUserAsync(CreateDirectoryUser body, CancellationToken ct)
    {
        var fields = new Dictionary<string, object?>
        {
            ["userPrincipalName"] = body.UserPrincipalName, ["displayName"] = body.DisplayName, ["givenName"] = body.GivenName, ["familyName"] = body.FamilyName,
            ["jobTitle"] = body.JobTitle, ["department"] = body.Department, ["orgUnitId"] = body.OrgUnitId,
            ["password"] = body.Password, ["mustChangePassword"] = body.MustChangePassword,
        };
        return (await Send(HttpMethod.Post, "/users", fields.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value),
            new AuditInfo("user.create", "user", body.UserPrincipalName, body.DisplayName, new Dictionary<string, string> { ["orgUnitId"] = body.OrgUnitId ?? "" }), ct)).As<DirectoryUser>();
    }

    public async Task<SourceResult<DirectoryGroup>> ChangeGroupAliasAsync(string id, string address, bool add, string? displayName, CancellationToken ct)
    {
        var audit = new AuditInfo(add ? "group.alias.add" : "group.alias.remove", "group", id, displayName, new Dictionary<string, string> { ["address"] = address });
        var path = "/groups/" + Q(id) + "/aliases";
        return (add ? await Send(HttpMethod.Post, path, new { address }, audit, ct) : await Send(HttpMethod.Delete, path + "/" + Q(address), null, audit, ct)).As<DirectoryGroup>();
    }

    public async Task<SourceResult<Page<LicenseError>>> ListLicenseErrorsAsync(string? cursor, int top, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/license-errors" + Query(("top", top.ToString(CultureInfo.InvariantCulture)), ("cursor", cursor), ("count", "true")), null, null, ct)).As<Page<LicenseError>>();
        // A BlueID before contract 1.45 has no such address.
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<Page<LicenseError>>.Fail(SourceState.AwaitingBlueId, "B-37") : result;
    }

    public async Task<SourceResult<IReadOnlyList<LicenseRequest>>> ListLicenseRequestsAsync(string? status, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/license-requests" + Query(("status", status)), null, null, ct)).AsItems<LicenseRequest>();
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<IReadOnlyList<LicenseRequest>>.Fail(SourceState.AwaitingBlueId, "B-38") : result;
    }

    public async Task<SourceResult<LicenseRequest>> DecideLicenseRequestAsync(string id, bool approve, string? message, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/license-requests/" + Q(id) + (approve ? "/approve" : "/deny"), new { message },
            new AuditInfo(approve ? "license.request.approve" : "license.request.deny", "licenseRequest", id), ct)).As<LicenseRequest>();

    public async Task<SourceResult<bool>> AddAliasAsync(string id, string address, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/users/" + Q(id) + "/aliases", new { address },
            new AuditInfo("user.alias.add", "user", id, displayName, new Dictionary<string, string> { ["address"] = address }), ct)).AsDone();

    public async Task<SourceResult<bool>> RemoveAliasAsync(string id, string address, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/users/" + Q(id) + "/aliases/" + Q(address), null,
            new AuditInfo("user.alias.remove", "user", id, displayName, new Dictionary<string, string> { ["address"] = address }), ct)).AsDone();

    public async Task<SourceResult<MyAdminAccess>> GetMyAdminAccessAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/me/admin-access", null, null, ct)).As<MyAdminAccess>();

    public async Task<SourceResult<DirectoryUser>> GetUserAsync(string id, CancellationToken ct)
    {
        var user = (await Send(HttpMethod.Get, "/users/" + Q(id), null, null, ct)).As<DirectoryUser>();
        return user.IsOk ? user with { ETag = EtagOf(user.Value!) } : user;
    }

    /// <summary>/admin/v1 answers the etag in the body, not in a header (8.7).</summary>
    private static string? EtagOf(DirectoryUser user) =>
        user.Extra is { } extra && extra.TryGetValue("eTag", out var tag) && tag.ValueKind == JsonValueKind.String ? tag.GetString() : null;

    /// <summary>The same tag may come quoted from the header of /directory/v1 and plain from the body here.</summary>
    private static string Bare(string etag) => (etag.StartsWith("W/", StringComparison.Ordinal) ? etag[2..] : etag).Trim('"');

    public async Task<SourceResult<DirectoryUser>> PatchUserAsync(string id, string etag, IReadOnlyDictionary<string, object?> changes, AuditInfo audit, CancellationToken ct)
    {
        var current = await GetUserAsync(id, ct);
        if (!current.IsOk) return current;
        if (current.ETag is not null && Bare(current.ETag) != Bare(etag)) return SourceResult<DirectoryUser>.Fail(SourceState.Rejected, null, 412, [new ApiError("etag_mismatch", null)]);
        return (await Send(HttpMethod.Patch, "/users/" + Q(id), changes.ToDictionary(c => c.Key, c => c.Value ?? ""), audit, ct)).As<DirectoryUser>();
    }

    public async Task<SourceResult<bool>> DeleteUserAsync(string id, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/users/" + Q(id), null, new AuditInfo("user.delete", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<PhotoContent>> GetPhotoAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/users/" + Q(id) + "/photo?size=96", null, null, ct)).AsPhoto();

    public async Task<SourceResult<bool>> SetPhotoAsync(string id, IReadOnlyDictionary<string, string> sizes, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/users/" + Q(id) + "/photo", new { sizes }, new AuditInfo("user.photo.set", "user", id), ct)).AsDone();

    public async Task<SourceResult<bool>> DeletePhotoAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/users/" + Q(id) + "/photo", null, new AuditInfo("user.photo.remove", "user", id), ct)).AsDone();

    public async Task<SourceResult<Page<DirectoryGroup>>> ListGroupsAsync(UserQuery query, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups" + Query(("filter", query.Filter), ("top", query.Top.ToString(CultureInfo.InvariantCulture)), ("cursor", query.Cursor),
            ("hasOwner", query.HasOwner switch { null => null, true => "true", false => "false" })), null, null, ct)).As<Page<DirectoryGroup>>();

    public async Task<SourceResult<DirectoryGroup>> GetGroupAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id), null, null, ct)).As<DirectoryGroup>();

    public async Task<SourceResult<Page<GroupMember>>> GroupMembersAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id) + "/members", null, null, ct)).AsItems<GroupMember>().Map(l => new Page<GroupMember>(l, null));

    public async Task<SourceResult<Page<GroupMember>>> GroupOwnersAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/groups/" + Q(id) + "/owners", null, null, ct)).AsItems<GroupMember>().Map(l => new Page<GroupMember>(l, null));

    public async Task<SourceResult<bool>> AddGroupMemberAsync(string groupId, string memberType, string memberId, AuditInfo audit, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/groups/" + Q(groupId) + "/members",
            new Dictionary<string, string> { [memberType == "group" ? "groupId" : "userId"] = memberId }, audit, ct)).AsDone();

    public async Task<SourceResult<bool>> RemoveGroupMemberAsync(string groupId, string memberId, AuditInfo audit, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/groups/" + Q(groupId) + "/members/" + Q(memberId), null, audit, ct)).AsDone();

    public async Task<SourceResult<Page<DirectoryGroup>>> MemberOfAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/users/" + Q(id) + "/member-of", null, null, ct)).AsItems<DirectoryGroup>().Map(l => new Page<DirectoryGroup>(l, null));

    public async Task<SourceResult<Page<LicenseAssignment>>> UserLicensesAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/users/" + Q(id) + "/licenses", null, null, ct)).AsItems<LicenseAssignment>().Map(l => new Page<LicenseAssignment>(l, null));

    public async Task<SourceResult<bool>> SetManagerAsync(string id, string? managerId, string? displayName, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/users/" + Q(id) + "/manager", new { managerId },
            new AuditInfo("user.manager.set", "user", id, displayName, new Dictionary<string, string> { ["manager"] = managerId ?? "" }), ct)).AsDone();

    public async Task<SourceResult<JsonElement>> GetPolicyAsync(string kind, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/policies/" + Q(kind), null, null, ct)).AsJson();

    public async Task<SourceResult<JsonElement>> PutPolicyAsync(string kind, IReadOnlyDictionary<string, JsonElement> policy, IReadOnlyCollection<string> changed, CancellationToken ct) =>
        (await Send(HttpMethod.Put, "/policies/" + Q(kind), policy,
            new AuditInfo("policy." + kind + ".update", "setting", kind, null, new Dictionary<string, string> { ["fields"] = string.Join(",", changed) }), ct)).AsJson();

    public async Task<SourceResult<IReadOnlyList<SupportAccessRequest>>> ListSupportAccessRequestsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/policies/support-access/requests", null, null, ct)).AsItems<SupportAccessRequest>();

    public async Task<SourceResult<SupportAccessRequest>> DecideSupportAccessRequestAsync(string id, bool approve, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/policies/support-access/requests/" + Q(id) + (approve ? "/approve" : "/deny"), null,
            new AuditInfo(approve ? "support.access.approve" : "support.access.deny", "supportAccessRequest", id), ct)).As<SupportAccessRequest>();

    public async Task<SourceResult<IReadOnlyList<SupportAccessRequest>>> ListTenantSupportRequestsAsync(string tenantId, CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/platform/tenants/" + Q(tenantId) + "/support-requests", null, null, ct)).AsItems<SupportAccessRequest>();

    /// <summary>BlueID gives the link that opens the session as a path of its own site: the operator's browser needs the whole address.</summary>
    private SupportSessionStart AtBlueId(SupportSessionStart s) =>
        s.Url is null ? s : s with { Url = new Uri(new Uri(options.Value.BlueId.Issuer), s.Url).AbsoluteUri };

    public async Task<SourceResult<SupportSessionStart>> StartSupportSessionAsync(string tenantId, string requestId, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/platform/tenants/" + Q(tenantId) + "/support-requests/" + Q(requestId) + "/start", null,
            new AuditInfo("support.session.start", "supportAccessRequest", requestId, null, new Dictionary<string, string> { ["tenant"] = tenantId }), ct)).As<SupportSessionStart>().Map(AtBlueId);

    public async Task<SourceResult<SupportSessionStart>> OpenSupportSessionAsync(string tenantId, string userId, string reason, int minutes, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/platform/tenants/" + Q(tenantId) + "/support-sessions", new { userId, reason, minutes },
            new AuditInfo("support.session.open", "user", userId, null, new Dictionary<string, string> { ["tenant"] = tenantId, ["minutes"] = minutes.ToString(System.Globalization.CultureInfo.InvariantCulture) }), ct)).As<SupportSessionStart>().Map(AtBlueId);

    public async Task<SourceResult<JsonElement>> ListPlatformTenantsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/platform/tenants", null, null, ct)).AsJson();

    public async Task<SourceResult<PlatformTenantName>> RenamePlatformTenantAsync(string tenantId, string slug, CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Put, "/platform/tenants/" + Q(tenantId) + "/slug", new { slug },
            new AuditInfo("tenant.slug.update", "tenant", tenantId, null, new Dictionary<string, string> { ["slug"] = slug }), ct)).As<PlatformTenantRename>()
            .Map(r => new PlatformTenantName(r.Tenant.Id, r.Tenant.Name, r.Tenant.Slug, r.FormerSlugs));
        // Not found with a code of BlueID's is about the organization; without one the call itself is not there.
        return result.State is SourceState.Unsupported || result is { State: SourceState.NotFound, ErrorCode: null } ? SourceResult<PlatformTenantName>.Fail(SourceState.AwaitingBlueId, "B-51") : result;
    }

    public async Task<SourceResult<IReadOnlyList<ConnectionProblem>>> ConnectionHealthAsync(CancellationToken ct)
    {
        var result = (await Send(HttpMethod.Get, "/connection-health", null, null, ct)).AsItems<ConnectionProblem>();
        return result.State is SourceState.Unsupported or SourceState.NotFound ? SourceResult<IReadOnlyList<ConnectionProblem>>.Fail(SourceState.AwaitingBlueId, "B-52") : result;
    }
}
