using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Groups;
using BlueAdmin.Application.Features.Roles;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Teams and groups, resources (spec 6.3).</summary>
[ApiController]
[Route("api/groups")]
public sealed class GroupsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.GroupsRead)]
    public Task<GroupListDto> List([FromQuery] string? type = null, [FromQuery] string? search = null, [FromQuery] int top = 50, [FromQuery] string? cursor = null, CancellationToken ct = default) =>
        mediator.Send(new ListGroups(type, search, top, cursor), ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<GroupDetailDto> Get(string id, [FromQuery] string? membersCursor = null, CancellationToken ct = default) => mediator.Send(new GetGroup(id, membersCursor), ct);

    public sealed record MemberBody(string Type, string Id);

    [HttpPost("{id}/members")]
    [RequirePermission(Permission.GroupsWrite)]
    public async Task<IActionResult> AddMember(string id, [FromBody] MemberBody body, CancellationToken ct)
    {
        await mediator.Send(new ChangeGroupMember(id, body.Type, body.Id, true), ct);
        return NoContent();
    }

    [HttpDelete("{id}/members/{memberId}")]
    [RequirePermission(Permission.GroupsWrite)]
    public async Task<IActionResult> RemoveMember(string id, string memberId, CancellationToken ct)
    {
        await mediator.Send(new ChangeGroupMember(id, "user", memberId, false), ct);
        return NoContent();
    }
}

[ApiController]
[Route("api/resources")]
public sealed class ResourcesController(ISender mediator) : ControllerBase
{
    [HttpPost]
    [RequirePermission(Permission.ResourcesWrite)]
    public async Task<IActionResult> Create([FromBody] CreateResource body, CancellationToken ct)
    {
        DirectoryUser created = await mediator.Send(body, ct);
        return Created($"/api/users/{created.Id}", created);
    }
}

[ApiController]
[Route("api/roles")]
public sealed class RolesController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.RolesRead)]
    public Task<RolesDto> List(CancellationToken ct) => mediator.Send(new GetRoles(), ct);
}
