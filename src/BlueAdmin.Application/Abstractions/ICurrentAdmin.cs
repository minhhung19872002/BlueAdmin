using BlueAdmin.Application.Security;

namespace BlueAdmin.Application.Abstractions;

/// <summary>The admin making the request, from the server session (never from the browser).</summary>
public interface ICurrentAdmin
{
    bool IsAuthenticated { get; }
    string Sub { get; }
    string TenantId { get; }
    string? DisplayName { get; }
    string? Email { get; }
    string? UserPrincipalName { get; }
    IReadOnlySet<string> Roles { get; }
    string Locale { get; }
    string TimeZone { get; }
    string? Ip { get; }

    /// <summary>BlueID <c>auth_time</c> of the session (for sensitive actions, spec 8).</summary>
    DateTimeOffset? AuthTime { get; }

    /// <summary>Support session of a platform operator (BlueID contract 5.3, <c>act.bid_support</c>).</summary>
    bool IsSupportSession { get; }

    /// <summary>Someone of a partner who manages this organization with delegated roles (contract 1.87); null = one of its own people.</summary>
    PartnerSession? Partner => null;

    /// <summary>Tenant-wide permission.</summary>
    bool Has(Permission permission) => PermissionMap.Has(Roles, permission);

    /// <summary>What the admin may do only on the people of some organizational units; null = nothing beyond the tenant-wide roles.</summary>
    UnitScope? UnitScope => null;

    /// <summary>Tenant-wide, or on the people of the admin's units. Only for calls that reach BlueID /admin/v1, which checks the unit.</summary>
    bool HasInUnit(Permission permission) => Has(permission) || UnitScope?.Allows(permission) == true;
}

/// <param name="Id">The relationship.</param>
/// <param name="TenantId">The partner's own organization.</param>
public sealed record PartnerSession(string Id, string TenantId, string Name);

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
