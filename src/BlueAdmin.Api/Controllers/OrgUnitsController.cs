using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Roles;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Administrative units: BlueID's organisational units (inventory A-032).</summary>
[ApiController]
[Route("api/org-units")]
public sealed class OrgUnitsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.RolesRead)]
    public Task<OrgUnitListDto> List(CancellationToken ct) => mediator.Send(new ListOrgUnits(), ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.RolesRead)]
    public Task<OrgUnitDetailDto> Get(string id, [FromQuery] string? membersCursor = null, CancellationToken ct = default) => mediator.Send(new GetOrgUnit(id, membersCursor), ct);

    public sealed record UnitBody(string? Name, string? ParentId, bool MoveToRoot = false);

    [HttpPost]
    [RequirePermission(Permission.OrgUnitsWrite)]
    public Task<OrgUnitRow> Create([FromBody] UnitBody body, CancellationToken ct) => mediator.Send(new CreateOrgUnit(body.Name, body.ParentId), ct);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.OrgUnitsWrite)]
    public Task<OrgUnitRow> Update(string id, [FromBody] UnitBody body, CancellationToken ct) => mediator.Send(new UpdateOrgUnit(id, body.Name, body.ParentId, body.MoveToRoot), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.OrgUnitsWrite)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteOrgUnit(id), ct);
        return NoContent();
    }

    public sealed record MembersBody(IReadOnlyList<string>? Add, IReadOnlyList<string>? Remove);

    [HttpPost("{id}/members")]
    [RequirePermission(Permission.OrgUnitsWrite)]
    public async Task<IActionResult> Members(string id, [FromBody] MembersBody body, CancellationToken ct)
    {
        await mediator.Send(new SetOrgUnitMembers(id, body.Add, body.Remove), ct);
        return NoContent();
    }

    /// <summary>Groups the unit's admins manage (docs/11 M-144); a group is in one unit at most.</summary>
    [HttpPost("{id}/groups")]
    [RequirePermission(Permission.GroupsWrite)]
    public async Task<IActionResult> Groups(string id, [FromBody] MembersBody body, CancellationToken ct)
    {
        await mediator.Send(new SetOrgUnitGroups(id, body.Add, body.Remove), ct);
        return NoContent();
    }

    public sealed record AdminBody(string Role, string UserId);

    [HttpPost("{id}/admins")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> AssignAdmin(string id, [FromBody] AdminBody body, CancellationToken ct)
    {
        await mediator.Send(new AssignScopedAdmin(id, body.Role, body.UserId), ct);
        return NoContent();
    }
}
