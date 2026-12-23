using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Security;

/// <summary>One role over an organizational unit: the unit, every unit below it, and what the role allows on their people.</summary>
public sealed record ScopedUnit(string Id, string Name, IReadOnlyList<string> UnitIds, IReadOnlySet<Permission> Permissions);

/// <summary>
/// What an admin may do only on the people, and since contract 1.48 the groups, of some organizational units (docs/11 M-146, M-144;
/// BlueID 8.7 <c>me/admin-access</c>).
/// It never widens a tenant-wide permission: endpoints take it only when they say so (<c>RequirePermission(…, UnitScoped = true)</c>), and
/// the calls go to BlueID /admin/v1, which itself refuses anyone outside the units.
/// </summary>
public sealed record UnitScope(IReadOnlyList<ScopedUnit> Units)
{
    /// <summary>BlueID permissions a unit role can hold today → BlueAdmin permissions.</summary>
    private static readonly Dictionary<string, Permission> Map = new(StringComparer.Ordinal)
    {
        ["directory.users.read"] = Permission.UsersRead,
        ["directory.users.write"] = Permission.UsersWrite,
        ["directory.users.security"] = Permission.UsersResetPassword,
        ["directory.groups.read"] = Permission.GroupsRead,
        ["directory.groups.write"] = Permission.GroupsWrite,
    };

    public bool Allows(Permission permission) => Units.Any(u => permission == Permission.AdminCenter || u.Permissions.Contains(permission));

    /// <summary>In the unit <paramref name="unitId"/>; nothing covers someone or something in no unit.</summary>
    public bool AllowsIn(Permission permission, string? unitId) => unitId is not null && Units.Any(u => u.Permissions.Contains(permission) && u.UnitIds.Contains(unitId));

    /// <summary>The units the roles name themselves: what is known when BlueID does not let this admin read the tree.</summary>
    public IReadOnlyList<OrgUnit> Named => Units.Where(u => u.Id.Length > 0).DistinctBy(u => u.Id).Select(u => new OrgUnit(u.Id, null, u.Name)).ToList();

    /// <summary>Null when no role is limited to a unit, or none of its permissions is known here.</summary>
    public static UnitScope? From(MyAdminAccess access)
    {
        var units = (access.Roles ?? [])
            .Where(r => r.Scope == "ORG_UNIT")
            .Select(r => new ScopedUnit(r.OrgUnitId ?? "", r.OrgUnitName ?? r.OrgUnitId ?? "", r.OrgUnitIds ?? [],
                (r.Permissions ?? []).Where(Map.ContainsKey).Select(p => Map[p]).ToHashSet()))
            .Where(u => u.UnitIds.Count > 0 && u.Permissions.Count > 0)
            .ToList();
        return units.Count == 0 ? null : new UnitScope(units);
    }
}
