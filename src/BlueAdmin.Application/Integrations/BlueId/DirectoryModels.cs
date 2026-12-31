using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlueAdmin.Application.Integrations.BlueId;

// Objects of BlueID /directory/v1 (contract 1.21, section 8.3). Unknown fields are ignored and unknown enum values are kept as
// strings (contract section 1 rules 1–2), so every enum-like field is a string here.

public sealed record UserAddress(string Address, string Type);

public sealed record ResourceInfo(string Kind, int? Capacity, string? Location);

/// <summary>A tenant's subscription to one SKU (BlueID /admin/v1/subscriptions, contract 1.23; seats used are counted by BlueID).</summary>
public sealed record Subscription
{
    public required string Sku { get; init; }
    public string? Resource { get; init; }
    public int Seats { get; init; }
    public int Used { get; init; }
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string? Status { get; init; }
    public bool IsTrial { get; init; }
    public bool ExpiresSoon { get; init; }

    /// <summary>Changes the platform operator has planned, by date (contract 1.50, B-41); null from an older BlueID.</summary>
    public IReadOnlyList<ScheduledChange>? ScheduledChanges { get; init; }

    /// <summary>Apps inside the license that can be turned off one by one (contract 1.54, B-46); empty when it has none, null from an older BlueID.</summary>
    public IReadOnlyList<ServicePlan>? ServicePlans { get; init; }
}

/// <summary>
/// SEATS (<see cref="Seats"/>), SKU (<see cref="ToSku"/>) or END (the subscription's validTo); other kinds may come. FAILED stays, with why,
/// until the operator takes it away.
/// </summary>
public sealed record ScheduledChange(string? Id, string Kind, DateTimeOffset EffectiveAt, int? Seats, string? ToSku, string Status, string? FailureCode);

/// <summary>A person's picture (contract 8.3): null when there is none; the etag changes with the picture.</summary>
public sealed record UserPhoto(string? Etag);

/// <summary>The bytes of a picture and its type.</summary>
public sealed record PhotoContent(byte[] Bytes, string MediaType);

public sealed record DirectoryUser
{
    public required string Id { get; init; }
    public string? TenantId { get; init; }
    public string UserPrincipalName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public string? GivenName { get; init; }
    public string? FamilyName { get; init; }
    public string? Mail { get; init; }
    public IReadOnlyList<UserAddress>? Addresses { get; init; }
    public string? JobTitle { get; init; }
    public string? Department { get; init; }
    public string? Office { get; init; }
    public string? MobilePhone { get; init; }
    public string? BusinessPhone { get; init; }
    public string? EmployeeId { get; init; }
    public string? ManagerId { get; init; }
    public string? OrgUnitId { get; init; }

    /// <summary>(1.30, B-24) Null when the tenant's profile-fields policy has the field off.</summary>
    public string? Pronouns { get; init; }
    public string? NamePronunciation { get; init; }
    public string AccountType { get; init; } = "MEMBER";
    public string? HomeTenantId { get; init; }
    public string? Source { get; init; }
    public string? ExternalId { get; init; }
    public string Status { get; init; } = "ACTIVE";
    public bool AccountEnabled { get; init; } = true;
    public string? Locale { get; init; }
    public string? TimeZone { get; init; }
    public string? UsageLocation { get; init; }
    public IReadOnlyList<string>? Licenses { get; init; }
    public ResourceInfo? Resource { get; init; }
    public UserPhoto? Photo { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public DateTimeOffset? LastSignInAt { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }
    public DateTimeOffset? RestoreUntil { get; init; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    public bool IsGuest => string.Equals(AccountType, "GUEST", StringComparison.Ordinal);
    public bool IsResource => string.Equals(AccountType, "RESOURCE", StringComparison.Ordinal);
}

/// <summary>An admin role BlueID knows (GET /admin/v1/admin-roles, contract 1.23): its own (<c>source = blueid</c>) or declared by a product.</summary>
public sealed record AdminRoleDefinition
{
    public required string Code { get; init; }
    public string Source { get; init; } = "blueid";
    public string? DisplayName { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string> Scopes { get; init; } = [];
    public IReadOnlyList<string> AssignableTo { get; init; } = [];
    public string? ResourceId { get; init; }
    public string? Resource { get; init; }
    public string? Product { get; init; }
}

/// <summary>
/// Who holds a BlueID admin role (GET /admin/v1/admin-role-assignments): a person, or since contract 1.86 a group (no <c>UserId</c>). With both,
/// the person has the role through the group.
/// </summary>
public sealed record AdminRoleAssignment
{
    public required string Id { get; init; }
    public required string Role { get; init; }
    public string? UserId { get; init; }
    public string? UserPrincipalName { get; init; }
    public string Scope { get; init; } = "TENANT";
    public string? OrgUnitId { get; init; }
    public string? GroupId { get; init; }
    public string? GroupName { get; init; }

    /// <summary>Someone of a partner has the role through this relationship (contract 1.87).</summary>
    public string? PartnershipId { get; init; }
    public string? PartnerName { get; init; }
}

/// <summary>A product role held by a person, group or application (GET /admin/v1/app-role-assignments?resourceId=).</summary>
public sealed record AppRoleAssignment
{
    public required string Id { get; init; }
    public required string ResourceId { get; init; }
    public required string Role { get; init; }
    public string? UserId { get; init; }
    public string? GroupId { get; init; }
    public string? ApplicationId { get; init; }
    public string? PrincipalName { get; init; }
}

/// <summary>One sign-in BlueID recorded (GET /admin/v1/sign-in-logs, contract 1.23, B-13).</summary>
public sealed record SignInEntry
{
    public long Id { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string? UserId { get; init; }
    public string? UserPrincipalName { get; init; }
    public string? DisplayName { get; init; }
    public string Result { get; init; } = "";
    public string? FailureCode { get; init; }
    public string? ClientId { get; init; }
    public string? Application { get; init; }
    public string? Resource { get; init; }
    public string? Ip { get; init; }
    public string? UserAgent { get; init; }
    public string? Country { get; init; }
    public bool MfaUsed { get; init; }
}

/// <summary>One entry of BlueID's audit log (GET /admin/v1/audit-logs, contract 1.23, B-13).</summary>
public sealed record BlueIdAuditEntry
{
    public long Id { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string? ActorId { get; init; }
    public string? ActorName { get; init; }
    public string? Ip { get; init; }
    public string Action { get; init; } = "";
    public string Result { get; init; } = "";
    public string? Entity { get; init; }
    public string? EntityId { get; init; }
}

/// <summary>Someone in a BlueID report (PersonRef, contract 1.23).</summary>
public sealed record PersonRef
{
    public required string Id { get; init; }
    public string? UserPrincipalName { get; init; }
    public string? DisplayName { get; init; }
    public DateTimeOffset? LastSignInAt { get; init; }
}

/// <summary>GET /admin/v1/reports/failed-sign-ins: people with failed sign-ins in the period.</summary>
public sealed record FailedSignIns
{
    public string? UserId { get; init; }
    public string? UserPrincipalName { get; init; }
    public int Failures { get; init; }
    public DateTimeOffset Last { get; init; }
    public int DistinctIps { get; init; }
}

/// <summary>GET /admin/v1/reports/mfa-coverage: members with and without multifactor authentication.</summary>
public sealed record MfaCoverage
{
    public int Members { get; init; }
    public int WithMfa { get; init; }
    public double Percent { get; init; }
    public bool Required { get; init; }
    public IReadOnlyList<PersonRef> Without { get; init; } = [];
}

/// <summary>GET /admin/v1/reports/application-usage (contract 1.58, B-50): one application, how many different people opened it and when it last ran on its own.</summary>
public sealed record ApplicationUse
{
    public required string ClientId { get; init; }
    public string? Name { get; init; }
    public string? Kind { get; init; }
    public int People { get; init; }
    public DateTimeOffset? LastUsedAt { get; init; }
    public DateTimeOffset? LastOwnUseAt { get; init; }
    public int Refused { get; init; }
}

/// <summary>GET /admin/v1/reports/authentication-methods (contract 1.58, B-50): which second steps members have, and use.</summary>
public sealed record AuthenticationMethods
{
    public int Members { get; init; }
    public int PhishingResistant { get; init; }
    public int None { get; init; }
    public IReadOnlyList<MethodUse> Methods { get; init; } = [];
}

public sealed record MethodUse(string Method, int People, int UsedRecently);

/// <summary>A group to create (BlueID CreateGroup, contract 1.23).</summary>
public sealed record NewGroup(string DisplayName, string Type, string? Description, string? Mail, string Membership, string? DynamicRule, string? Visibility, string? OrgUnitId = null, bool? AllowGuests = null,
    bool IsAssignableToRole = false);

/// <summary>A deleted group BlueID keeps for 30 days (contract 1.25, B-19).</summary>
public sealed record DeletedGroup
{
    public required string Id { get; init; }
    public string DisplayName { get; init; } = "";
    public string? Description { get; init; }
    public string? Mail { get; init; }
    public string? Type { get; init; }
    public string? Membership { get; init; }
    public string? Source { get; init; }
    public DateTimeOffset? DeletedAt { get; init; }
    public DateTimeOffset? RestoreUntil { get; init; }
}

/// <summary>A restored group; nestings that would now loop or go too deep are left out (contract 1.25).</summary>
public sealed record RestoredGroup(DirectoryGroup Group, IReadOnlyList<string> SkippedNestings);

/// <summary>Group naming rules (contract 1.28, B-22): BlueID adds the prefix and suffix and refuses blocked words.</summary>
public sealed record GroupNaming(string? Prefix, string? Suffix, IReadOnlyList<string>? BlockedWords);

/// <summary>Group expiry (contract 1.28, B-22); <c>Since</c> is read-only (last change of this part).</summary>
public sealed record GroupExpirationPolicy(bool Enabled, int Days, string AppliesTo, IReadOnlyList<string>? GroupIds, DateTimeOffset? Since = null);

public sealed record GroupPolicy(GroupNaming Naming, GroupExpirationPolicy Expiration);

/// <summary>The group policy with BlueID's version for If-Match.</summary>
public sealed record GroupPolicyDoc(GroupPolicy Policy, string? ETag);

/// <summary>A group's expiry (contract 1.28): <c>Covered</c> = false when the policy does not apply to it.</summary>
public sealed record GroupExpiration(string GroupId, bool Covered, DateTimeOffset? ExpiresAt, DateTimeOffset? RenewedAt);

public sealed record DirectoryGroup
{
    public required string Id { get; init; }
    public string DisplayName { get; init; } = "";
    public string? Description { get; init; }
    public string? Mail { get; init; }

    /// <summary>The primary address, then the others (contract 1.44, 8.7). Null from a BlueID before 1.44: it has no extra addresses.</summary>
    public IReadOnlyList<UserAddress>? Addresses { get; init; }

    /// <summary>SECURITY | DISTRIBUTION | MAIL_SECURITY | COLLABORATION (contract 1.84, B-59; extensible).</summary>
    public string Type { get; init; } = "SECURITY";

    /// <summary>ASSIGNED | DYNAMIC.</summary>
    public string Membership { get; init; } = "ASSIGNED";
    public string? DynamicRule { get; init; }
    public string? Visibility { get; init; }

    /// <summary>The unit whose admins manage the group (contract 1.48, B-40); null: none, or a BlueID before 1.48.</summary>
    public string? OrgUnitId { get; init; }

    /// <summary>Guests may be added (contract 1.84); null for the other kinds of group.</summary>
    public bool? AllowGuests { get; init; }

    /// <summary>The organization lets guests reach what is in the group, whatever AllowGuests says (contract 1.89, B-61); null for the other kinds, or a BlueID before 1.89.</summary>
    public bool? GuestAccess { get; init; }

    /// <summary>Made to hold admin roles (contract 1.86, B-57); set when it is created and never changed.</summary>
    public bool IsAssignableToRole { get; init; }
    public string? Source { get; init; }
    public string? ExternalId { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}

public sealed record GroupMember(string Type, string Id, string? DisplayName, string? Mail);

/// <summary>A link one member may use once to become the owner of a group nobody owns. Whoever has it can only use it as that member; never logged.</summary>
public sealed record OwnerClaimLink(string UserId, string Url, DateTimeOffset ExpiresAt);

/// <summary>Someone BlueID made no link for: not_member, not_eligible, declined (in the last 90 days), out_of_scope, or a code added later.</summary>
public sealed record OwnerClaimSkip(string UserId, string? Code);

/// <summary>POST …/groups/{id}/owner-claims (contract 1.53, B-45).</summary>
public sealed record OwnerClaims(IReadOnlyList<OwnerClaimLink>? Links, IReadOnlyList<OwnerClaimSkip>? Skipped);

/// <summary>A domain as /admin/v1/domains gives it (contract 1.23, B-03): with its id and the TXT value that proves ownership.</summary>
public sealed record AdminDomain
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? UnicodeName { get; init; }
    public bool Verified { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public bool IsDefault { get; init; }

    /// <summary>Given by the platform, no DNS needed (contract 1.55, B-48).</summary>
    public bool IsPlatform { get; init; }

    /// <summary>The platform domain the organization always keeps.</summary>
    public bool IsFallback { get; init; }
    public bool Federated { get; init; }
    public string? VerificationRecord { get; init; }
    public IReadOnlyList<string>? SupportedServices { get; init; }
}

/// <summary>GET /admin/v1/domains/{id}/usage: people and addresses on the domain (it cannot go while used).</summary>
public sealed record DomainUsage(int Users, int Addresses);

public sealed record DirectoryDomain
{
    public required string Name { get; init; }
    public string? UnicodeName { get; init; }
    public bool Verified { get; init; }
    public DateTimeOffset? VerifiedAt { get; init; }
    public bool IsDefault { get; init; }
    public bool Federated { get; init; }

    /// <summary>(1.21) ["email"] = mail of the domain at Blue products; [] = identity only. Unknown values are ignored.</summary>
    public IReadOnlyList<string>? SupportedServices { get; init; }
}

/// <summary>GET /admin/v1/guests: a guest with its invitation and when its access ends (contract 1.23).</summary>
public sealed record Guest
{
    public required string Id { get; init; }
    public string? Mail { get; init; }
    public string DisplayName { get; init; } = "";
    public string? InvitationState { get; init; }
    public string? HomeTenantName { get; init; }
    public DateTimeOffset? ExpiresAt { get; init; }
    public DateTimeOffset? LastSignInAt { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public bool EmailCodeGuest { get; init; }
}

public sealed record SeatUse(string Sku, int Seats, int Used);

/// <summary>GET /admin/v1/overview (contract 1.23): the tenant's identity figures for the home page.</summary>
public sealed record TenantOverview
{
    public string? Name { get; init; }
    public int Members { get; init; }
    public int Guests { get; init; }
    public int Disabled { get; init; }
    public int Groups { get; init; }
    public int Domains { get; init; }
    public int VerifiedDomains { get; init; }
    public double MfaPercent { get; init; }
    public int SignInsLast7Days { get; init; }
    public int FailedSignInsLast7Days { get; init; }
    public int ExpiringSecrets { get; init; }
    public IReadOnlyList<SeatUse>? Licences { get; init; }
}

/// <summary>Address and technical contact of the organization (/admin/v1/tenant, contract 1.23).</summary>
public sealed record TenantProfile
{
    public string? Street { get; init; }
    public string? City { get; init; }
    public string? Region { get; init; }
    public string? PostalCode { get; init; }
    public string? Country { get; init; }
    public string? Phone { get; init; }
    public string? TechnicalContactName { get; init; }
    public string? TechnicalContactEmail { get; init; }

    /// <summary>(1.30, B-25) The organization's own help desk, shown by every Blue app. Not sent in a PATCH keeps it; <c>{}</c> clears it.</summary>
    public TenantHelpdesk? Helpdesk { get; init; }
}

public sealed record TenantHelpdesk
{
    public string? Title { get; init; }
    public string? Phone { get; init; }
    public string? Email { get; init; }
    public string? Url { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Title is null && Phone is null && Email is null && Url is null;
}

/// <summary>GET /admin/v1/tenant.</summary>
public sealed record TenantSettings
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Slug { get; init; }
    public string? DefaultLocale { get; init; }
    public string? DefaultTimeZone { get; init; }
    public string? Status { get; init; }
    public string? Type { get; init; }
    public bool UsersMayConsent { get; init; }
    public TenantProfile? Profile { get; init; }

    /// <summary>(1.30, B-25) Where the tenant's data lives; read-only.</summary>
    public string? DataRegion { get; init; }
}

/// <summary>PATCH /admin/v1/tenant: null leaves a field as it is.</summary>
public sealed record TenantChange(string? Name, string? DefaultLocale, string? DefaultTimeZone, bool? UsersMayConsent, TenantProfile? Profile);

/// <summary>GET|PUT /admin/v1/branding: what people see on BlueID's sign-in page.</summary>
public sealed record TenantBranding
{
    public string? DisplayName { get; init; }
    public string? AccentColor { get; init; }
    public string? SignInMessage { get; init; }
    public string? TermsUrl { get; init; }
    public string? PrivacyUrl { get; init; }
    public bool HasLogo { get; init; }
    public int LogoVersion { get; init; }
    public bool HasBackground { get; init; }
    public int BackgroundVersion { get; init; }

    /// <summary>A logo for dark backgrounds (contract 1.51, B-43); null from an older BlueID.</summary>
    public bool? HasDarkLogo { get; init; }
}

public sealed record ThemeGroup(string Id, string? DisplayName);

/// <summary>GET /admin/v1/branding/themes (contract 1.51): the color and logos the people of some groups get in the Blue apps; the first that fits wins.</summary>
public sealed record BrandingTheme(string Id, string Name, string? AccentColor, IReadOnlyList<ThemeGroup> Groups, bool HasLogo, bool HasDarkLogo);

public sealed record BrandingChange(string? DisplayName, string? AccentColor, string? SignInMessage, string? TermsUrl, string? PrivacyUrl);

public sealed record DirectoryTenant(string Id, string Name, string? DefaultLocale, string? DefaultTimeZone, string? DataRegion, string? Status);

public sealed record OrgUnit(string Id, string? ParentId, string Name);

/// <summary>An assignment that gives the person nothing now (contract 1.45, B-37). No group: assigned directly. Worked out when asked, never stored.</summary>
public sealed record LicenseError(string UserId, string? UserPrincipalName, string? DisplayName, string Sku, string? GroupId, string? GroupName, string Code, DateTimeOffset? Since);

/// <summary>
/// A platform operator's request to open a support session (contract 1.47, B-39): PENDING, APPROVED, DENIED or EXPIRED (12 hours after it
/// was sent and never opened). <see cref="StartedAt"/>: the session was opened.
/// </summary>
public sealed record SupportAccessRequest(string Id, string UserId, string? UserPrincipalName, string? OperatorName, string? Reason, int Minutes, DateTimeOffset RequestedAt,
    DateTimeOffset ExpiresAt, string Status, DateTimeOffset? DecidedAt, DateTimeOffset? StartedAt);

/// <summary>A support session that can be opened now (<see cref="Url"/>, once, in the operator's browser), or the request the organization must approve first.</summary>
public sealed record SupportSessionStart(string? Url, DateTimeOffset? EndsAt, SupportAccessRequest? Request);

/// <summary>A person's request for a license from BlueID's "My account" (contract 1.46, B-38): PENDING, APPROVED or DENIED.</summary>
public sealed record LicenseRequest(string Id, string UserId, string? UserPrincipalName, string? DisplayName, string Sku, string? Reason, DateTimeOffset RequestedAt,
    string Status, DateTimeOffset? DecidedAt, string? DecisionMessage);

public sealed record LicenseAssignment(string Sku, string? Resource, IReadOnlyList<string>? AssignedVia)
{
    /// <summary>The license's apps and whether any of its assignments turns them on (contract 1.54, B-46); null from an older BlueID.</summary>
    public IReadOnlyList<LicensePlan>? Plans { get; init; }

    /// <summary>What the direct assignment turns off; null without a direct assignment.</summary>
    public IReadOnlyList<string>? DisabledPlans { get; init; }
}

/// <summary>An app inside a license (contract 1.54, B-46).</summary>
public sealed record ServicePlan(string Id, string Name);

public sealed record LicensePlan(string Id, string Name, bool Enabled);

/// <summary>A group's license with its apps and those the group turns off.</summary>
public sealed record GroupLicensePlans(string Sku, IReadOnlyList<ServicePlan>? Plans, IReadOnlyList<string>? DisabledPlans);

/// <summary>Domains the platform gives out (contract 1.55, B-48): <c>{name}.{Suffix}</c>; no suffix = it gives none.</summary>
public sealed record PlatformDomainInfo(string? Suffix, int Max, int Used);

public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor, long? Count = null)
{
    /// <summary>Set by BlueAdmin on a list it gathered itself: there were more people than it reads.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Truncated { get; init; }
}

/// <summary>Query of GET /directory/v1/users (contract 8.2).</summary>
public sealed record UserQuery
{
    public string? Filter { get; init; }
    public string? Select { get; init; }
    public string? OrderBy { get; init; }
    public int Top { get; init; } = 100;
    public string? Cursor { get; init; }
    public bool Count { get; init; }

    /// <summary>
    /// Only people without a licence of this resource (contract 1.90, B-62). /directory/v1 only, and a BlueID before 1.90 answers with everyone,
    /// so the caller still looks at each person's licences.
    /// </summary>
    public string? WithoutLicense { get; init; }

    /// <summary>Groups only (contract 1.90, B-62). A BlueID before 1.90 answers with every group, so the caller still reads the owners.</summary>
    public bool? HasOwner { get; init; }
}

/// <summary>
/// Body of <c>POST /directory/v1/users</c> (contract 8.4, 8.6). BlueID leaves out without a word what it does not know there: before contract
/// 1.90 that is office, mobile phone and usage location too, which then go in a PATCH after it; the manager and the unit go through /admin/v1.
/// </summary>
public sealed record CreateDirectoryUser
{
    public required string UserPrincipalName { get; init; }
    public required string DisplayName { get; init; }

    /// <summary>First password (contract 8.4); without one the person cannot sign in with a password yet.</summary>
    public string? Password { get; init; }
    public bool? MustChangePassword { get; init; }
    public string? GivenName { get; init; }
    public string? FamilyName { get; init; }
    public string? JobTitle { get; init; }
    public string? Department { get; init; }
    public string? Office { get; init; }
    public string? MobilePhone { get; init; }
    public string? UsageLocation { get; init; }

    /// <summary>Only for <c>POST /admin/v1/users</c>, by an admin of some units.</summary>
    public string? OrgUnitId { get; init; }
    public string AccountType { get; init; } = "MEMBER";
    public ResourceInfo? Resource { get; init; }
}

/// <summary>Filter language helpers (contract 8.2: strings in double quotes).</summary>
public static class DirectoryFilter
{
    public static string Quote(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}

/// <summary><c>GET /admin/v1/enterprise-apps</c> (contract 4.5, 1.10/1.21): BlueID as SAML IdP, SAML apps and the tenant's OIDC apps.</summary>
public sealed record EnterpriseApps(SamlIdp Idp, IReadOnlyList<SamlApp> Saml, IReadOnlyList<OidcApp> Oidc);

public sealed record SamlIdp(string EntityId, string SsoUrl, string MetadataUrl, string? SloUrl, IReadOnlyList<SamlCertificate>? Certificates);

public sealed record SamlCertificate(string Thumbprint, DateTimeOffset NotAfter, bool Active);

public sealed record AppCertificate(string Thumbprint, string? Subject, DateTimeOffset NotAfter);

public sealed record SamlAttribute(string Name, string Value);

public sealed record OutboundProvisioning(string? TargetUrl, bool Enabled, DateTimeOffset? LastRunAt);

public sealed record SamlApp(
    string Id, string Name, string EntityId, string AcsUrl, string? NameIdFormat, IReadOnlyList<SamlAttribute>? Attributes,
    bool AssignmentRequired, bool Enabled, int Assignments, OutboundProvisioning? Provisioning, string? LaunchUrl, string? SloUrl,
    AppCertificate? SigningCertificate, AppCertificate? EncryptionCertificate, string? EncryptionMethod);

public sealed record OidcApp(string Id, string Name, string ClientId, bool AssignmentRequired, int Assignments, OutboundProvisioning? Provisioning);

/// <summary>A grant of scopes to an app: by one person (<c>UserId</c>) or for the whole organization (null — admin consent).</summary>
public sealed record AppConsent(string Id, string ApplicationId, string Application, string? UserId, string? UserPrincipalName, IReadOnlyList<string> Scopes, DateTimeOffset GrantedAt);

/// <summary>Who asked for an admin consent (contract 1.33, B-28).</summary>
/// <summary>Who asked (contract 1.33, 13.9): <c>UserPrincipalName</c> is null once the person was purged.</summary>
public sealed record ConsentRequester(string UserId, string? UserPrincipalName);

/// <summary>
/// A person's request for an app's scopes when people may not consent themselves (contract 1.33, B-28): PENDING, APPROVED or DENIED.
/// <c>DecidedBy</c> is the deciding admin's user id.
/// </summary>
public sealed record ConsentRequest(
    string Id, string ApplicationId, string Application, string? Publisher, IReadOnlyList<string> Scopes, ConsentRequester RequestedBy, string? Reason,
    DateTimeOffset RequestedAt, string Status, DateTimeOffset? DecidedAt, string? DecidedBy, string? DecisionReason);

/// <summary>
/// An app in the platform's catalog (contract 1.35, B-30): another publisher's multi-tenant app a platform operator approved.
/// <paramref name="AdminConsentScopes"/> are the scopes only an administrator may grant; <paramref name="Added"/>, <paramref name="Blocked"/>
/// and <paramref name="Consented"/> describe it in the caller's organization.
/// </summary>
public sealed record CatalogApp(
    string ApplicationId, string ClientId, string Application, string Publisher, string? PublisherDomain, bool VerifiedPublisher,
    string? Description, string Category, string? LogoUrl, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl,
    IReadOnlyList<string> Scopes, IReadOnlyList<string> AdminConsentScopes, bool Added, bool Blocked, bool Consented);

/// <summary>The catalog listing of one of the organization's own multi-tenant apps (B-30). <paramref name="Status"/>: PENDING_REVIEW, LISTED, REJECTED or null (never submitted).</summary>
/// <paramref name="Visible"/>: other organizations see an approved version right now (it stays while a change waits for review).
public sealed record AppListing(
    bool Listed, string? Status, string? ReviewReason, string? Description, string? Category, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl,
    DateTimeOffset? SubmittedAt = null, DateTimeOffset? ReviewedAt = null, bool Visible = false);

/// <summary>What a publisher submits for the catalog (B-30).</summary>
public sealed record AppListingChange(bool Listed, string? Description, string? Category, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl);

/// <summary>The last approved version of a listing, so the reviewer sees what changed (B-30).</summary>
public sealed record CatalogListingFields(
    string? Application, string? Publisher, string? Description, string? Category, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl,
    IReadOnlyList<string>? Scopes, IReadOnlyList<string>? RedirectUris);

/// <summary>A listing waiting for (or decided by) a platform operator (B-30).</summary>
public sealed record CatalogReview(
    string ApplicationId, string ClientId, string Application, string Publisher, string PublisherTenantId, string? PublisherDomain, bool VerifiedPublisher,
    string? Description, string Category, string? LogoUrl, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl, IReadOnlyList<string> Scopes,
    IReadOnlyList<string> RedirectUris, DateTimeOffset SubmittedAt, string Status, string? ReviewReason, CatalogListingFields? Previous);

/// <summary>An app blocked for the whole organization (contract 1.34, B-29): nobody signs in to it; consents and assignments are kept.</summary>
public sealed record BlockedApp(string ApplicationId, string Application, string? Publisher, DateTimeOffset BlockedAt, string? BlockedBy, string? Reason);

/// <summary>A multi-tenant app of another publisher the organization added (contract 1.18, BUG-063).</summary>
public sealed record ExternalApp(string ApplicationId, string ClientId, string Name, string? Publisher, DateTimeOffset AddedAt);

public sealed record AppAssignment(string Id, string? UserId, string? UserPrincipalName, string? GroupId, string? GroupName);

/// <summary>Body of <c>POST|PUT /admin/v1/enterprise-apps/saml</c>; single logout URL and certificates: null keeps, "" removes.</summary>
public sealed record SamlAppChange(
    string Name, string? EntityId, string? AcsUrl, string? NameIdFormat, IReadOnlyList<SamlAttribute>? Attributes, bool AssignmentRequired, bool Enabled,
    string? MetadataXml, string? SloUrl, string? SigningCertificate, string? EncryptionCertificate, string? EncryptionMethod);

/// <summary>
/// Cross-tenant settings (contract 4.1, 4.6): guests in/out, trust of the other organization's MFA, external access and direct connect.
/// In <c>default</c> every value is set; for a partner a null product value follows the default.
/// </summary>
public sealed record CrossTenantSettings(
    bool InboundAllowed, bool InboundTrustMfa, bool OutboundAllowed,
    bool? ExternalAccessInbound, bool? ExternalAccessOutbound, bool? DirectConnectInbound, bool? DirectConnectOutbound);

public sealed record CrossTenantPartner(string TenantId, string Name, CrossTenantSettings Settings);

public sealed record CrossTenantPolicy(CrossTenantSettings Default, IReadOnlyList<CrossTenantPartner> Partners);

/// <summary>Body of <c>PUT /admin/v1/policies/cross-tenant</c>: the default (no partner) or one partner by id or domain.</summary>
public sealed record CrossTenantChange(
    string? PartnerTenantId, string? PartnerDomain, bool InboundAllowed, bool InboundTrustMfa, bool OutboundAllowed,
    bool? ExternalAccessInbound, bool? ExternalAccessOutbound, bool? DirectConnectInbound, bool? DirectConnectOutbound);

/// <summary><c>GET /admin/v1/federation</c> (contract 4.3): identity providers people of some domains sign in with.</summary>
public sealed record FederationSetup(IReadOnlyList<IdentityProvider> Providers);

public sealed record IdentityProvider(
    string Id, string Name, string Type, bool Enabled, bool JitProvisioning, bool TrustMfa, IReadOnlyList<string>? Domains,
    IReadOnlyList<AppCertificate>? Certificates);

/// <summary>
/// <c>GET /admin/v1/connection-health</c> (contract 13.46): <c>AGENT</c>, <c>APP_PROVISIONING</c> or <c>LOG_STREAM</c> that is <c>SILENT</c> or <c>FAILING</c>;
/// other values can appear.
/// </summary>
public sealed record ConnectionProblem(string Kind, string Id, string? Name, string Problem, DateTimeOffset? Since);

/// <summary>Answer of <c>PUT /admin/v1/platform/tenants/{id}/slug</c> (contract 13.53).</summary>
public sealed record PlatformTenantRename(PlatformTenantSummary Tenant, IReadOnlyList<string>? FormerSlugs);

public sealed record PlatformTenantSummary(string Id, string Name, string Slug);

/// <summary>The short name of an organization and the ones it had, oldest first (contract 13.53).</summary>
public sealed record PlatformTenantName(string Id, string Name, string Slug, IReadOnlyList<string>? FormerSlugs);

/// <summary><c>GET /admin/v1/provisioning</c> (contract 4.4): SCIM clients and sync agents that push people into the tenant.</summary>
public sealed record ProvisioningSetup(IReadOnlyList<ProvisioningClient> Clients, string? ScimBaseUrl);

public sealed record ProvisioningClient(
    string Id, string Name, string Kind, bool Enabled, bool Online, DateTimeOffset? LastUsedAt, DateTimeOffset CreatedAt, System.Text.Json.JsonElement? LastSyncReport);
