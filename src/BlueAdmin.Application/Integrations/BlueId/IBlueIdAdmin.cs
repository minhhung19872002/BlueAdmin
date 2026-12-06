using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.BlueId;

/// <summary>
/// BlueID /admin/v1 — only operations whose request/response the contract 1.21 documents. Calling /admin/v1 with a bearer token of
/// the admin is request B-02: until the operator enables the delegated scope (<c>BA_BLUEID__ADMINSCOPE</c>), every method answers
/// <see cref="SourceState.AwaitingBlueId"/> with reason "B-02" without calling BlueID. Operations the contract does not document
/// (password reset, MFA reset, roles, subscriptions, audit…) have no method here: see request B-03.
/// </summary>
public interface IBlueIdAdmin
{
    bool AdminApiEnabled { get; }

    /// <summary>POST /admin/v1/guests/invitations (contract 4.1).</summary>
    Task<SourceResult<JsonElement>> InviteGuestAsync(string email, string displayName, int expiresInDays, CancellationToken ct);

    /// <summary>GET /admin/v1/guests (contract 4.1).</summary>
    Task<SourceResult<JsonElement>> ListGuestsAsync(CancellationToken ct);

    /// <summary>POST /admin/v1/resource-accounts (contract 8.6).</summary>
    Task<SourceResult<DirectoryUser>> CreateResourceAccountAsync(string kind, string userPrincipalName, string displayName, int? capacity, string? location, string? managerId, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/disable (contract 13).</summary>
    Task<SourceResult<bool>> DisableUserAsync(string id, string? displayName, CancellationToken ct);

    /// <summary>POST /admin/v1/users/{id}/aliases (contract 13).</summary>
    Task<SourceResult<bool>> AddAliasAsync(string id, string address, string? displayName, CancellationToken ct);

    /// <summary>PUT /admin/v1/users/{sub}/manager (contract 13).</summary>
    Task<SourceResult<bool>> SetManagerAsync(string id, string managerId, string? displayName, CancellationToken ct);

    /// <summary>GET|PUT /admin/v1/policies/tokens (contract 5.4).</summary>
    Task<SourceResult<JsonElement>> GetTokenPolicyAsync(CancellationToken ct);
    Task<SourceResult<JsonElement>> PutTokenPolicyAsync(int? accessTokenMinutes, int? refreshTokenDays, CancellationToken ct);

    /// <summary>POST /admin/v1/platform/tenants/{id}/support-sessions (contract 9, platform operators).</summary>
    Task<SourceResult<JsonElement>> OpenSupportSessionAsync(string tenantId, string userId, string reason, int minutes, CancellationToken ct);

    /// <summary>GET /admin/v1/platform/tenants (contract 9, platform operators).</summary>
    Task<SourceResult<JsonElement>> ListPlatformTenantsAsync(CancellationToken ct);
}
