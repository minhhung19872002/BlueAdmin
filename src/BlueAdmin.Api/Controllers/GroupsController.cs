using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Groups;
using BlueAdmin.Application.Features.Roles;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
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
    [RequirePermission(Permission.GroupsRead, UnitScoped = true)]
    public Task<GroupListDto> List([FromQuery] string? type = null, [FromQuery] string? search = null, [FromQuery] int top = 50, [FromQuery] string? cursor = null, [FromQuery] bool ownerless = false, [FromQuery] bool roleAssignable = false, CancellationToken ct = default) =>
        mediator.Send(new ListGroups(type, search, top, cursor, ownerless, roleAssignable), ct);

    [HttpGet("export")]
    [RequirePermission(Permission.GroupsRead, UnitScoped = true)]
    public async Task<IActionResult> Export([FromQuery] string? type = null, [FromQuery] string? search = null, [FromQuery] bool ownerless = false, CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportGroups(type, search, ownerless), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"groups-{(string.IsNullOrEmpty(type) ? "all" : type.ToLowerInvariant())}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    /// <summary>Group naming and expiry (contract 1.28, B-22).</summary>
    [HttpGet("policy")]
    [RequirePermission(Permission.GroupsRead)]
    public async Task<GroupPolicyDto> Policy(CancellationToken ct)
    {
        var dto = await mediator.Send(new GetGroupPolicy(), ct);
        if (dto.ETag is not null) Response.Headers.ETag = dto.ETag;
        return dto;
    }

    [HttpPut("policy")]
    [RequirePermission(Permission.GroupPoliciesWrite)]
    public async Task<GroupPolicyDto> SavePolicy([FromBody] GroupPolicy body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct)
    {
        var dto = await mediator.Send(new SaveGroupPolicy(body, ifMatch), ct);
        if (dto.ETag is not null) Response.Headers.ETag = dto.ETag;
        return dto;
    }

    /// <summary>Ownerless group policy (docs/11 M-133): kept by BlueAdmin; "notify" emails members of groups nobody owns.</summary>
    [HttpGet("ownerless-policy")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<OwnerlessPolicyDto> OwnerlessPolicy(CancellationToken ct) => mediator.Send(new GetOwnerlessPolicy(), ct);

    public sealed record OwnerlessPolicyBody(int MembersToNotify, string? Note, int Weeks = 0);

    [HttpPut("ownerless-policy")]
    [RequirePermission(Permission.GroupPoliciesWrite)]
    public Task<OwnerlessPolicyDto> SaveOwnerlessPolicy([FromBody] OwnerlessPolicyBody b, CancellationToken ct) =>
        mediator.Send(new SaveOwnerlessPolicy(b.MembersToNotify, b.Note, b.Weeks), ct);

    [HttpPost("ownerless-policy/notify")]
    [RequirePermission(Permission.GroupPoliciesWrite)]
    public Task<BlueAdmin.Application.Features.Users.OperationDto> NotifyOwnerless(CancellationToken ct) => mediator.Send(new NotifyOwnerlessGroups(), ct);

    [HttpGet("{id}/expiration")]
    [RequirePermission(Permission.GroupsRead, UnitScoped = true)]
    public Task<SourceDto<GroupExpiration>> Expiration(string id, CancellationToken ct) => mediator.Send(new GetGroupExpiration(id), ct);

    public sealed record RenewBody(string? DisplayName);

    [HttpPost("{id}/renew")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<GroupExpiration> Renew(string id, [FromBody] RenewBody? b, CancellationToken ct) => mediator.Send(new RenewGroup(id, b?.DisplayName), ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.GroupsRead, UnitScoped = true)]
    public Task<GroupDetailDto> Get(string id, [FromQuery] string? membersCursor = null, CancellationToken ct = default) => mediator.Send(new GetGroup(id, membersCursor), ct);

    public sealed record CreateBody(string DisplayName, string Type, string? Description, string? MailLocalPart, string? Domain, string Membership, string? DynamicRule, string? Visibility, string? OrgUnitId, bool? AllowGuests = null, bool IsAssignableToRole = false);

    [HttpPost]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<DirectoryGroup> Create([FromBody] CreateBody b, CancellationToken ct) =>
        mediator.Send(new CreateGroup(b.DisplayName, b.Type, b.Description, b.MailLocalPart, b.Domain, b.Membership, b.DynamicRule, b.Visibility, b.OrgUnitId, b.AllowGuests, b.IsAssignableToRole), ct);

    /// <summary>Units an admin of some units may add groups to (docs/11 M-144).</summary>
    [HttpGet("units")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<SourceDto<IReadOnlyList<OrgUnit>>> Units(CancellationToken ct) => mediator.Send(new BlueAdmin.Application.Features.Users.GetUserUnits(Permission.GroupsWrite), ct);

    public sealed record UpdateBody(string? DisplayName, string? Description, string? Visibility, string? DynamicRule, string? MailLocalPart, string? Domain, bool? AllowGuests = null);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<DirectoryGroup> Update(string id, [FromBody] UpdateBody b, CancellationToken ct) =>
        mediator.Send(new UpdateGroup(id, b.DisplayName, b.Description, b.Visibility, b.DynamicRule, b.MailLocalPart, b.Domain, b.AllowGuests), ct);

    /// <summary>The mail side of a group at BlueMail (P-MAIL-22). For the whole organization only: BlueMail knows no organization units.</summary>
    [HttpGet("{id}/mail")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<SourceDto<MailGroup>> Mail(string id, CancellationToken ct) => mediator.Send(new GetGroupMail(id), ct);

    public sealed record MailBody(bool? AllowExternalSenders, IReadOnlyList<string>? Contacts, string? Name, bool? CopyToMembers = null);

    [HttpPatch("{id}/mail")]
    [RequirePermission(Permission.GroupsWrite)]
    public Task<MailGroup> UpdateMail(string id, [FromBody] MailBody b, [FromHeader(Name = "If-Match")] string? etag, CancellationToken ct) =>
        mediator.Send(new UpdateGroupMail(id, etag, b.AllowExternalSenders, b.Contacts, b.Name, b.CopyToMembers), ct);

    /// <summary>The shared mailbox, chat space and site of a collaboration group (docs/11 M-104).</summary>
    [HttpGet("{id}/parts")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<IReadOnlyList<GroupPartDto>> Parts(string id, CancellationToken ct) => mediator.Send(new GetGroupParts(id), ct);

    public sealed record AliasBody(string? MailLocalPart, string? Domain);

    [HttpPost("{id}/aliases")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<DirectoryGroup> AddAlias(string id, [FromBody] AliasBody b, CancellationToken ct) => mediator.Send(new AddGroupAlias(id, b.MailLocalPart, b.Domain), ct);

    [HttpDelete("{id}/aliases/{address}")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<DirectoryGroup> RemoveAlias(string id, string address, CancellationToken ct) => mediator.Send(new RemoveGroupAlias(id, address), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteGroup(id), ct);
        return NoContent();
    }

    /// <summary>Deleted groups BlueID keeps for 30 days (contract 1.25, B-19).</summary>
    [HttpGet("deleted")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<SourceDto<IReadOnlyList<DeletedGroup>>> Deleted(CancellationToken ct) => mediator.Send(new GetDeletedGroups(), ct);

    [HttpPost("{id}/restore")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public Task<RestoredGroup> Restore(string id, CancellationToken ct) => mediator.Send(new RestoreGroup(id), ct);

    [HttpDelete("{id}/permanent")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public async Task<IActionResult> DeletePermanently(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteGroupPermanently(id), ct);
        return NoContent();
    }

    public sealed record OwnerBody(string UserId);

    [HttpPost("{id}/owners")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public async Task<IActionResult> AddOwner(string id, [FromBody] OwnerBody body, CancellationToken ct)
    {
        await mediator.Send(new ChangeGroupOwner(id, body.UserId, true), ct);
        return NoContent();
    }

    [HttpDelete("{id}/owners/{userId}")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public async Task<IActionResult> RemoveOwner(string id, string userId, CancellationToken ct)
    {
        await mediator.Send(new ChangeGroupOwner(id, userId, false), ct);
        return NoContent();
    }

    public sealed record LicenseBody(string Sku, IReadOnlyList<string>? DisabledPlans = null);

    public sealed record LicensePlansBody(IReadOnlyList<string> DisabledPlans);

    [HttpPost("{id}/licenses")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<string>> AssignLicense(string id, [FromBody] LicenseBody body, CancellationToken ct) => mediator.Send(new ChangeGroupLicense(id, body.Sku, true, body.DisabledPlans), ct);

    /// <summary>Turn apps of the license on or off: the whole list of those that are off (contract 1.54).</summary>
    [HttpPut("{id}/licenses/{sku}")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<GroupLicensePlans>> SetPlans(string id, string sku, [FromBody] LicensePlansBody body, CancellationToken ct) =>
        mediator.Send(new SetGroupLicensePlans(id, sku, body.DisabledPlans), ct);

    [HttpDelete("{id}/licenses/{sku}")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<string>> RemoveLicense(string id, string sku, CancellationToken ct) => mediator.Send(new ChangeGroupLicense(id, sku, false), ct);

    public sealed record MemberBody(string Type, string Id);

    [HttpPost("{id}/members")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
    public async Task<IActionResult> AddMember(string id, [FromBody] MemberBody body, CancellationToken ct)
    {
        await mediator.Send(new ChangeGroupMember(id, body.Type, body.Id, true), ct);
        return NoContent();
    }

    [HttpDelete("{id}/members/{memberId}")]
    [RequirePermission(Permission.GroupsWrite, UnitScoped = true)]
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

    [HttpGet("export")]
    [RequirePermission(Permission.RolesRead)]
    public async Task<IActionResult> Export(CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportAdmins(), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"admins-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    public sealed record AssignBody(string Role, string? UserId, string? GroupId = null);

    [HttpPost("assignments")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> Assign([FromBody] AssignBody body, CancellationToken ct)
    {
        await mediator.Send(new AssignAdminRole(body.Role, body.UserId, body.GroupId), ct);
        return NoContent();
    }

    [HttpDelete("assignments/{id}")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> Remove(string id, CancellationToken ct)
    {
        await mediator.Send(new RemoveAdminRole(id), ct);
        return NoContent();
    }

    public sealed record ProductRoleBody(string ResourceId, string Role, string? UserId, string? GroupId);

    [HttpPost("product-assignments")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> AssignProductRole([FromBody] ProductRoleBody body, CancellationToken ct)
    {
        await mediator.Send(new ChangeProductRole(body.ResourceId, body.Role, body.UserId, body.GroupId, true), ct);
        return NoContent();
    }

    [HttpPost("product-assignments/remove")]
    [RequirePermission(Permission.RolesWrite)]
    public async Task<IActionResult> RemoveProductRole([FromBody] ProductRoleBody body, CancellationToken ct)
    {
        await mediator.Send(new ChangeProductRole(body.ResourceId, body.Role, body.UserId, body.GroupId, false), ct);
        return NoContent();
    }
}
