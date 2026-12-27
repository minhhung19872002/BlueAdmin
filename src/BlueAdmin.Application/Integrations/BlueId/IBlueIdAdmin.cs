using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.BlueId;

/// <summary>
/// BlueID /admin/v1 with the admin's own delegated token (contract 1.23, 3.5 and 8.7; shapes from BlueID docs/openapi/admin-v1.json).
/// With the delegated scope turned off (<c>BA_BLUEID__ADMINSCOPE</c> empty) every method answers <see cref="SourceState.AwaitingBlueId"/>
/// with reason "B-02" without calling BlueID.
/// </summary>
public interface IBlueIdAdmin
{
    bool AdminApiEnabled { get; }

    /// <summary>POST /admin/v1/guests/invitations (contract 4.1, 1.23): BlueID mails the invitation.</summary>
    Task<SourceResult<Guest>> InviteGuestAsync(string email, string? displayName, int expiresInDays, CancellationToken ct);

    /// <summary>GET /admin/v1/guests (contract 4.1).</summary>
    Task<SourceResult<IReadOnlyList<Guest>>> ListGuestsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/guests/{id}/review: the guest keeps access for <paramref name="expiresInDays"/> more days.</summary>
    Task<SourceResult<Guest>> ReviewGuestAsync(string id, int expiresInDays, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/resource-accounts (contract 8.6).</summary>
    Task<SourceResult<DirectoryUser>> CreateResourceAccountAsync(string kind, string userPrincipalName, string displayName, int? capacity, string? location, string? managerId, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/disable (contract 13).</summary>
    Task<SourceResult<bool>> DisableUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/convert-to-shared-mailbox (contract 1.24, 8.6): same sub and addresses; sign-in, roles and licenses go. One way only.</summary>
    Task<SourceResult<bool>> ConvertToSharedMailboxAsync(string id, string? ownerId, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/enable (contract 1.23, OpenAPI).</summary>
    Task<SourceResult<bool>> EnableUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/revoke-sessions → number of sessions ended (contract 1.23, OpenAPI).</summary>
    Task<SourceResult<int>> RevokeSessionsAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/reset-mfa (contract 1.23, OpenAPI).</summary>
    Task<SourceResult<bool>> ResetMfaAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>
    /// POST /admin/v1/users/{id}/reset-password (contract 1.23, 8.7): without <paramref name="password"/> BlueID makes one and answers it
    /// once (<c>data.password</c>); BlueAdmin shows it to the admin and keeps it nowhere (BlueID does not mail passwords, D56).
    /// </summary>
    Task<SourceResult<string?>> ResetPasswordAsync(string id, string? password, bool mustChange, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/users: the directory query plus <c>isAdmin</c> and <c>licensed</c> (contract 1.23, B-03).</summary>
    Task<SourceResult<Page<DirectoryUser>>> ListUsersAsync(UserQuery query, bool? isAdmin, bool? licensed, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/rename: a new user principal name (contract 1.23, B-15).</summary>
    Task<SourceResult<DirectoryUser>> RenameUserAsync(string id, string userPrincipalName, string oldUserPrincipalName, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/overview (contract 1.23, B-03).</summary>
    Task<SourceResult<TenantOverview>> GetOverviewAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/tenant (contract 1.23, B-03).</summary>
    Task<SourceResult<TenantSettings>> GetTenantSettingsAsync(CancellationToken ct);

    /// <summary>PATCH /admin/v1/tenant.</summary>
    Task<SourceResult<TenantSettings>> UpdateTenantSettingsAsync(TenantChange change, IReadOnlyCollection<string> changed, CancellationToken ct);

    /// <summary>GET /admin/v1/branding.</summary>
    Task<SourceResult<TenantBranding>> GetBrandingAsync(CancellationToken ct);

    /// <summary>PUT /admin/v1/branding.</summary>
    Task<SourceResult<TenantBranding>> SetBrandingAsync(BrandingChange change, CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/owner-claims: links with which these members can become the owner of a group nobody owns (contract 1.53, B-45).</summary>
    Task<SourceResult<OwnerClaims>> IssueOwnerClaimsAsync(string groupId, IReadOnlyList<string> userIds, int days, CancellationToken ct);

    /// <summary>GET /admin/v1/branding/themes, in order of precedence (contract 1.51, B-43).</summary>
    Task<SourceResult<IReadOnlyList<BrandingTheme>>> ListThemesAsync(CancellationToken ct);

    /// <summary>POST …/branding/themes, or PUT …/themes/{id} when <paramref name="id"/> is given.</summary>
    Task<SourceResult<BrandingTheme>> SaveThemeAsync(string? id, string name, string accentColor, IReadOnlyList<string> groupIds, CancellationToken ct);

    /// <summary>DELETE …/branding/themes/{id}.</summary>
    Task<SourceResult<bool>> DeleteThemeAsync(string id, string? name, CancellationToken ct);

    /// <summary>PUT …/branding/themes/order: every theme, first to last.</summary>
    Task<SourceResult<bool>> OrderThemesAsync(IReadOnlyList<string> ids, CancellationToken ct);

    /// <summary>PUT or DELETE …/branding/themes/{id}/logo or /logo-dark (PNG).</summary>
    Task<SourceResult<bool>> SetThemeLogoAsync(string id, string kind, string? base64, CancellationToken ct);

    /// <summary>PUT /admin/v1/branding/logo (<c>png</c>) or /background (<c>image</c>), base64; null removes it (DELETE).</summary>
    Task<SourceResult<TenantBranding>> SetBrandingImageAsync(string kind, string? base64, CancellationToken ct);

    /// <summary>GET /admin/v1/domains (contract 1.23, B-03).</summary>
    Task<SourceResult<IReadOnlyList<AdminDomain>>> ListDomainsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/domains: added unverified; the TXT record in <c>verificationRecord</c> proves ownership.</summary>
    Task<SourceResult<AdminDomain>> AddDomainAsync(string domain, IReadOnlyList<string> services, bool confirmMixedScript, CancellationToken ct);

    /// <summary>POST /admin/v1/domains/{id}/verify: BlueID looks up the TXT record now.</summary>
    Task<SourceResult<AdminDomain>> VerifyDomainAsync(AdminDomain domain, CancellationToken ct);

    /// <summary>PATCH /admin/v1/domains/{id}: services the domain is used for (["email"] or none).</summary>
    Task<SourceResult<AdminDomain>> SetDomainServicesAsync(AdminDomain domain, IReadOnlyList<string> services, CancellationToken ct);

    /// <summary>POST /admin/v1/domains/{id}/default: new user names get this domain.</summary>
    Task<SourceResult<bool>> SetDefaultDomainAsync(AdminDomain domain, CancellationToken ct);

    /// <summary>GET /admin/v1/domains/{id}/usage.</summary>
    Task<SourceResult<DomainUsage>> DomainUsageAsync(AdminDomain domain, CancellationToken ct);

    /// <summary>DELETE /admin/v1/domains/{id}.</summary>
    Task<SourceResult<bool>> RemoveDomainAsync(AdminDomain domain, bool useFallback, CancellationToken ct);

    /// <summary>GET /admin/v1/domains/platform (contract 1.55, B-48).</summary>
    Task<SourceResult<PlatformDomainInfo>> PlatformDomainsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/domains/platform: ready at once, no DNS.</summary>
    Task<SourceResult<AdminDomain>> AddPlatformDomainAsync(string name, CancellationToken ct);

    /// <summary>POST /admin/v1/domains/{id}/fallback.</summary>
    Task<SourceResult<bool>> SetFallbackDomainAsync(AdminDomain domain, CancellationToken ct);

    /// <summary>GET /admin/v1/sign-in-logs, newest first (contract 1.23, B-13).</summary>
    Task<SourceResult<IReadOnlyList<SignInEntry>>> ListSignInsAsync(string? userId, string? result, DateTimeOffset? from, DateTimeOffset? to, int top, CancellationToken ct, long? before = null);

    /// <summary>GET /admin/v1/reports/failed-sign-ins?days= (B-13).</summary>
    Task<SourceResult<IReadOnlyList<FailedSignIns>>> FailedSignInsReportAsync(int days, CancellationToken ct);

    /// <summary>GET /admin/v1/reports/inactive-users?days= (B-13).</summary>
    Task<SourceResult<IReadOnlyList<PersonRef>>> InactiveUsersReportAsync(int days, CancellationToken ct);

    /// <summary>GET /admin/v1/reports/mfa-coverage (B-13).</summary>
    Task<SourceResult<MfaCoverage>> MfaCoverageReportAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/connection-health (1.73, B-52): connections that have been failing for a while; a BlueID without it → AwaitingBlueId B-52.</summary>
    Task<SourceResult<IReadOnlyList<ConnectionProblem>>> ConnectionHealthAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/reports/application-usage?days= (1.58, B-50); a BlueID without it → AwaitingBlueId B-50.</summary>
    Task<SourceResult<IReadOnlyList<ApplicationUse>>> ApplicationUsageReportAsync(int days, CancellationToken ct);

    /// <summary>GET /admin/v1/reports/authentication-methods (1.58, B-50); a BlueID without it → AwaitingBlueId B-50.</summary>
    Task<SourceResult<AuthenticationMethods>> AuthenticationMethodsReportAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/audit-logs, newest first (contract 1.23, B-13).</summary>
    Task<SourceResult<IReadOnlyList<BlueIdAuditEntry>>> ListAuditLogsAsync(string? action, string? actorId, DateTimeOffset from, DateTimeOffset to, int top, CancellationToken ct);

    /// <summary>GET /admin/v1/admin-roles — BlueID's admin roles and the roles products declare (contract 1.23, B-10).</summary>
    Task<SourceResult<IReadOnlyList<AdminRoleDefinition>>> ListAdminRolesAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/admin-role-assignments.</summary>
    Task<SourceResult<IReadOnlyList<AdminRoleAssignment>>> ListAdminRoleAssignmentsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/admin-role-assignments: a BlueID admin role for a person, whole tenant.</summary>
    Task<SourceResult<bool>> AssignAdminRoleAsync(string userId, string role, string? displayName, CancellationToken ct);

    /// <summary>The same for a group made to hold admin roles (contract 1.86, B-57).</summary>
    Task<SourceResult<bool>> AssignAdminRoleToGroupAsync(string groupId, string role, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/admin-role-assignments with scope ORG_UNIT: the role only over the people of one unit.</summary>
    Task<SourceResult<bool>> AssignAdminRoleInOrgUnitAsync(string userId, string role, string orgUnitId, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/org-units — the tenant's organisational units (OpenAPI admin-v1).</summary>
    Task<SourceResult<IReadOnlyList<OrgUnit>>> ListOrgUnitsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/org-units <c>{ name, parentId }</c>.</summary>
    Task<SourceResult<OrgUnit>> CreateOrgUnitAsync(string name, string? parentId, CancellationToken ct);

    /// <summary>PATCH /admin/v1/org-units/{id} <c>{ name, parentId, moveToRoot }</c>.</summary>
    Task<SourceResult<OrgUnit>> UpdateOrgUnitAsync(string id, string? name, string? parentId, bool moveToRoot, string? currentName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/org-units/{id}.</summary>
    Task<SourceResult<bool>> DeleteOrgUnitAsync(string id, string? name, CancellationToken ct);

    /// <summary>PUT /admin/v1/users/{id}/org-unit <c>{ orgUnitId }</c> (null = no unit).</summary>
    Task<SourceResult<bool>> SetUserOrgUnitAsync(string userId, string? orgUnitId, string? displayName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/admin-role-assignments/{id}.</summary>
    Task<SourceResult<bool>> RemoveAdminRoleAsync(AdminRoleAssignment assignment, CancellationToken ct);

    /// <summary>GET /admin/v1/app-role-assignments?resourceId= — who holds a product's roles.</summary>
    Task<SourceResult<IReadOnlyList<AppRoleAssignment>>> ListAppRoleAssignmentsAsync(string resourceId, CancellationToken ct);

    /// <summary>POST /admin/v1/app-role-assignments or …/remove: a product role for a person or a group.</summary>
    Task<SourceResult<bool>> ChangeAppRoleAsync(string resourceId, string role, string? userId, string? groupId, bool assign, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/groups (contract 1.23, B-14).</summary>
    Task<SourceResult<DirectoryGroup>> CreateGroupAsync(NewGroup group, CancellationToken ct);

    /// <summary>GET /admin/v1/groups: every group of the organization, private ones too (search and filter language of contract 8.2).</summary>
    Task<SourceResult<Page<DirectoryGroup>>> ListGroupsAsync(UserQuery query, CancellationToken ct);

    /// <summary>GET /admin/v1/groups/{id}.</summary>
    Task<SourceResult<DirectoryGroup>> GetGroupAsync(string id, CancellationToken ct);

    /// <summary>GET /admin/v1/groups/{id}/members: the direct members, all at once.</summary>
    Task<SourceResult<Page<GroupMember>>> GroupMembersAsync(string id, CancellationToken ct);

    /// <summary>GET /admin/v1/groups/{id}/owners.</summary>
    Task<SourceResult<Page<GroupMember>>> GroupOwnersAsync(string id, CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/members (<paramref name="memberType"/> user or group).</summary>
    Task<SourceResult<bool>> AddGroupMemberAsync(string groupId, string memberType, string memberId, AuditInfo audit, CancellationToken ct);

    /// <summary>DELETE /admin/v1/groups/{id}/members/{memberId}.</summary>
    Task<SourceResult<bool>> RemoveGroupMemberAsync(string groupId, string memberId, AuditInfo audit, CancellationToken ct);

    /// <summary>PATCH /admin/v1/groups/{id}: only the fields given change.</summary>
    Task<SourceResult<DirectoryGroup>> UpdateGroupAsync(string id, IReadOnlyDictionary<string, object?> changes, string? displayName, CancellationToken ct);

    /// <summary>PUT /admin/v1/groups/{id}/org-unit (contract 1.48, B-40): null takes the group out of its unit.</summary>
    Task<SourceResult<DirectoryGroup>> SetGroupOrgUnitAsync(string id, string? orgUnitId, string? displayName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/groups/{id}.</summary>
    Task<SourceResult<bool>> DeleteGroupAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/groups/deleted (contract 1.25, B-19): most recently deleted first.</summary>
    Task<SourceResult<IReadOnlyList<DeletedGroup>>> ListDeletedGroupsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/restore: brings back what the deletion took (contract 1.25).</summary>
    Task<SourceResult<RestoredGroup>> RestoreGroupAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/groups/{id}/permanent: before the 30 days are over.</summary>
    Task<SourceResult<bool>> DeleteGroupPermanentlyAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/owners or DELETE …/owners/{userId}.</summary>
    Task<SourceResult<bool>> ChangeGroupOwnerAsync(string id, string userId, bool add, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/groups/{id}/licenses — SKUs assigned to the group (B-12); members get them from BlueID.</summary>
    Task<SourceResult<IReadOnlyList<string>>> ListGroupLicensesAsync(string id, CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/licenses or DELETE …/licenses/{sku} (B-12).</summary>
    Task<SourceResult<bool>> ChangeGroupLicenseAsync(string id, string sku, bool assign, string? displayName, CancellationToken ct, IReadOnlyList<string>? disabledPlans = null);

    /// <summary>GET /admin/v1/groups/{id}/license-plans (contract 1.54, B-46).</summary>
    Task<SourceResult<IReadOnlyList<GroupLicensePlans>>> ListGroupLicensePlansAsync(string id, CancellationToken ct);

    /// <summary>PUT /admin/v1/groups/{id}/licenses/{sku}: replaces the list of apps the group turns off.</summary>
    Task<SourceResult<IReadOnlyList<GroupLicensePlans>>> SetGroupLicensePlansAsync(string id, string sku, IReadOnlyList<string> disabledPlans, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/subscriptions — SKU, seats bought and used, validity, trial (contract 1.23, request B-11).</summary>
    Task<SourceResult<IReadOnlyList<Subscription>>> ListSubscriptionsAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/users/deleted — soft-deleted people with <c>deletedAt</c>, <c>restoreUntil</c> (contract 1.23, 8.7).</summary>
    Task<SourceResult<IReadOnlyList<DirectoryUser>>> ListDeletedUsersAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/restore (contract 1.23, 8.7).</summary>
    Task<SourceResult<DirectoryUser>> RestoreUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/users/{id}/permanent (contract 1.23, 8.7): cannot be undone.</summary>
    Task<SourceResult<bool>> DeleteUserPermanentlyAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>
    /// POST /admin/v1/users for an admin of some organizational units (contract 1.43, B-35): <c>orgUnitId</c> is required and must be in
    /// their scope, and a password is required. It takes fewer fields than /directory/v1; the others are set afterwards.
    /// </summary>
    Task<SourceResult<DirectoryUser>> CreateUserAsync(CreateDirectoryUser body, CancellationToken ct);

    /// <summary>POST /admin/v1/groups/{id}/aliases, DELETE …/aliases/{address} (contract 1.44, B-36).</summary>
    Task<SourceResult<DirectoryGroup>> ChangeGroupAliasAsync(string id, string address, bool add, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/license-errors (contract 1.45).</summary>
    Task<SourceResult<Page<LicenseError>>> ListLicenseErrorsAsync(string? cursor, int top, CancellationToken ct);

    /// <summary>GET /admin/v1/license-requests, newest first (contract 1.46).</summary>
    Task<SourceResult<IReadOnlyList<LicenseRequest>>> ListLicenseRequestsAsync(string? status, CancellationToken ct);

    /// <summary>POST …/license-requests/{id}/approve (assigns the license at once) or /deny.</summary>
    Task<SourceResult<LicenseRequest>> DecideLicenseRequestAsync(string id, bool approve, string? message, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/aliases (contract 13).</summary>
    Task<SourceResult<bool>> AddAliasAsync(string id, string address, string? displayName, CancellationToken ct);

    /// <summary>DELETE /admin/v1/users/{id}/aliases/{address} (contract 8.7).</summary>
    Task<SourceResult<bool>> RemoveAliasAsync(string id, string address, string? displayName, CancellationToken ct);

    /// <summary>GET /admin/v1/me/admin-access — the caller's own roles, units included (contract 1.42, request B-32).</summary>
    Task<SourceResult<MyAdminAccess>> GetMyAdminAccessAsync(CancellationToken ct);

    /// <summary>GET /admin/v1/users/{id}: 404 for someone outside the units of an admin with a unit-scoped role (contract 8.7).</summary>
    Task<SourceResult<DirectoryUser>> GetUserAsync(string id, CancellationToken ct);

    /// <summary>PATCH /admin/v1/users/{id}. It has no If-Match (8.7), so a changed <c>eTag</c> is looked for first; "" clears a field.</summary>
    Task<SourceResult<DirectoryUser>> PatchUserAsync(string id, string etag, IReadOnlyDictionary<string, object?> changes, AuditInfo audit, CancellationToken ct);

    /// <summary>DELETE /admin/v1/users/{id}: soft delete.</summary>
    Task<SourceResult<bool>> DeleteUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>The person's picture, 96 px (contract 8.4); not found when there is none.</summary>
    Task<SourceResult<PhotoContent>> GetPhotoAsync(string id, CancellationToken ct);

    /// <summary><c>PUT users/{id}/photo</c> (8.7, contract 1.43): base64 of a square PNG or JPEG for each of 48, 96 and 240 px.</summary>
    Task<SourceResult<bool>> SetPhotoAsync(string id, IReadOnlyDictionary<string, string> sizes, CancellationToken ct);

    /// <summary><c>DELETE users/{id}/photo</c> (8.7).</summary>
    Task<SourceResult<bool>> DeletePhotoAsync(string id, CancellationToken ct);

    /// <summary>GET /admin/v1/users/{id}/member-of.</summary>
    Task<SourceResult<Page<DirectoryGroup>>> MemberOfAsync(string id, CancellationToken ct);

    /// <summary>GET /admin/v1/users/{id}/licenses.</summary>
    Task<SourceResult<Page<LicenseAssignment>>> UserLicensesAsync(string id, CancellationToken ct);

    /// <summary>PUT /admin/v1/users/{sub}/manager (contract 13); null removes the manager.</summary>
    Task<SourceResult<bool>> SetManagerAsync(string id, string? managerId, string? displayName, CancellationToken ct);

    /// <summary>GET|PUT /admin/v1/policies/tokens (contract 5.4).</summary>
    Task<SourceResult<JsonElement>> GetPolicyAsync(string kind, CancellationToken ct);

    /// <summary><c>GET /admin/v1/policies/groups</c> (contract 1.28, B-22), with its ETag.</summary>
    Task<SourceResult<GroupPolicyDoc>> GetGroupPolicyAsync(CancellationToken ct);

    /// <summary><c>PUT /admin/v1/policies/groups</c>; a stale <paramref name="ifMatch"/> gets 412 etag_mismatch.</summary>
    Task<SourceResult<GroupPolicyDoc>> PutGroupPolicyAsync(GroupPolicy policy, string? ifMatch, IReadOnlyCollection<string> changed, CancellationToken ct);

    /// <summary><c>GET /admin/v1/groups/{id}/expiration</c> (contract 1.28).</summary>
    Task<SourceResult<GroupExpiration>> GetGroupExpirationAsync(string id, CancellationToken ct);

    /// <summary><c>POST /admin/v1/groups/{id}/renew</c> (contract 1.28).</summary>
    Task<SourceResult<GroupExpiration>> RenewGroupAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>PUT /admin/v1/policies/{kind} (password, mfa, tokens — contract 1.23, B-03) with the whole policy.</summary>
    Task<SourceResult<JsonElement>> PutPolicyAsync(string kind, IReadOnlyDictionary<string, JsonElement> policy, IReadOnlyCollection<string> changed, CancellationToken ct);

    /// <summary>GET /admin/v1/policies/support-access/requests, newest first (contract 1.47, B-39).</summary>
    Task<SourceResult<IReadOnlyList<SupportAccessRequest>>> ListSupportAccessRequestsAsync(CancellationToken ct);

    /// <summary>POST …/policies/support-access/requests/{id}/approve or /deny.</summary>
    Task<SourceResult<SupportAccessRequest>> DecideSupportAccessRequestAsync(string id, bool approve, CancellationToken ct);

    /// <summary>GET /admin/v1/platform/tenants/{id}/support-requests: the same, for the operator.</summary>
    Task<SourceResult<IReadOnlyList<SupportAccessRequest>>> ListTenantSupportRequestsAsync(string tenantId, CancellationToken ct);

    /// <summary>POST …/support-requests/{requestId}/start: opens an approved session; only who asked, once.</summary>
    Task<SourceResult<SupportSessionStart>> StartSupportSessionAsync(string tenantId, string requestId, CancellationToken ct);

    /// <summary>POST /admin/v1/platform/tenants/{id}/support-sessions (contract 9, platform operators).</summary>
    Task<SourceResult<SupportSessionStart>> OpenSupportSessionAsync(string tenantId, string userId, string reason, int minutes, CancellationToken ct);

    /// <summary><c>GET /admin/v1/federation</c> (contract 4.3).</summary>
    Task<SourceResult<FederationSetup>> GetFederationAsync(CancellationToken ct);

    /// <summary><c>GET /admin/v1/provisioning</c> (contract 4.4).</summary>
    Task<SourceResult<ProvisioningSetup>> GetProvisioningAsync(CancellationToken ct);

    /// <summary><c>GET /admin/v1/policies/cross-tenant</c> (contract 4.1, 4.6).</summary>
    Task<SourceResult<CrossTenantPolicy>> GetCrossTenantAsync(CancellationToken ct);

    /// <summary><c>PUT /admin/v1/policies/cross-tenant</c>: the default settings, or one partner's.</summary>
    Task<SourceResult<CrossTenantPolicy>> PutCrossTenantAsync(CrossTenantChange change, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/policies/cross-tenant/partners/{id}</c>: the partner follows the default again.</summary>
    Task<SourceResult<CrossTenantPolicy>> DeleteCrossTenantPartnerAsync(string partnerTenantId, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/enterprise-apps</c> (contract 4.5).</summary>
    Task<SourceResult<EnterpriseApps>> ListEnterpriseAppsAsync(CancellationToken ct);

    /// <summary><c>POST /admin/v1/enterprise-apps/saml</c>, or <c>PUT …/saml/{id}</c> when <paramref name="id"/> is given.</summary>
    Task<SourceResult<SamlApp>> SaveSamlAppAsync(string? id, SamlAppChange change, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/enterprise-apps/saml/{id}</c>.</summary>
    Task<SourceResult<bool>> DeleteSamlAppAsync(string id, string? name, CancellationToken ct);

    /// <summary><c>PUT /admin/v1/enterprise-apps/oidc/{id}/assignment-required</c>.</summary>
    Task<SourceResult<bool>> SetOidcAssignmentRequiredAsync(string id, bool required, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/enterprise-apps/{appId}/assignments</c>.</summary>
    Task<SourceResult<IReadOnlyList<AppAssignment>>> ListAppAssignmentsAsync(string appId, CancellationToken ct);

    /// <summary><c>POST /admin/v1/enterprise-apps/{appId}/assignments</c> — a user or a group (members transitively).</summary>
    Task<SourceResult<AppAssignment>> AssignAppAsync(string appId, string? userId, string? groupId, string? name, CancellationToken ct);

    /// <summary><c>PUT /admin/v1/enterprise-apps/{appId}/provisioning</c> — SCIM push to the app; the token is write-only (null keeps it).</summary>
    Task<SourceResult<bool>> SetAppProvisioningAsync(string appId, string targetUrl, string? token, bool enabled, string? name, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/enterprise-apps/{appId}/provisioning</c>.</summary>
    Task<SourceResult<bool>> RemoveAppProvisioningAsync(string appId, string? name, CancellationToken ct);

    /// <summary><c>POST /admin/v1/enterprise-apps/saml-certificate/rotate</c> — new IdP signing certificate; the old one stays in metadata 30 days.</summary>
    Task<SourceResult<bool>> RotateSamlCertificateAsync(CancellationToken ct);

    /// <summary><c>GET /admin/v1/consents</c>.</summary>
    Task<SourceResult<IReadOnlyList<AppConsent>>> ListConsentsAsync(CancellationToken ct);

    /// <summary><c>POST /admin/v1/consents</c> — admin consent for the whole organization.</summary>
    Task<SourceResult<AppConsent>> GrantConsentAsync(string applicationId, IReadOnlyList<string> scopes, string? name, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/consents/{id}</c>.</summary>
    Task<SourceResult<bool>> RevokeConsentAsync(string id, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/applications/catalog?search=&amp;category=&amp;cursor=</c> (1.35, B-30); a BlueID without it → AwaitingBlueId B-30.</summary>
    Task<SourceResult<Page<CatalogApp>>> ListCatalogAsync(string? search, string? category, string? cursor, CancellationToken ct);

    /// <summary><c>GET /admin/v1/applications/{id}/listing</c> (1.35, B-30).</summary>
    Task<SourceResult<AppListing>> GetAppListingAsync(string applicationId, CancellationToken ct);

    /// <summary><c>PUT /admin/v1/applications/{id}/listing</c>: listing sends the app to review; other than multi-tenant → 422 <c>app_not_multitenant</c>.</summary>
    Task<SourceResult<AppListing>> PutAppListingAsync(string applicationId, AppListingChange change, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/platform/catalog-reviews?status=</c> (platform operators).</summary>
    Task<SourceResult<IReadOnlyList<CatalogReview>>> ListCatalogReviewsAsync(string status, CancellationToken ct);

    /// <summary><c>POST /admin/v1/platform/catalog-reviews/{applicationId}/approve|reject</c>; decided → 409 <c>catalog_review_decided</c>.</summary>
    Task<SourceResult<CatalogReview>> DecideCatalogReviewAsync(string applicationId, bool approve, string? reason, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/applications/blocked</c> (1.34, B-29); a BlueID without it → AwaitingBlueId B-29.</summary>
    Task<SourceResult<IReadOnlyList<BlockedApp>>> ListBlockedAppsAsync(CancellationToken ct);

    /// <summary><c>POST /admin/v1/applications/blocked</c>: block for the tenant (again = new reason); first-party apps → 422 <c>app_not_blockable</c>.</summary>
    Task<SourceResult<BlockedApp>> BlockAppAsync(string applicationId, string? reason, string? name, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/applications/blocked/{applicationId}</c>.</summary>
    Task<SourceResult<bool>> UnblockAppAsync(string applicationId, string? name, CancellationToken ct);

    /// <summary><c>GET /admin/v1/consent-requests?status=</c> (1.33, B-28): newest first, at most 500; a BlueID without it → AwaitingBlueId B-28.</summary>
    Task<SourceResult<IReadOnlyList<ConsentRequest>>> ListConsentRequestsAsync(string? status, CancellationToken ct);

    /// <summary><c>POST /admin/v1/consent-requests/{id}/approve</c>: organization-wide consent with the request's scopes added.</summary>
    Task<SourceResult<ConsentRequest>> ApproveConsentRequestAsync(string id, string? application, CancellationToken ct);

    /// <summary><c>POST /admin/v1/consent-requests/{id}/deny</c>: every pending request for that app is denied with the reason.</summary>
    Task<SourceResult<ConsentRequest>> DenyConsentRequestAsync(string id, string? reason, string? application, CancellationToken ct);

    /// <summary><c>GET /admin/v1/applications/external</c>.</summary>
    Task<SourceResult<IReadOnlyList<ExternalApp>>> ListExternalAppsAsync(CancellationToken ct);

    /// <summary><c>POST /admin/v1/applications/external</c> <c>{ clientId }</c>.</summary>
    Task<SourceResult<ExternalApp>> AddExternalAppAsync(string clientId, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/applications/external/{id}</c>.</summary>
    Task<SourceResult<bool>> RemoveExternalAppAsync(string applicationId, string? name, CancellationToken ct);

    /// <summary><c>DELETE /admin/v1/enterprise-apps/assignments/{id}</c>.</summary>
    Task<SourceResult<bool>> UnassignAppAsync(string assignmentId, string? name, CancellationToken ct);

    /// <summary>GET /admin/v1/platform/tenants (contract 9, platform operators).</summary>
    Task<SourceResult<JsonElement>> ListPlatformTenantsAsync(CancellationToken ct);

    /// <summary>PUT /admin/v1/platform/tenants/{id}/slug (1.80, B-51): the organization's own addresses follow; the old name stays its own.</summary>
    Task<SourceResult<PlatformTenantName>> RenamePlatformTenantAsync(string tenantId, string slug, CancellationToken ct);
}
