using BlueAdmin.Application.Security;

namespace BlueAdmin.Application.Abstractions;

/// <summary>The admin a background operation acts for: a copy of the request's identity (session included, for delegated tokens).</summary>
public sealed record AdminSnapshot(
    string Sub,
    string TenantId,
    string? DisplayName,
    string? Email,
    string? UserPrincipalName,
    IReadOnlySet<string> Roles,
    string Locale,
    string TimeZone,
    string? Ip,
    DateTimeOffset? AuthTime,
    bool IsSupportSession,
    string? SessionId) : ICurrentAdmin
{
    public bool IsAuthenticated => true;

    public static AdminSnapshot Of(ICurrentAdmin a, string? sessionId) =>
        new(a.Sub, a.TenantId, a.DisplayName, a.Email, a.UserPrincipalName, new HashSet<string>(a.Roles, StringComparer.Ordinal), a.Locale,
            a.TimeZone, a.Ip, a.AuthTime, a.IsSupportSession, sessionId);

    bool ICurrentAdmin.Has(Permission permission) => PermissionMap.Has(Roles, permission);
}

/// <summary>Ambient admin of a background operation (set by the runner, read by the current-admin service).</summary>
public static class AmbientAdmin
{
    private static readonly AsyncLocal<AdminSnapshot?> Value = new();

    public static AdminSnapshot? Current
    {
        get => Value.Value;
        set => Value.Value = value;
    }
}

/// <summary>Runs work in the background for an admin, in its own scope, with <see cref="AmbientAdmin"/> set.</summary>
public interface IOperationQueue
{
    void Enqueue(Guid operationId, AdminSnapshot admin, Func<IServiceProvider, Guid, CancellationToken, Task> work);
}

/// <summary>Session id of the current request (for background work that keeps using the admin's delegated tokens).</summary>
public interface ICurrentSessionId
{
    string? SessionId { get; }
}
