using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Roles;

/// <summary>
/// Administrative units (admin center Roles › Administrative units, inventory A-032): BlueID's organisational units, their people
/// and the admins whose role covers only that unit (scope ORG_UNIT). BlueID owns them; BlueAdmin reads and writes through /admin/v1.
/// </summary>
public sealed record OrgUnitRow(string Id, string? ParentId, string Name, string Path);

public sealed record OrgUnitListDto(SourceDto<IReadOnlyList<OrgUnitRow>> Units, bool CanEdit);

public sealed record OrgUnitMember(string Id, string DisplayName, string UserPrincipalName);

public sealed record ScopedAdmin(string AssignmentId, string Role, string UserId, string? UserPrincipalName, bool IsGroup = false);

public sealed record OrgUnitDetailDto(OrgUnitRow Unit, SourceDto<IReadOnlyList<OrgUnitMember>> Members, string? MembersNextCursor,
    SourceDto<IReadOnlyList<ScopedAdmin>> Admins, IReadOnlyList<string> ScopableRoles, bool CanEdit, bool CanEditMembers,
    SourceDto<IReadOnlyList<OrgUnitGroup>> Groups, bool MoreGroups, bool CanEditGroups);

public sealed record OrgUnitGroup(string Id, string DisplayName, string? Mail);

public sealed record ListOrgUnits : IRequest<OrgUnitListDto>;

public sealed record GetOrgUnit(string Id, string? MembersCursor) : IRequest<OrgUnitDetailDto>;

public sealed record CreateOrgUnit(string? Name, string? ParentId) : IRequest<OrgUnitRow>;

public sealed record UpdateOrgUnit(string Id, string? Name, string? ParentId, bool MoveToRoot) : IRequest<OrgUnitRow>;

public sealed record DeleteOrgUnit(string Id) : IRequest<Unit>;

public sealed record SetOrgUnitMembers(string Id, IReadOnlyList<string>? Add, IReadOnlyList<string>? Remove) : IRequest<Unit>;

public sealed record SetOrgUnitGroups(string Id, IReadOnlyList<string>? Add, IReadOnlyList<string>? Remove) : IRequest<Unit>;

public sealed record AssignScopedAdmin(string Id, string Role, string UserId) : IRequest<Unit>;

internal static class OrgUnitTree
{
    public const int MaxName = 128;

    /// <summary>Rows sorted as a tree (parent first, then its units by name) with the full path "A › B › C".</summary>
    public static IReadOnlyList<OrgUnitRow> Rows(IReadOnlyList<OrgUnit> units)
    {
        var byId = units.ToDictionary(u => u.Id, StringComparer.Ordinal);
        string PathOf(OrgUnit u)
        {
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (OrgUnit? at = u; at is not null && seen.Add(at.Id); at = at.ParentId is not null && byId.TryGetValue(at.ParentId, out var p) ? p : null)
            {
                names.Add(at.Name);
            }
            names.Reverse();
            return string.Join(" › ", names);
        }
        return units.Select(u => new OrgUnitRow(u.Id, u.ParentId, u.Name, PathOf(u)))
            .OrderBy(r => r.Path, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static async Task<OrgUnitRow> FindAsync(IBlueIdAdmin blueIdAdmin, string id, CancellationToken ct) =>
        Rows((await blueIdAdmin.ListOrgUnitsAsync(ct)).OrThrow()).FirstOrDefault(u => u.Id == id) ?? throw AppException.NotFound("org_unit_not_found");

    public static string CheckName(string? name)
    {
        var n = name?.Trim() ?? "";
        if (n.Length is 0 or > MaxName) throw AppException.Invalid("org_unit_name_invalid", "name");
        return n;
    }
}

public sealed class ListOrgUnitsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<ListOrgUnits, OrgUnitListDto>
{
    public async Task<OrgUnitListDto> Handle(ListOrgUnits r, CancellationToken ct) => new(
        SourceDto.From(Systems.BlueId, (await blueIdAdmin.ListOrgUnitsAsync(ct)).Map(OrgUnitTree.Rows)),
        blueIdAdmin.AdminApiEnabled && admin.Has(Permission.OrgUnitsWrite));
}

public sealed class GetOrgUnitHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<GetOrgUnit, OrgUnitDetailDto>
{
    public async Task<OrgUnitDetailDto> Handle(GetOrgUnit r, CancellationToken ct)
    {
        var unit = await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        var membersTask = directory.ListUsersAsync(new UserQuery { Filter = $"orgUnitId eq {DirectoryFilter.Quote(r.Id)}", OrderBy = "displayName", Top = 100, Cursor = r.MembersCursor }, ct);
        var assignmentsTask = blueIdAdmin.ListAdminRoleAssignmentsAsync(ct);
        var rolesTask = blueIdAdmin.ListAdminRolesAsync(ct);
        var groupsTask = blueIdAdmin.ListGroupsAsync(new UserQuery { Filter = $"orgUnitId eq {DirectoryFilter.Quote(r.Id)}", Top = 200 }, ct);
        await Task.WhenAll(membersTask, assignmentsTask, rolesTask, groupsTask);
        // A BlueID before contract 1.48 does not know the filter: groups have no unit there.
        var groups = groupsTask.Result.State == SourceState.Rejected
            ? SourceDto.Awaiting<IReadOnlyList<OrgUnitGroup>>(Systems.BlueId, "B-40")
            : SourceDto.From(Systems.BlueId, groupsTask.Result.Map<IReadOnlyList<OrgUnitGroup>>(p => p.Items.Select(g => new OrgUnitGroup(g.Id, g.DisplayName, g.Mail)).ToList()));
        var members = membersTask.Result;
        return new OrgUnitDetailDto(
            unit,
            SourceDto.From(Systems.BlueId, members.Map<IReadOnlyList<OrgUnitMember>>(p => p.Items.Select(u => new OrgUnitMember(u.Id, u.DisplayName, u.UserPrincipalName)).ToList())),
            members.Value?.NextCursor,
            SourceDto.From(Systems.BlueId, assignmentsTask.Result.Map<IReadOnlyList<ScopedAdmin>>(l => l
                .Where(a => a.Scope == "ORG_UNIT" && a.OrgUnitId == r.Id && (a.UserId is null) != (a.GroupId is null))
                .Select(a => new ScopedAdmin(a.Id, a.Role, a.UserId ?? a.GroupId!, a.UserPrincipalName ?? a.GroupName, a.UserId is null)).ToList())),
            (rolesTask.Result.Value ?? []).Where(d => d.Source == "blueid" && d.Scopes.Contains("ORG_UNIT")).Select(d => d.Code).ToList(),
            blueIdAdmin.AdminApiEnabled && admin.Has(Permission.OrgUnitsWrite), blueIdAdmin.AdminApiEnabled && admin.Has(Permission.UsersWrite),
            groups, groupsTask.Result.Value?.NextCursor is not null, groups.Ok && admin.Has(Permission.GroupsWrite));
    }
}

public sealed class CreateOrgUnitHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<CreateOrgUnit, OrgUnitRow>
{
    public async Task<OrgUnitRow> Handle(CreateOrgUnit r, CancellationToken ct)
    {
        var name = OrgUnitTree.CheckName(r.Name);
        var created = (await blueIdAdmin.CreateOrgUnitAsync(name, string.IsNullOrWhiteSpace(r.ParentId) ? null : r.ParentId, ct)).OrThrow();
        return await OrgUnitTree.FindAsync(blueIdAdmin, created.Id, ct);
    }
}

public sealed class UpdateOrgUnitHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<UpdateOrgUnit, OrgUnitRow>
{
    public async Task<OrgUnitRow> Handle(UpdateOrgUnit r, CancellationToken ct)
    {
        var name = r.Name is null ? null : OrgUnitTree.CheckName(r.Name);
        var parent = string.IsNullOrWhiteSpace(r.ParentId) ? null : r.ParentId;
        if (name is null && parent is null && !r.MoveToRoot) throw AppException.Invalid("no_changes");
        if (parent == r.Id) throw AppException.Invalid("org_unit_cycle", "parentId");
        var current = await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        (await blueIdAdmin.UpdateOrgUnitAsync(r.Id, name, parent, r.MoveToRoot && parent is null, current.Name, ct)).OrThrow();
        return await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
    }
}

public sealed class DeleteOrgUnitHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DeleteOrgUnit, Unit>
{
    public async Task<Unit> Handle(DeleteOrgUnit r, CancellationToken ct)
    {
        var current = await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        (await blueIdAdmin.DeleteOrgUnitAsync(r.Id, current.Name, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed class SetOrgUnitMembersHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetOrgUnitMembers, Unit>
{
    public const int Max = 100;

    public async Task<Unit> Handle(SetOrgUnitMembers r, CancellationToken ct)
    {
        var add = (r.Add ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        var remove = (r.Remove ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (add.Count + remove.Count == 0) throw AppException.Invalid("no_changes");
        if (add.Count + remove.Count > Max) throw AppException.Invalid("too_many_users", "add");
        await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        // A person is in one unit at most (BlueID orgUnitId): adding moves them here, removing leaves them in none.
        foreach (var id in add) (await blueIdAdmin.SetUserOrgUnitAsync(id, r.Id, null, ct)).OrThrow();
        foreach (var id in remove)
        {
            // Someone else may have moved the person since the list was read.
            var person = await blueIdAdmin.GetUserAsync(id, ct);
            if (person.IsOk && person.Value!.OrgUnitId != r.Id) continue;
            (await blueIdAdmin.SetUserOrgUnitAsync(id, null, null, ct)).OrThrow();
        }
        return Unit.Value;
    }
}

public sealed class SetOrgUnitGroupsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetOrgUnitGroups, Unit>
{
    public async Task<Unit> Handle(SetOrgUnitGroups r, CancellationToken ct)
    {
        var add = (r.Add ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        var remove = (r.Remove ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (add.Count + remove.Count == 0) throw AppException.Invalid("no_changes");
        if (add.Count + remove.Count > SetOrgUnitMembersHandler.Max) throw AppException.Invalid("too_many_groups", "add");
        await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        foreach (var (id, unit) in add.Select(i => (i, (string?)r.Id)).Concat(remove.Select(i => (i, (string?)null))))
        {
            var group = (await blueIdAdmin.GetGroupAsync(id, ct)).OrThrow();
            // Someone else may have moved the group since the list was read.
            if (unit is null && group.OrgUnitId != r.Id) continue;
            (await blueIdAdmin.SetGroupOrgUnitAsync(id, unit, group.DisplayName, ct)).OrThrow();
        }
        return Unit.Value;
    }
}

public sealed class AssignScopedAdminHandler(IBlueIdAdmin blueIdAdmin, IClock clock, IAppSettings settings, ICurrentAdmin admin) : IRequestHandler<AssignScopedAdmin, Unit>
{
    public async Task<Unit> Handle(AssignScopedAdmin r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.UserId)) throw AppException.Invalid("user_required", "userId");
        if (!admin.Has(Permission.RolesWrite)) throw AppException.Forbidden();
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        await OrgUnitTree.FindAsync(blueIdAdmin, r.Id, ct);
        var definitions = (await blueIdAdmin.ListAdminRolesAsync(ct)).OrThrow();
        if (!definitions.Any(d => d.Source == "blueid" && d.Code == r.Role && d.Scopes.Contains("ORG_UNIT"))) throw AppException.Invalid("scope_not_allowed", "role");
        (await blueIdAdmin.AssignAdminRoleInOrgUnitAsync(r.UserId, r.Role, r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}
