namespace BlueAdmin.Application.Integrations.BlueId;

/// <summary>GET /admin/v1/me/admin-access (contract 1.42, 8.7; request B-32): the caller's own admin roles with their scope.</summary>
public sealed record MyAdminAccess(IReadOnlyList<MyAdminRole>? Roles);

/// <summary><c>Scope</c> is TENANT or ORG_UNIT; <c>OrgUnitIds</c> is the unit and every unit below it.</summary>
public sealed record MyAdminRole(string Role, string Scope, string? OrgUnitId, string? OrgUnitName, IReadOnlyList<string>? OrgUnitIds,
    IReadOnlyList<string>? Permissions, DateTimeOffset? ExpiresAt);
