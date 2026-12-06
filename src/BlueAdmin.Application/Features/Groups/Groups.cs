using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Groups;

public sealed record GroupCapabilities(Capability Create, Capability Edit, Capability Delete, Capability Restore, Capability Members, Capability Owners);

public sealed record GroupListDto(SourceDto<IReadOnlyList<DirectoryGroup>> Groups, string? NextCursor, GroupCapabilities Capabilities);

public sealed record GroupDetailDto(DirectoryGroup Group, SourceDto<IReadOnlyList<GroupMember>> Members, string? MembersNextCursor,
    SourceDto<IReadOnlyList<GroupMember>> Owners, GroupCapabilities Capabilities);

/// <summary>Teams and groups list (spec 6.3): security, distribution, mail-enabled security, dynamic — filtered at BlueID (contract 8.2).</summary>
public sealed record ListGroups(string? Type, string? Search, int Top, string? Cursor) : IRequest<GroupListDto>
{
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "SECURITY", "DISTRIBUTION", "MAIL_SECURITY", "DYNAMIC" };

    public static string? BuildFilter(string? type, string? search)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(type))
        {
            if (!Types.Contains(type)) throw AppException.Invalid("group_type_unknown", "type");
            parts.Add(type == "DYNAMIC" ? "membership eq \"DYNAMIC\"" : $"type eq {DirectoryFilter.Quote(type)}");
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var q = DirectoryFilter.Quote(search.Trim());
            parts.Add($"(displayName sw {q} or mail sw {q})");
        }
        return parts.Count == 0 ? null : string.Join(" and ", parts);
    }
}

public static class GroupCaps
{
    /// <summary>Contract 1.21 has only member add/remove for groups; the rest is request B-14.</summary>
    public static GroupCapabilities For(ICurrentAdmin admin) => new(
        Create: new(false, "B-14"),
        Edit: new(false, "B-14"),
        Delete: new(false, "B-14"),
        Restore: new(false, "B-14"),
        Members: new(admin.Has(Permission.GroupsWrite), null),
        Owners: new(false, "B-14"));
}

public sealed class ListGroupsHandler(IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<ListGroups, GroupListDto>
{
    public async Task<GroupListDto> Handle(ListGroups r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var result = await directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(r.Type, r.Search), Top = Math.Clamp(r.Top, 1, 200), Cursor = r.Cursor }, ct);
        return new GroupListDto(SourceDto.From(Systems.BlueId, result.Map<IReadOnlyList<DirectoryGroup>>(p => p.Items)), result.Value?.NextCursor, GroupCaps.For(admin));
    }
}

public sealed record GetGroup(string Id, string? MembersCursor) : IRequest<GroupDetailDto>;

public sealed class GetGroupHandler(IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<GetGroup, GroupDetailDto>
{
    public async Task<GroupDetailDto> Handle(GetGroup r, CancellationToken ct)
    {
        var group = await directory.GetGroupAsync(r.Id, ct);
        if (group.State == SourceState.NotFound) throw AppException.NotFound("group_not_found");
        var g = group.OrThrow();
        var members = directory.GroupMembersAsync(r.Id, r.MembersCursor, ct);
        var owners = directory.GroupOwnersAsync(r.Id, ct);
        await Task.WhenAll(members, owners);
        return new GroupDetailDto(g,
            SourceDto.From(Systems.BlueId, members.Result.Map<IReadOnlyList<GroupMember>>(p => p.Items)), members.Result.Value?.NextCursor,
            SourceDto.From(Systems.BlueId, owners.Result.Map<IReadOnlyList<GroupMember>>(p => p.Items)),
            GroupCaps.For(admin));
    }
}

public sealed record ChangeGroupMember(string GroupId, string MemberType, string MemberId, bool Add) : IRequest<Unit>;

public sealed class ChangeGroupMemberHandler(IBlueIdDirectory directory) : IRequestHandler<ChangeGroupMember, Unit>
{
    public async Task<Unit> Handle(ChangeGroupMember r, CancellationToken ct)
    {
        if (r.MemberType is not ("user" or "group")) throw AppException.Invalid("member_type_invalid", "type");
        if (string.IsNullOrWhiteSpace(r.MemberId)) throw AppException.Invalid("member_required", "id");
        if (r.Add && r.MemberType == "group" && r.MemberId == r.GroupId) throw AppException.Invalid("group_self_member", "id");
        var group = (await directory.GetGroupAsync(r.GroupId, ct)).OrThrow();
        if (group.Membership == "DYNAMIC") throw new AppException(422, "group_is_dynamic");
        (r.Add
            ? await directory.AddGroupMemberAsync(r.GroupId, r.MemberType, r.MemberId, group.DisplayName, ct)
            : await directory.RemoveGroupMemberAsync(r.GroupId, r.MemberId, group.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

// ---------- resources: rooms, equipment, shared mailboxes (BlueID contract 8.6) ----------

public sealed record CreateResource(string Kind, string UserNameLocalPart, string Domain, string DisplayName, int? Capacity, string? Location, string? ManagerId)
    : IRequest<DirectoryUser>;

public sealed class CreateResourceHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<CreateResource, DirectoryUser>
{
    public async Task<DirectoryUser> Handle(CreateResource r, CancellationToken ct)
    {
        if (r.Kind is not ("SHARED_MAILBOX" or "ROOM" or "EQUIPMENT")) throw AppException.Invalid("resource_kind_invalid", "kind");
        if (string.IsNullOrWhiteSpace(r.DisplayName) || r.DisplayName.Length > 256) throw AppException.Invalid("display_name_invalid", "displayName");
        if (r.Capacity is not null && (r.Kind != "ROOM" || r.Capacity is < 1 or > 100_000)) throw AppException.Invalid("capacity_invalid", "capacity");
        if (r.Location is { Length: > 256 }) throw AppException.Invalid("too_long", "location");
        CreateUserHandler.Validate(new CreateUser(r.UserNameLocalPart, r.Domain, r.DisplayName, null, null, null, null, null, null, null, null, null, null, null));
        if (!blueIdAdmin.AdminApiEnabled) throw new AppException(501, "awaiting_blueid", "B-02");
        var domain = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(d => string.Equals(d.Name, r.Domain, StringComparison.OrdinalIgnoreCase) && d.Verified)
            ?? throw AppException.Invalid("domain_not_verified", "domain");
        return (await blueIdAdmin.CreateResourceAccountAsync(r.Kind, r.UserNameLocalPart.Trim() + "@" + domain.Name, r.DisplayName.Trim(), r.Capacity, r.Location, r.ManagerId, ct)).OrThrow();
    }
}
