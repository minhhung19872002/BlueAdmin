using System.Collections.Concurrent;

namespace BlueAdmin.IntegrationTests.Fakes;

// Test-only data of the fake BlueID (contract 1.21 objects). Never used outside tests.

public sealed class FakeUser
{
    /// <summary>Apps the direct assignment turns off, by SKU (contract 1.54).</summary>
    public Dictionary<string, string[]> DisabledPlans { get; } = [];
    public string Id { get; init; } = Guid.NewGuid().ToString("D");
    public required string TenantId { get; init; }
    public required string Upn { get; set; }
    public required string DisplayName { get; set; }
    public string? GivenName { get; set; }
    public string? FamilyName { get; set; }
    public string? JobTitle { get; set; }

    /// <summary>(1.30, B-24) Only when the tenant's profile-fields policy turns the field on.</summary>
    public string? Pronouns { get; set; }
    public string? NamePronunciation { get; set; }
    public string? Department { get; set; }
    public string? Office { get; set; }
    public string? MobilePhone { get; set; }
    public string? EmployeeId { get; set; }
    public string? ManagerId { get; set; }

    /// <summary>Picture (contract 8.3, 8.4) and its type.</summary>
    public (byte[] Bytes, string Type)? Photo { get; set; }

    /// <summary>What PUT users/{id}/photo stored, by size (contract 1.43).</summary>
    public Dictionary<string, byte[]> PhotoSizes { get; set; } = [];
    public string? OrgUnitId { get; set; }
    public string AccountType { get; set; } = "MEMBER";

    /// <summary>Contract 8.3: LOCAL, SCIM, LDAP_SYNC or JIT.</summary>
    public string Source { get; set; } = "LOCAL";
    public string Status { get; set; } = "ACTIVE";
    public bool AccountEnabled { get; set; } = true;
    public string Locale { get; set; } = "en";
    public string TimeZone { get; set; } = "UTC";
    public string? UsageLocation { get; set; } = "VN";
    public List<string> Licenses { get; } = [];

    /// <summary>BlueID admin role codes (claim bid_admin_roles, request B-05).</summary>
    public List<string> AdminRoles { get; } = [];

    /// <summary>Admin roles over one organisational unit only (scope ORG_UNIT); not in bid_admin_roles, which is tenant-wide.</summary>
    public List<(string Role, string OrgUnitId)> ScopedAdminRoles { get; } = [];

    /// <summary>Contract 1.87: works in <see cref="TenantId"/> for a partner (relationship, partner's tenant, its name).</summary>
    public (string Id, string TenantId, string Name)? Partner { get; set; }

    /// <summary>Other addresses (POST /admin/v1/users/{id}/aliases).</summary>
    public List<string> Aliases { get; } = [];

    /// <summary>Times MFA was reset, and the last password set by an admin (fake BlueID /admin/v1).</summary>
    public int MfaResets { get; set; }
    public string? AdminSetPassword { get; set; }
    public bool MustChangePassword { get; set; }

    /// <summary>App roles per product resource (claim roles of that resource).</summary>
    public Dictionary<string, List<string>> AppRoles { get; } = [];

    public string? ResourceKind { get; set; }
    public int? Capacity { get; set; }
    public string? Location { get; set; }
    public string? BusinessPhone { get; set; }

    /// <summary>Guests: invitation state and when access ends (/admin/v1/guests, contract 1.23).</summary>
    public string InvitationState { get; set; } = "ACCEPTED";
    public DateTimeOffset? GuestExpiresAt { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset? LastSignInAt { get; set; }
    public int Version { get; set; } = 1;
    public string ETag => "W/\"" + Version + "\"";
}

public sealed class FakeTheme
{
    public string Id { get; } = Guid.NewGuid().ToString("D");
    public required string Name { get; set; }
    public required string AccentColor { get; set; }
    public List<string> GroupIds { get; set; } = [];
    public bool HasLogo { get; set; }
    public bool HasDarkLogo { get; set; }
}

public sealed class FakeGroup
{
    /// <summary>Apps the group turns off, by SKU (contract 1.54).</summary>
    public Dictionary<string, string[]> DisabledPlans { get; } = [];
    public string Id { get; init; } = Guid.NewGuid().ToString("D");
    public required string TenantId { get; init; }
    public required string DisplayName { get; set; }
    public string Type { get; set; } = "SECURITY";
    public string Membership { get; set; } = "ASSIGNED";
    public string? Mail { get; set; }
    public string Visibility { get; set; } = "PUBLIC";
    public string? Description { get; set; }
    public string? DynamicRule { get; set; }
    public List<string> Licenses { get; } = [];
    public Dictionary<string, List<string>> AppRoles { get; } = [];
    public List<(string Type, string Id)> Members { get; } = [];
    public List<string> Owners { get; } = [];

    /// <summary>BlueID answers 500 for this group's owners.</summary>
    public bool OwnersBroken { get; set; }

    /// <summary>Contract 1.48: the unit whose admins manage the group.</summary>
    public string? OrgUnitId { get; set; }

    /// <summary>Contract 1.84: collaboration groups only.</summary>
    public bool AllowGuests { get; set; }

    /// <summary>The organization's setting (contract 1.89), written to its groups when it is saved.</summary>
    public bool GuestAccess { get; set; } = true;

    /// <summary>Contract 1.86: made to hold admin roles, and those it holds.</summary>
    public bool RoleAssignable { get; set; }
    public List<string> AdminRoles { get; } = [];

    /// <summary>Extra addresses (contract 1.44).</summary>
    public List<string> Aliases { get; } = [];
}

/// <summary>A support session that waits for the organization (contract 1.47).</summary>
public sealed class FakeSupportRequest
{
    public string Id { get; } = Guid.NewGuid().ToString("D");
    public required string TenantId { get; init; }
    public required string UserId { get; init; }
    public required string OperatorId { get; init; }
    public string Reason { get; init; } = "";
    public int Minutes { get; init; }
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
    public string Status { get; set; } = "PENDING";
    public DateTimeOffset? DecidedAt { get; set; }
    public DateTimeOffset? StartedAt { get; set; }
}

/// <summary>GET /admin/v1/license-requests (contract 1.46).</summary>
public sealed class FakeLicenseRequest
{
    public string Id { get; } = Guid.NewGuid().ToString("D");
    public required string UserId { get; init; }
    public required string Sku { get; init; }
    public string Reason { get; init; } = "";
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
    public string Status { get; set; } = "PENDING";
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionMessage { get; set; }
}

public sealed class FakeTenant
{
    public required string Id { get; init; }
    public required string Name { get; set; }

    /// <summary>Contract 1.80; unset = the id.</summary>
    public string? Slug { get; set; }
    public List<string> FormerSlugs { get; } = [];
    public string DefaultLocale { get; set; } = "en";
    public string DefaultTimeZone { get; set; } = "Asia/Ho_Chi_Minh";
    public bool UsersMayConsent { get; set; }

    /// <summary>/admin/v1/tenant profile and /admin/v1/branding (contract 1.23), as BlueID returns them.</summary>
    public System.Text.Json.Nodes.JsonObject Profile { get; set; } = [];
    public System.Text.Json.Nodes.JsonObject Branding { get; } = new() { ["hasLogo"] = false, ["logoVersion"] = 0, ["hasBackground"] = false, ["backgroundVersion"] = 0, ["hasDarkLogo"] = false, ["darkLogoVersion"] = 0 };

    /// <summary>Themes per group, in order of precedence (contract 1.51).</summary>
    public List<FakeTheme> Themes { get; } = [];

    /// <summary>False: a BlueID before contract 1.51.</summary>
    public bool ThemesSupported { get; set; } = true;
    public List<(string Name, bool IsDefault, string[] Services)> Domains { get; } = [];

    /// <summary>Domains the platform gave (contract 1.55); the first one becomes the fallback.</summary>
    public HashSet<string> PlatformDomains { get; } = [];
    public string? FallbackDomain { get; set; }

    /// <summary>Apps inside a SKU: id → name (contract 1.54).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, (string Id, string Name)[]> ServicePlans { get; } = new();

    /// <summary>Domains added but not verified yet (/admin/v1, contract 1.23): name → services.</summary>
    public Dictionary<string, string[]> UnverifiedDomains { get; } = [];

    /// <summary>SKU → purchased seats.</summary>
    public Dictionary<string, int> Seats { get; } = [];
    /// <summary>A subscription status other than ACTIVE (SUSPENDED, EXPIRED) for a SKU, as BlueID reports it.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, string> SubscriptionStatus { get; } = new();

    /// <summary>Planned changes of a SKU as GET subscriptions answers them (contract 1.50).</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<string, object[]> ScheduledChanges { get; } = new();
}

/// <summary>The fake BlueID's state, shared with tests to arrange and assert.</summary>
public sealed class FakeDirectoryData
{
    public ConcurrentDictionary<string, FakeTenant> Tenants { get; } = new();
    public ConcurrentDictionary<string, FakeUser> Users { get; } = new();
    public ConcurrentDictionary<string, FakeGroup> Groups { get; } = new();

    /// <summary>Organisational units (/admin/v1/org-units, /directory/v1/orgUnits): id → (tenant, parent, name).</summary>
    public ConcurrentDictionary<string, FakeOrgUnit> OrgUnits { get; } = new();

    /// <summary>False: a BlueID before contract 1.52.</summary>
    public bool ProfileCardSupported { get; set; } = true;

    /// <summary>False: a BlueID before contract 1.53, without links for the members of groups nobody owns.</summary>
    public bool OwnerClaimsSupported { get; set; } = true;
    public bool OwnRequestProcessSupported { get; set; } = true;

    /// <summary>What platform domains end with; null = the platform gives none (contract 1.55).</summary>
    public string? PlatformSuffix { get; set; }

    /// <summary>The license object of /users/{id}/licenses: an app is on when any assignment turns it on (contract 1.54).</summary>
    internal object LicenseJson(FakeUser u, string sku, string? resource) => new
    {
        sku, resource, assignedVia = new[] { "direct" }, disabledPlans = u.DisabledPlans.GetValueOrDefault(sku, []),
        plans = Tenants[u.TenantId].ServicePlans.GetValueOrDefault(sku, []).Select(p => new { id = p.Id, name = p.Name, enabled = !u.DisabledPlans.GetValueOrDefault(sku, []).Contains(p.Id) }),
    };

    /// <summary>The ids in <c>disabledPlans</c>, or null when the SKU does not declare one of them.</summary>
    internal string[]? DisabledPlans(string tenantId, string sku, System.Text.Json.JsonElement body)
    {
        var ids = body.TryGetProperty("disabledPlans", out var d) && d.ValueKind == System.Text.Json.JsonValueKind.Array ? d.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
        return ids.All(i => Tenants[tenantId].ServicePlans.GetValueOrDefault(sku, []).Any(p => p.Id == i)) ? ids : null;
    }

    /// <summary>Members who said no to a group lately: "group/user".</summary>
    public ConcurrentDictionary<string, byte> OwnerClaimsDeclined { get; } = new();

    /// <summary>Contract 1.53: links for the members of a group nobody owns; null when this BlueID has none.</summary>
    internal Microsoft.AspNetCore.Http.IResult IssueOwnerClaims(string issuer, FakeGroup g, System.Text.Json.JsonElement body)
    {
        if (g.Owners.Count > 0) return FakeDirectoryApi.Fail(409, "group_has_owner");
        if (g.Membership == "DYNAMIC") return FakeDirectoryApi.Fail(422, "group_managed_elsewhere");
        var ids = body.GetProperty("userIds").EnumerateArray().Select(x => x.GetString()!).ToList();
        if (ids.Count is 0 or > 100) return FakeDirectoryApi.Fail(400, "owner_claim_people_invalid", "userIds");
        string? Skip(string id) => !g.Members.Any(m => m.Id == id) ? "not_member"
            : Users[id].AccountType == "GUEST" || !Users[id].AccountEnabled ? "not_eligible"
            : OwnerClaimsDeclined.ContainsKey(g.Id + "/" + id) ? "declined" : null;
        return FakeDirectoryApi.Ok(new
        {
            links = ids.Where(id => Skip(id) is null).Select(id => new { userId = id, url = $"{issuer}portal/owner-claim?code={g.Id}.{id}", expiresAt = DateTimeOffset.UtcNow.AddDays(body.GetProperty("expiresInDays").GetInt32()) }),
            skipped = ids.Where(id => Skip(id) is not null).Select(id => new { userId = id, code = Skip(id) }),
        });
    }

    /// <summary>True: the unit admin has a role of the organization's own without directory.users.read, which may not read GET org-units.</summary>
    public bool HideUnitTree { get; set; }
    public ConcurrentDictionary<string, FakeLicenseRequest> LicenseRequests { get; } = new();
    public ConcurrentDictionary<string, FakeSupportRequest> SupportRequests { get; } = new();

    /// <summary>Organizations that approve support sessions first (policies/support-access).</summary>
    public ConcurrentDictionary<string, bool> SupportApproval { get; } = new();

    /// <summary>Deleted groups kept for 30 days (contract 1.25): id → (group, deleted at).</summary>
    public ConcurrentDictionary<string, (FakeGroup Group, DateTimeOffset DeletedAt)> DeletedGroups { get; } = new();

    /// <summary>Domains whose TXT record "is published" — verifying them succeeds.</summary>
    public ConcurrentBag<string> PublishedTxt { get; } = [];

    /// <summary>BlueID's sign-in log and audit log (contract 1.23, B-13): (tenant, entry as the API answers it).</summary>
    public ConcurrentQueue<(string TenantId, DateTimeOffset At, string? UserId, string Result, object Entry)> SignIns { get; } = new();
    public ConcurrentQueue<(string TenantId, DateTimeOffset At, string Action, string? ActorId, object Entry)> AuditLog { get; } = new();
    private long _logIds;

    /// <summary>A BlueID older than contract 1.58: the two reports of B-50 are not there.</summary>
    public bool ReportsBefore158 { get; set; }

    /// <summary>The lists of people and groups go on for ever (their rows again and again): a tenant larger than any export takes.</summary>
    public bool EndlessLists { get; set; }

    public void AddSignIn(FakeUser u, DateTimeOffset at, string result = "SUCCESS", string? failureCode = null) =>
        SignIns.Enqueue((u.TenantId, at, u.Id, result, new
        {
            id = Interlocked.Increment(ref _logIds), occurredAt = at, userId = u.Id, userPrincipalName = u.Upn, displayName = u.DisplayName, result, failureCode,
            clientId = "bluemail-web", application = "BlueMail", resource = "https://api.mail.blue.test", ip = "203.0.113.7", userAgent = "Firefox", country = "VN", mfaUsed = true,
        }));

    public void AddAudit(string tenantId, DateTimeOffset at, string action, FakeUser? actor, string? entity, string? entityId) =>
        AuditLog.Enqueue((tenantId, at, action, actor?.Id, new
        {
            id = Interlocked.Increment(ref _logIds), occurredAt = at, actorId = actor?.Id, actorName = actor?.DisplayName, ip = "198.51.100.4", action, result = "SUCCESS",
            entity, entityId, oldValue = (object?)null, newValue = (object?)null,
        }));

    public FakeTenant AddTenant(string id, string name, string domain)
    {
        var t = new FakeTenant { Id = id, Name = name };
        t.Domains.Add((domain, true, ["email"]));
        t.Seats["mail.standard"] = 10;
        t.Seats["chat.standard"] = 10;
        t.Seats["drive.standard"] = 10;
        Tenants[id] = t;
        return t;
    }

    public FakeUser AddUser(string tenantId, string upn, string name, params string[] adminRoles)
    {
        var u = new FakeUser { TenantId = tenantId, Upn = upn, DisplayName = name };
        u.AdminRoles.AddRange(adminRoles);
        Users[u.Id] = u;
        return u;
    }

    public FakeGroup AddGroup(string tenantId, string name, string type = "SECURITY", string membership = "ASSIGNED")
    {
        var g = new FakeGroup { TenantId = tenantId, DisplayName = name, Type = type, Membership = membership, Mail = type == "SECURITY" ? null : name.ToLowerInvariant().Replace(' ', '-') + "@acme.test" };
        Groups[g.Id] = g;
        return g;
    }

    public FakeUser ByUpn(string upn) => Users.Values.Single(u => string.Equals(u.Upn, upn, StringComparison.OrdinalIgnoreCase));

    public int SeatsUsed(string tenantId, string sku) =>
        Users.Values.Count(u => u.TenantId == tenantId && u.DeletedAt is null && u.Licenses.Contains(sku));
}

public sealed class FakeOrgUnit
{
    public string Id { get; init; } = Guid.NewGuid().ToString();
    public required string TenantId { get; init; }
    public string? ParentId { get; set; }
    public required string Name { get; set; }
}
