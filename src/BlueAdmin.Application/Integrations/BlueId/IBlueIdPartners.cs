using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.BlueId;

/// <summary>Someone of the partner who works in the customer's organization. <c>UserId</c> only on the partner's side.</summary>
public sealed record PartnerPerson(string? UserId, string DisplayName, string UserPrincipalName, IReadOnlyList<string> Roles, DateTimeOffset? LastSignInAt);

/// <summary>A partner that manages this organization with the roles it accepted (contract 1.87, 8.7).</summary>
/// <param name="Status"><c>ACTIVE</c>, <c>ENDED</c> or <c>EXPIRED</c>.</param>
/// <param name="EndedBy"><c>CUSTOMER</c>, <c>PARTNER</c> or <c>EXPIRY</c>.</param>
public sealed record PartnerRelationship(string Id, string Name, string PartnerTenantId, string PartnerName, string? PartnerDomain, string Status, IReadOnlyList<string> Roles,
    int Days, IReadOnlyList<PartnerPerson> People, DateTimeOffset AcceptedAt, DateTimeOffset EndsAt, DateTimeOffset? EndedAt, string? EndedBy);

/// <summary>An organization this one manages as its partner.</summary>
public sealed record CustomerRelationship(string Id, string Name, string CustomerTenantId, string CustomerName, string? CustomerDomain, string Status, IReadOnlyList<string> Roles,
    int Days, IReadOnlyList<PartnerPerson> People, DateTimeOffset AcceptedAt, DateTimeOffset EndsAt, DateTimeOffset? EndedAt, string? EndedBy);

/// <param name="Status"><c>PENDING</c>, <c>EXPIRED</c>, <c>DECLINED</c> or <c>WITHDRAWN</c>.</param>
public sealed record CustomerInvitation(string Id, string Name, IReadOnlyList<string> Roles, int Days, string Status, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt);

/// <summary>What the customer sees before accepting.</summary>
public sealed record PartnerInvitation(string Name, string PartnerName, string? PartnerDomain, IReadOnlyList<string> Roles, int Days, DateTimeOffset ExpiresAt);

/// <param name="Code">Given once, in this answer only.</param>
public sealed record CreatedCustomerInvitation(string Id, string Code, DateTimeOffset ExpiresAt);

public sealed record PartnerPersonRoles(string UserId, IReadOnlyList<string> Roles);

/// <summary>Partner relationships with delegated roles (BlueID /admin/v1 contract 1.87, request B-58). BlueID owns them and decides who may do what.</summary>
public interface IBlueIdPartners
{
    Task<SourceResult<IReadOnlyList<PartnerRelationship>>> ListPartnersAsync(CancellationToken ct);
    Task<SourceResult<PartnerInvitation>> LookAsync(string code, CancellationToken ct);
    Task<SourceResult<PartnerRelationship>> AcceptAsync(string code, IReadOnlyList<string> roles, string? partnerName, CancellationToken ct);
    Task<SourceResult<bool>> DeclineAsync(string code, string? partnerName, CancellationToken ct);
    Task<SourceResult<PartnerRelationship>> RemoveRoleAsync(string id, string role, CancellationToken ct);
    Task<SourceResult<PartnerRelationship>> EndPartnerAsync(string id, CancellationToken ct);

    Task<SourceResult<IReadOnlyList<string>>> DelegableRolesAsync(CancellationToken ct);
    Task<SourceResult<IReadOnlyList<CustomerRelationship>>> ListCustomersAsync(CancellationToken ct);
    Task<SourceResult<IReadOnlyList<CustomerInvitation>>> ListInvitationsAsync(CancellationToken ct);
    Task<SourceResult<CreatedCustomerInvitation>> InviteAsync(string name, IReadOnlyList<string> roles, int days, CancellationToken ct);
    Task<SourceResult<bool>> WithdrawAsync(string invitationId, CancellationToken ct);
    Task<SourceResult<CustomerRelationship>> SetPeopleAsync(string id, IReadOnlyList<PartnerPersonRoles> people, CancellationToken ct);
    Task<SourceResult<CustomerRelationship>> EndCustomerAsync(string id, CancellationToken ct);
}
