using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.BlueId;

/// <summary>
/// BlueID /directory/v1 (contract 1.21 section 8) through <see cref="IDownstream"/>. An admin whose role covers only some organizational
/// units works through /admin/v1 instead (docs/11 M-146): /directory/v1 shows the whole directory and takes writes from tenant-wide roles only.
/// So does someone of a partner (contract 1.87): /directory/v1 is closed to them.
/// </summary>
public sealed class BlueIdDirectory(IDownstream downstream, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IOptions<BlueAdminOptions> options) : IBlueIdDirectory
{
    private bool Partner => admin.Partner is not null;

    private bool ThroughAdmin(Permission permission) => Partner || admin.UnitScope is not null && !admin.Has(permission);

    /// <summary>The licenses of a person have the same addresses in both APIs.</summary>
    private string Root => Partner ? "/admin/v1" : "/directory/v1";
    private string? Scope => Partner ? options.Value.BlueId.AdminScope : null;
    private static readonly TimeSpan ShortCache = TimeSpan.FromSeconds(20);

    private Task<SourceResult<DownstreamResponse>> Get(string path, CancellationToken ct, TimeSpan? cache = null) =>
        downstream.SendAsync(new DownstreamRequest { System = Systems.BlueId, Method = HttpMethod.Get, Path = Root + path, CacheFor = cache, Scope = Scope }, ct);

    private Task<SourceResult<DownstreamResponse>> Write(HttpMethod method, string path, object? body, AuditInfo audit, CancellationToken ct, string? ifMatch = null) =>
        downstream.SendAsync(new DownstreamRequest { System = Systems.BlueId, Method = method, Path = Root + path, Body = body, Audit = audit, IfMatch = ifMatch, Scope = Scope }, ct);

    private static string QueryString(UserQuery q)
    {
        var parts = new List<string> { "top=" + Math.Clamp(q.Top, 1, 999) };
        if (!string.IsNullOrWhiteSpace(q.Filter)) parts.Add("filter=" + Q(q.Filter));
        if (!string.IsNullOrWhiteSpace(q.Select)) parts.Add("select=" + Q(q.Select));
        if (!string.IsNullOrWhiteSpace(q.OrderBy)) parts.Add("orderBy=" + Q(q.OrderBy));
        if (!string.IsNullOrWhiteSpace(q.Cursor)) parts.Add("cursor=" + Q(q.Cursor));
        if (q.Count) parts.Add("count=true");
        if (!string.IsNullOrWhiteSpace(q.WithoutLicense)) parts.Add("withoutLicense=" + Q(q.WithoutLicense));
        if (q.HasOwner is { } owned) parts.Add(owned ? "hasOwner=true" : "hasOwner=false");
        return "?" + string.Join('&', parts);
    }

    /// <summary>Before contract 1.88 BlueID had no way for partners to read who manages whom.</summary>
    private static SourceResult<T> ForPartners<T>(SourceResult<T> r) =>
        r.State is SourceState.NotFound or SourceState.Unsupported && r.Reason is not ("manager_not_found" or "user_not_found") ? SourceResult<T>.Fail(SourceState.Forbidden, "partner_session") : r;

    public async Task<SourceResult<Page<DirectoryUser>>> ListUsersAsync(UserQuery query, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersRead)
            ? await blueIdAdmin.ListUsersAsync(query, null, null, ct)
            : (await Get("/users" + QueryString(query), ct)).As<Page<DirectoryUser>>();

    public async Task<SourceResult<DirectoryUser>> GetUserAsync(string id, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersRead)
            ? await blueIdAdmin.GetUserAsync(id, ct)
            : (await Get("/users/" + Q(id), ct)).As<DirectoryUser>();

    public async Task<SourceResult<DirectoryUser>> CreateUserAsync(CreateDirectoryUser body, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersWrite)
            ? await blueIdAdmin.CreateUserAsync(body, ct)
            : (await Write(HttpMethod.Post, "/users", body, new AuditInfo("user.create", "user", body.UserPrincipalName, body.DisplayName), ct)).As<DirectoryUser>();

    public async Task<SourceResult<DirectoryUser>> PatchUserAsync(string id, string etag, IReadOnlyDictionary<string, object?> changes, AuditInfo audit, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersWrite)
            ? await blueIdAdmin.PatchUserAsync(id, etag, changes, audit, ct)
            : (await Write(HttpMethod.Patch, "/users/" + Q(id), changes, audit, ct, etag)).As<DirectoryUser>();

    public async Task<SourceResult<bool>> DeleteUserAsync(string id, string? displayName, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersWrite)
            ? await blueIdAdmin.DeleteUserAsync(id, displayName, ct)
            : (await Write(HttpMethod.Delete, "/users/" + Q(id), null, new AuditInfo("user.delete", "user", id, displayName), ct)).AsDone();

    public async Task<SourceResult<PhotoContent>> GetPhotoAsync(string id, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersRead)
            ? await blueIdAdmin.GetPhotoAsync(id, ct)
            : (await Get("/users/" + Q(id) + "/photo?size=96", ct)).AsPhoto();

    public async Task<SourceResult<DirectoryUser>> GetManagerAsync(string id, CancellationToken ct) =>
        Partner
            ? ForPartners((await Get("/users/" + Q(id) + "/manager", ct)).As<DirectoryUser>())
            : (await Get("/users/" + Q(id) + "/manager", ct)).As<DirectoryUser>();

    public async Task<SourceResult<Page<DirectoryUser>>> DirectReportsAsync(string id, CancellationToken ct) =>
        Partner
            ? ForPartners((await Get("/users/" + Q(id) + "/direct-reports", ct)).AsPage<DirectoryUser>())
            : (await Get("/users/" + Q(id) + "/directReports", ct)).As<Page<DirectoryUser>>();

    public async Task<SourceResult<Page<DirectoryGroup>>> MemberOfAsync(string id, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersRead)
            ? await blueIdAdmin.MemberOfAsync(id, ct)
            : await GroupsRead(() => blueIdAdmin.MemberOfAsync(id, ct), async () => (await Get("/users/" + Q(id) + "/memberOf", ct)).As<Page<DirectoryGroup>>());

    public async Task<SourceResult<Page<LicenseAssignment>>> UserLicensesAsync(string id, CancellationToken ct) =>
        ThroughAdmin(Permission.UsersRead)
            ? await blueIdAdmin.UserLicensesAsync(id, ct)
            : (await Get("/users/" + Q(id) + "/licenses", ct)).AsPage<LicenseAssignment>();

    public async Task<SourceResult<Page<LicenseAssignment>>> AssignLicenseAsync(string id, string sku, string? displayName, CancellationToken ct, IReadOnlyList<string>? disabledPlans = null) =>
        (await Write(HttpMethod.Post, "/users/" + Q(id) + "/licenses", LicenseBody.For(sku, disabledPlans),
            new AuditInfo("license.assign", "user", id, displayName, LicenseBody.Details(sku, disabledPlans)), ct)).AsPage<LicenseAssignment>();

    public async Task<SourceResult<Page<LicenseAssignment>>> SetLicensePlansAsync(string id, string sku, IReadOnlyList<string> disabledPlans, CancellationToken ct) =>
        (await Write(HttpMethod.Put, "/users/" + Q(id) + "/licenses/" + Q(sku), new { disabledPlans },
            new AuditInfo("license.plans", "user", id, null, LicenseBody.Details(sku, disabledPlans)), ct)).AsPage<LicenseAssignment>();

    public async Task<SourceResult<Page<LicenseAssignment>>> RemoveLicenseAsync(string id, string sku, string? displayName, CancellationToken ct) =>
        (await Write(HttpMethod.Delete, "/users/" + Q(id) + "/licenses/" + Q(sku), null,
            new AuditInfo("license.remove", "user", id, displayName, new Dictionary<string, string> { ["sku"] = sku }), ct)).AsPage<LicenseAssignment>();

    /// <summary>
    /// Groups come from /admin/v1: /directory/v1 answers an admin like any other member and hides the private groups they are not in
    /// (contract 8.4). It stays the way in when /admin/v1 is off or refuses the admin's role, for reads only;
    /// never for someone who reads only the groups of their units.
    /// </summary>
    private async Task<SourceResult<T>> GroupsRead<T>(Func<Task<SourceResult<T>>> adminApi, Func<Task<SourceResult<T>>> directoryApi)
    {
        if (!blueIdAdmin.AdminApiEnabled) return await directoryApi();
        var r = await adminApi();
        return r.State == SourceState.Forbidden && !ThroughAdmin(Permission.GroupsRead) ? await directoryApi() : r;
    }

    public Task<SourceResult<Page<DirectoryGroup>>> ListGroupsAsync(UserQuery query, CancellationToken ct) =>
        GroupsRead(() => blueIdAdmin.ListGroupsAsync(query, ct),
            async () => (await Get("/groups" + QueryString(query), ct)).As<Page<DirectoryGroup>>());

    public Task<SourceResult<DirectoryGroup>> GetGroupAsync(string id, CancellationToken ct) =>
        GroupsRead(() => blueIdAdmin.GetGroupAsync(id, ct), async () => (await Get("/groups/" + Q(id), ct)).As<DirectoryGroup>());

    /// <summary>/admin/v1 gives every member at once; only /directory/v1 hands out cursors.</summary>
    public async Task<SourceResult<Page<GroupMember>>> GroupMembersAsync(string id, string? cursor, CancellationToken ct)
    {
        async Task<SourceResult<Page<GroupMember>>> Directory() =>
            (await Get("/groups/" + Q(id) + "/members" + (cursor is null ? "" : "?cursor=" + Q(cursor)), ct)).As<Page<GroupMember>>();
        return cursor is null ? await GroupsRead(() => blueIdAdmin.GroupMembersAsync(id, ct), Directory) : await Directory();
    }

    public Task<SourceResult<Page<GroupMember>>> GroupOwnersAsync(string id, CancellationToken ct) =>
        GroupsRead(() => blueIdAdmin.GroupOwnersAsync(id, ct), async () => (await Get("/groups/" + Q(id) + "/owners", ct)).As<Page<GroupMember>>());

    public async Task<SourceResult<bool>> AddGroupMemberAsync(string groupId, string memberType, string memberId, string? groupName, CancellationToken ct)
    {
        var audit = new AuditInfo("group.member.add", "group", groupId, groupName, new Dictionary<string, string> { ["member"] = memberId });
        return blueIdAdmin.AdminApiEnabled
            ? await blueIdAdmin.AddGroupMemberAsync(groupId, memberType, memberId, audit, ct)
            : (await Write(HttpMethod.Post, "/groups/" + Q(groupId) + "/members", new { type = memberType, id = memberId }, audit, ct)).AsDone();
    }

    public async Task<SourceResult<bool>> RemoveGroupMemberAsync(string groupId, string memberId, string? groupName, CancellationToken ct)
    {
        var audit = new AuditInfo("group.member.remove", "group", groupId, groupName, new Dictionary<string, string> { ["member"] = memberId });
        return blueIdAdmin.AdminApiEnabled
            ? await blueIdAdmin.RemoveGroupMemberAsync(groupId, memberId, audit, ct)
            : (await Write(HttpMethod.Delete, "/groups/" + Q(groupId) + "/members/" + Q(memberId), null, audit, ct)).AsDone();
    }

    public async Task<SourceResult<Page<DirectoryDomain>>> ListDomainsAsync(CancellationToken ct) =>
        Partner
            ? (await blueIdAdmin.ListDomainsAsync(ct)).Map(l => new Page<DirectoryDomain>(l.Select(d => new DirectoryDomain
            {
                Name = d.Name, UnicodeName = d.UnicodeName, Verified = d.Verified, VerifiedAt = d.VerifiedAt, IsDefault = d.IsDefault, Federated = d.Federated, SupportedServices = d.SupportedServices,
            }).ToList(), null))
            : (await Get("/domains", ct, ShortCache)).AsPage<DirectoryDomain>();

    public async Task<SourceResult<DirectoryTenant>> GetTenantAsync(CancellationToken ct) =>
        (await Get("/tenant", ct, TimeSpan.FromMinutes(5))).As<DirectoryTenant>();

    public async Task<SourceResult<Page<OrgUnit>>> ListOrgUnitsAsync(CancellationToken ct) =>
        Partner
            ? (await blueIdAdmin.ListOrgUnitsAsync(ct)).Map(l => new Page<OrgUnit>(l, null))
            : (await Get("/orgUnits", ct, TimeSpan.FromMinutes(1))).As<Page<OrgUnit>>();
}
