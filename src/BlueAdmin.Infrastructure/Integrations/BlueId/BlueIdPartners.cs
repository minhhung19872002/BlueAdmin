using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.BlueId;

/// <summary>BlueID /admin/v1/partners and /admin/v1/customers (contract 1.87).</summary>
public sealed class BlueIdPartners(IDownstream downstream, IOptions<BlueAdminOptions> options) : IBlueIdPartners
{
    private async Task<SourceResult<DownstreamResponse>> Send(HttpMethod method, string path, object? body, AuditInfo? audit, CancellationToken ct)
    {
        var scope = options.Value.BlueId.AdminScope;
        if (string.IsNullOrWhiteSpace(scope)) return SourceResult<DownstreamResponse>.Fail(SourceState.AwaitingBlueId, "B-02");
        var r = await downstream.SendAsync(new DownstreamRequest { System = Systems.BlueId, Method = method, Path = "/admin/v1" + path, Body = body, Audit = audit, Scope = scope }, ct);
        // A BlueID before contract 1.87 has no such address.
        return r.State == SourceState.Unsupported ? SourceResult<DownstreamResponse>.Fail(SourceState.AwaitingBlueId, "B-58") : r;
    }

    private static Dictionary<string, string> Roles(IReadOnlyList<string> roles) => new() { ["roles"] = string.Join(",", roles) };

    public async Task<SourceResult<IReadOnlyList<PartnerRelationship>>> ListPartnersAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/partners", null, null, ct)).AsItems<PartnerRelationship>();

    /// <summary>A POST only so the code stays out of addresses and logs; it is told apart in the audit from accepting.</summary>
    public async Task<SourceResult<PartnerInvitation>> LookAsync(string code, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/partners/invitations/look", new { code }, new AuditInfo("partner.invitation.look", "partner", "invitation"), ct)).As<PartnerInvitation>();

    public async Task<SourceResult<PartnerRelationship>> AcceptAsync(string code, IReadOnlyList<string> roles, string? partnerName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/partners/invitations/accept", new { code, roles }, new AuditInfo("partner.accept", "partner", "invitation", partnerName, Roles(roles)), ct)).As<PartnerRelationship>();

    public async Task<SourceResult<bool>> DeclineAsync(string code, string? partnerName, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/partners/invitations/decline", new { code }, new AuditInfo("partner.decline", "partner", "invitation", partnerName), ct)).AsDone();

    public async Task<SourceResult<PartnerRelationship>> RemoveRoleAsync(string id, string role, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, $"/partners/{Q(id)}/roles/{Q(role)}", null, new AuditInfo("partner.role.remove", "partner", id, null, Roles([role])), ct)).As<PartnerRelationship>();

    public async Task<SourceResult<PartnerRelationship>> EndPartnerAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Post, $"/partners/{Q(id)}/end", null, new AuditInfo("partner.end", "partner", id), ct)).As<PartnerRelationship>();

    public async Task<SourceResult<IReadOnlyList<string>>> DelegableRolesAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/customers/delegable-roles", null, null, ct)).AsItems<string>();

    public async Task<SourceResult<IReadOnlyList<CustomerRelationship>>> ListCustomersAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/customers", null, null, ct)).AsItems<CustomerRelationship>();

    public async Task<SourceResult<IReadOnlyList<CustomerInvitation>>> ListInvitationsAsync(CancellationToken ct) =>
        (await Send(HttpMethod.Get, "/customers/invitations", null, null, ct)).AsItems<CustomerInvitation>();

    public async Task<SourceResult<CreatedCustomerInvitation>> InviteAsync(string name, IReadOnlyList<string> roles, int days, CancellationToken ct) =>
        (await Send(HttpMethod.Post, "/customers/invitations", new { name, roles, days }, new AuditInfo("customer.invite", "customer", name, name, Roles(roles)), ct)).As<CreatedCustomerInvitation>();

    public async Task<SourceResult<bool>> WithdrawAsync(string invitationId, CancellationToken ct) =>
        (await Send(HttpMethod.Delete, "/customers/invitations/" + Q(invitationId), null, new AuditInfo("customer.invitation.withdraw", "customer", invitationId), ct)).AsDone();

    public async Task<SourceResult<CustomerRelationship>> SetPeopleAsync(string id, IReadOnlyList<PartnerPersonRoles> people, CancellationToken ct) =>
        (await Send(HttpMethod.Put, $"/customers/{Q(id)}/people", new { people }, new AuditInfo("customer.people.update", "customer", id, null,
            new Dictionary<string, string> { ["people"] = string.Join("; ", people.Select(p => p.UserId + ": " + string.Join(",", p.Roles))) }), ct)).As<CustomerRelationship>();

    public async Task<SourceResult<CustomerRelationship>> EndCustomerAsync(string id, CancellationToken ct) =>
        (await Send(HttpMethod.Post, $"/customers/{Q(id)}/end", null, new AuditInfo("customer.end", "customer", id), ct)).As<CustomerRelationship>();
}
