using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Partners;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Options;
using MediatR;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Api.Controllers;

/// <summary>Partner relationships (docs/11 M-206 to M-208), both sides of them; BlueID keeps them (contract 1.87, B-58).</summary>
[ApiController]
[Route("api/partners")]
public sealed class PartnersController(ISender mediator, IOptions<BlueAdminOptions> options) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.RolesRead)]
    public Task<PartnersDto> List(CancellationToken ct) => mediator.Send(new GetPartners(), ct);

    public sealed record CodeBody(string? Code, IReadOnlyList<string>? Roles = null, string? PartnerName = null);

    /// <summary>Who invites and for what, before anything is accepted. The code travels in the body, never in an address.</summary>
    [HttpPost("invitations/look")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<PartnerInvitation> Look([FromBody] CodeBody b, CancellationToken ct) => mediator.Send(new LookAtInvitation(b.Code), ct);

    [HttpPost("invitations/accept")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<PartnerRelationship> Accept([FromBody] CodeBody b, CancellationToken ct) => mediator.Send(new AcceptPartner(b.Code, b.Roles, b.PartnerName), ct);

    [HttpPost("invitations/decline")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> Decline([FromBody] CodeBody b, CancellationToken ct)
    {
        await mediator.Send(new DeclinePartner(b.Code, b.PartnerName), ct);
        return NoContent();
    }

    [HttpDelete("{id}/roles/{role}")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<PartnerRelationship> RemoveRole(string id, string role, CancellationToken ct) => mediator.Send(new RemovePartnerRole(id, role), ct);

    [HttpPost("{id}/end")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<PartnerRelationship> End(string id, CancellationToken ct) => mediator.Send(new EndPartner(id), ct);

    public sealed record InviteBody(string? Name, IReadOnlyList<string>? Roles, int Days);

    /// <param name="Link">The page where the customer's global admin accepts; the code sits after '#', which browsers do not send to servers.</param>
    public sealed record InvitationLink(string Id, string Link, DateTimeOffset ExpiresAt);

    [HttpPost("customers/invitations")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<InvitationLink> Invite([FromBody] InviteBody b, CancellationToken ct)
    {
        var made = await mediator.Send(new InviteCustomer(b.Name, b.Roles, b.Days), ct);
        return new(made.Id, options.Value.PublicUrl.TrimEnd('/') + "/settings/partners/accept#" + Uri.EscapeDataString(made.Code), made.ExpiresAt);
    }

    [HttpDelete("customers/invitations/{id}")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> Withdraw(string id, CancellationToken ct)
    {
        await mediator.Send(new WithdrawInvitation(id), ct);
        return NoContent();
    }

    public sealed record PeopleBody(IReadOnlyList<PartnerPersonRoles>? People);

    [HttpPut("customers/{id}/people")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<CustomerRelationship> People(string id, [FromBody] PeopleBody b, CancellationToken ct) => mediator.Send(new SetCustomerPeople(id, b.People), ct);

    [HttpPost("customers/{id}/end")]
    [RequirePermission(Permission.RolesWrite)]
    public Task<CustomerRelationship> EndCustomer(string id, CancellationToken ct) => mediator.Send(new EndCustomer(id), ct);
}
