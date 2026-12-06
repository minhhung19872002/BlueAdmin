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

    bool Has(Permission permission) => PermissionMap.Has(Roles, permission);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
