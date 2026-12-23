using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.BlueId;

/// <summary>
/// BlueID /directory/v1 on behalf of the admin (contract 1.21, section 8), through <see cref="IDownstream"/>.
/// Every write carries an <see cref="AuditInfo"/>.
/// </summary>
public interface IBlueIdDirectory
{
    Task<SourceResult<Page<DirectoryUser>>> ListUsersAsync(UserQuery query, CancellationToken ct);
    Task<SourceResult<DirectoryUser>> GetUserAsync(string id, CancellationToken ct);
    Task<SourceResult<DirectoryUser>> CreateUserAsync(CreateDirectoryUser body, CancellationToken ct);

    /// <summary>PATCH with If-Match (contract 8.4: missing → 412 if_match_required).</summary>
    Task<SourceResult<DirectoryUser>> PatchUserAsync(string id, string etag, IReadOnlyDictionary<string, object?> changes, AuditInfo audit, CancellationToken ct);

    /// <summary>Soft delete (restorable 30 days).</summary>
    Task<SourceResult<bool>> DeleteUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>The person's picture, 96 px (contract 8.4); not found when there is none.</summary>
    Task<SourceResult<PhotoContent>> GetPhotoAsync(string id, CancellationToken ct);

    Task<SourceResult<DirectoryUser>> GetManagerAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<DirectoryUser>>> DirectReportsAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<DirectoryGroup>>> MemberOfAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<LicenseAssignment>>> UserLicensesAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<LicenseAssignment>>> AssignLicenseAsync(string id, string sku, string? displayName, CancellationToken ct, IReadOnlyList<string>? disabledPlans = null);

    /// <summary>PUT /directory/v1/users/{id}/licenses/{sku} (contract 1.54, B-46): replaces the apps the direct assignment turns off.</summary>
    Task<SourceResult<Page<LicenseAssignment>>> SetLicensePlansAsync(string id, string sku, IReadOnlyList<string> disabledPlans, CancellationToken ct);

    Task<SourceResult<Page<LicenseAssignment>>> RemoveLicenseAsync(string id, string sku, string? displayName, CancellationToken ct);

    Task<SourceResult<Page<DirectoryGroup>>> ListGroupsAsync(UserQuery query, CancellationToken ct);
    Task<SourceResult<DirectoryGroup>> GetGroupAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<GroupMember>>> GroupMembersAsync(string id, string? cursor, CancellationToken ct);
    Task<SourceResult<Page<GroupMember>>> GroupOwnersAsync(string id, CancellationToken ct);
    Task<SourceResult<bool>> AddGroupMemberAsync(string groupId, string memberType, string memberId, string? groupName, CancellationToken ct);
    Task<SourceResult<bool>> RemoveGroupMemberAsync(string groupId, string memberId, string? groupName, CancellationToken ct);

    Task<SourceResult<Page<DirectoryDomain>>> ListDomainsAsync(CancellationToken ct);
    Task<SourceResult<DirectoryTenant>> GetTenantAsync(CancellationToken ct);
    Task<SourceResult<Page<OrgUnit>>> ListOrgUnitsAsync(CancellationToken ct);
}
