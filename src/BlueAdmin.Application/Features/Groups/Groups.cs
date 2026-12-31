using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Groups;

public sealed record GroupCapabilities(Capability Create, Capability Edit, Capability Delete, Capability Restore, Capability Members, Capability Owners, Capability Licenses);

public sealed record GroupListDto(SourceDto<IReadOnlyList<DirectoryGroup>> Groups, string? NextCursor, GroupCapabilities Capabilities);

public sealed record GroupDetailDto(DirectoryGroup Group, SourceDto<IReadOnlyList<GroupMember>> Members, string? MembersNextCursor,
    SourceDto<IReadOnlyList<GroupMember>> Owners, SourceDto<IReadOnlyList<string>> Licenses, GroupCapabilities Capabilities, string? OrgUnitName,
    IReadOnlyList<GroupLicensePlans>? LicensePlans = null);

/// <summary>Teams and groups list (spec 6.3): security, distribution, mail-enabled security, dynamic — filtered at BlueID (contract 8.2).</summary>
public sealed record ListGroups(string? Type, string? Search, int Top, string? Cursor, bool Ownerless = false, bool RoleAssignable = false) : IRequest<GroupListDto>
{
    /// <summary>Groups looked through for one page of the ownerless filter: each group's owners are read (all of them with a BlueID before contract 1.90).</summary>
    public const int OwnerlessStep = 500;

    /// <summary>Most groups looked through in one go: for a page while none is found, for an export and for the emails to members.</summary>
    public const int MaxOwnerlessScan = 5000;

    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { GroupRules.Collaboration, "SECURITY", "DISTRIBUTION", "MAIL_SECURITY", "DYNAMIC" };

    public static string? BuildFilter(string? type, string? search, bool roleAssignable = false)
    {
        var parts = new List<string>();
        if (roleAssignable) parts.Add("isAssignableToRole eq true");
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
    /// <summary>Create, edit, delete, owners (B-14) and group licences (B-12) are in /admin/v1 (contract 1.23); restoring a deleted group since 1.25 (B-19).
    /// An admin of some units has them on the groups of those units (contract 1.48, B-40), never the licences.</summary>
    public static GroupCapabilities For(ICurrentAdmin admin, bool adminApi, DirectoryGroup? group = null)
    {
        var write = group is null ? admin.HasInUnit(Permission.GroupsWrite) : UnitRules.MayCreateIn(admin, group.OrgUnitId, Permission.GroupsWrite);
        Capability AdminApi(bool allowed) => adminApi ? new(allowed, null) : new(false, "B-02");
        return new(
            Create: AdminApi(write),
            Edit: AdminApi(write),
            Delete: AdminApi(write),
            Restore: AdminApi(write),
            Members: new(write, null),
            Owners: AdminApi(write),
            Licenses: AdminApi(admin.Has(Permission.LicensesWrite)));
    }
}

public sealed class ListGroupsHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<ListGroups, GroupListDto>
{
    public async Task<GroupListDto> Handle(ListGroups r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        if (r.Ownerless) return await OwnerlessAsync(r, ct);
        var result = await directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(r.Type, r.Search, r.RoleAssignable), Top = Math.Clamp(r.Top, 1, 200), Cursor = r.Cursor }, ct);
        return new GroupListDto(SourceDto.From(Systems.BlueId, result.Map<IReadOnlyList<DirectoryGroup>>(p => p.Items)), result.Value?.NextCursor, GroupCaps.For(admin, blueIdAdmin.AdminApiEnabled));
    }

    /// <summary>The next page goes on where this one stopped looking, so groups past the first ones are not taken for "has an owner".</summary>
    private async Task<GroupListDto> OwnerlessAsync(ListGroups r, CancellationToken ct)
    {
        var found = await OwnerlessScan.ReadAsync(directory, r.Type, r.Search, r.Cursor, false, ct);
        return new(SourceDto.From(Systems.BlueId, found.Map(p => p.Items)), found.Value?.NextCursor, GroupCaps.For(admin, blueIdAdmin.AdminApiEnabled));
    }
}

/// <summary>
/// Groups nobody owns ("Ownerless groups" in the Microsoft 365 admin center): no one gets the expiry notices or can manage members
/// on their own. Looks through the groups of the type and search, the owners of four at a time. BlueID leaves out the groups with an owner
/// (contract 1.90, B-62); one before that hands out every group, and reading the owners gives the same list.
/// </summary>
public static class OwnerlessScan
{
    /// <summary>
    /// Fails when the owners of any group could not be read: a list that leaves such groups out would look complete. The cursor is BlueID's,
    /// null once every group was looked at.
    /// </summary>
    /// <param name="everything">On to the end (at most <see cref="ListGroups.MaxOwnerlessScan"/> groups) instead of one page's worth.</param>
    public static async Task<SourceResult<Page<DirectoryGroup>>> ReadAsync(IBlueIdDirectory directory, string? type, string? search, string? cursor, bool everything, CancellationToken ct)
    {
        var ownerless = new System.Collections.Concurrent.ConcurrentBag<DirectoryGroup>();
        var failed = new System.Collections.Concurrent.ConcurrentBag<SourceResult<Page<GroupMember>>>();
        var scanned = 0;
        do
        {
            var page = await directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(type, search), Top = 100, Cursor = cursor, HasOwner = false }, ct);
            if (!page.IsOk) return page;
            await Parallel.ForEachAsync(page.Value!.Items, new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct }, async (g, token) =>
            {
                if (!failed.IsEmpty) return;
                var owners = await directory.GroupOwnersAsync(g.Id, token);
                if (owners.IsOk)
                {
                    if (owners.Value!.Items.Count == 0) ownerless.Add(g);
                }
                else if (owners.State != SourceState.NotFound) failed.Add(owners); // Not found: deleted since the list was read.
            });
            if (failed.TryPeek(out var failure)) return failure.Forward<Page<DirectoryGroup>>();
            scanned += page.Value.Items.Count;
            cursor = page.Value.NextCursor;
        }
        while (cursor is not null && scanned < ListGroups.MaxOwnerlessScan && (everything || scanned < ListGroups.OwnerlessStep || ownerless.IsEmpty));
        return SourceResult<Page<DirectoryGroup>>.Ok(new Page<DirectoryGroup>(ownerless.OrderBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList(), cursor));
    }
}

/// <summary>The groups the list shows (type, search, ownerless) as CSV (admin center "Export", inventory A-022): BlueAdmin pages through BlueID's list.</summary>
public sealed record ExportGroups(string? Type, string? Search, bool Ownerless = false) : IRequest<string>
{
    public const int MaxRows = 99_900;
}

public sealed class ExportGroupsHandler(IBlueIdDirectory directory, IActionRecorder recorder) : IRequestHandler<ExportGroups, string>
{
    public async Task<string> Handle(ExportGroups r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append("displayName,mail,type,membership,visibility,description,createdAt,id\r\n");
        var rows = 0;
        void Append(IReadOnlyList<DirectoryGroup> groups)
        {
            foreach (var g in groups)
            {
                if (++rows > ExportGroups.MaxRows) throw AppException.Invalid(Csv.TooManyRows);
                sb.AppendJoin(',', new[]
                {
                    g.DisplayName, g.Mail ?? "", g.Type, g.Membership, g.Visibility ?? "", g.Description ?? "",
                    g.CreatedAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "", g.Id,
                }.Select(Csv.Escape)).Append("\r\n");
            }
        }

        if (r.Ownerless)
        {
            var found = (await OwnerlessScan.ReadAsync(directory, r.Type, r.Search, null, true, ct)).OrThrow();
            if (found.NextCursor is not null) throw AppException.Invalid(Csv.TooManyRows);
            Append(found.Items);
        }
        else
        {
            string? cursor = null;
            do
            {
                var page = (await directory.ListGroupsAsync(new UserQuery { Filter = ListGroups.BuildFilter(r.Type, r.Search), Top = 999, Cursor = cursor }, ct)).OrThrow();
                Append(page.Items);
                cursor = page.NextCursor;
            }
            while (cursor is not null);
        }
        await recorder.RecordAsync("group.export", "groups", string.IsNullOrEmpty(r.Type) ? "all" : r.Type, null, true,
            details: new Dictionary<string, string>
            {
                ["rows"] = rows.ToString(System.Globalization.CultureInfo.InvariantCulture), ["ownerless"] = r.Ownerless ? "true" : "false",
            }, ct: ct);
        return sb.ToString();
    }
}

public sealed record GetGroup(string Id, string? MembersCursor) : IRequest<GroupDetailDto>;

public sealed class GetGroupHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetGroup, GroupDetailDto>
{
    public async Task<GroupDetailDto> Handle(GetGroup r, CancellationToken ct)
    {
        var group = await directory.GetGroupAsync(r.Id, ct);
        if (group.State == SourceState.NotFound) throw AppException.NotFound("group_not_found");
        var g = group.OrThrow();
        var members = directory.GroupMembersAsync(r.Id, r.MembersCursor, ct);
        var owners = directory.GroupOwnersAsync(r.Id, ct);
        var licenses = blueIdAdmin.ListGroupLicensesAsync(r.Id, ct);
        var units = g.OrgUnitId is null ? null : Users.UnitRules.ReadAsync(blueIdAdmin, admin, ct);
        await Task.WhenAll(members, owners, licenses);
        var plans = licenses.Result.Value is { Count: > 0 } ? (await blueIdAdmin.ListGroupLicensePlansAsync(r.Id, ct)).Value : null;
        return new GroupDetailDto(g,
            SourceDto.From(Systems.BlueId, members.Result.Map<IReadOnlyList<GroupMember>>(p => p.Items)), members.Result.Value?.NextCursor,
            SourceDto.From(Systems.BlueId, owners.Result.Map<IReadOnlyList<GroupMember>>(p => p.Items)),
            SourceDto.From(Systems.BlueId, licenses.Result),
            GroupCaps.For(admin, blueIdAdmin.AdminApiEnabled, g),
            units is null ? null : (await units).Value?.FirstOrDefault(u => u.Id == g.OrgUnitId)?.Name,
            plans);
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
        if (r.Add && r.MemberType == "group" && group.Type == GroupRules.Collaboration) throw new AppException(422, "group_nesting_not_allowed");
        (r.Add
            ? await directory.AddGroupMemberAsync(r.GroupId, r.MemberType, r.MemberId, group.DisplayName, ct)
            : await directory.RemoveGroupMemberAsync(r.GroupId, r.MemberId, group.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

// ---------- create, edit, delete, owners, licences (contract 1.23: B-14, B-12) ----------

public sealed record CreateGroup(string DisplayName, string Type, string? Description, string? MailLocalPart, string? Domain, string Membership, string? DynamicRule, string? Visibility,
    string? OrgUnitId = null, bool? AllowGuests = null, bool IsAssignableToRole = false) : IRequest<DirectoryGroup>;

public sealed class CreateGroupHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<CreateGroup, DirectoryGroup>
{
    private static readonly HashSet<string> Kinds = new(StringComparer.Ordinal) { GroupRules.Collaboration, "SECURITY", "DISTRIBUTION", "MAIL_SECURITY" };

    public async Task<DirectoryGroup> Handle(CreateGroup r, CancellationToken ct)
    {
        GroupRules.Name(r.DisplayName);
        GroupRules.Description(r.Description);
        GroupRules.Visibility(r.Visibility);
        if (!Kinds.Contains(r.Type)) throw AppException.Invalid("group_type_unknown", "type");
        if (r.Membership is not ("ASSIGNED" or "DYNAMIC")) throw AppException.Invalid("group_membership_invalid", "membership");
        if (r.Membership == "DYNAMIC") GroupRules.Rule(r.DynamicRule);
        else if (!string.IsNullOrEmpty(r.DynamicRule)) throw AppException.Invalid("dynamic_rule_not_dynamic", "dynamicRule");
        if (r.AllowGuests is not null && r.Type != GroupRules.Collaboration) throw AppException.Invalid("group_guest_setting_not_allowed", "allowGuests");
        if (r.IsAssignableToRole)
        {
            if (r.Type != "SECURITY" || r.Membership != "ASSIGNED") throw AppException.Invalid("group_role_assignable_invalid", "isAssignableToRole");
            if (!admin.Has(Permission.RolesWrite)) throw new AppException(403, "group_is_privileged", field: "isAssignableToRole");
            // An older BlueID would leave the mark out and make an ordinary group.
            if (!Roles.RoleRules.ForGroups((await blueIdAdmin.ListAdminRolesAsync(ct)).OrThrow())) throw new AppException(501, "awaiting_blueid", "B-57");
        }
        // An admin of some units adds groups there only, and a rule would look at the whole organization (contract 1.48, 8.7).
        var unit = Blank(r.OrgUnitId);
        if (!UnitRules.MayCreateIn(admin, unit, Permission.GroupsWrite)) throw new AppException(403, "org_unit_outside_scope", field: "orgUnitId");
        if (r.Membership == "DYNAMIC" && !admin.Has(Permission.GroupsWrite)) throw new AppException(403, "group_rule_tenant_wide", field: "membership");
        // Mail-enabled kinds need an address on one of the tenant's verified domains; a security group has none.
        var mail = r.Type == "SECURITY" ? null : await GroupRules.AddressAsync(directory, r.MailLocalPart, r.Domain, ct);
        var created = await blueIdAdmin.CreateGroupAsync(new NewGroup(r.DisplayName.Trim(), r.Type, Blank(r.Description), mail, r.Membership,
            r.Membership == "DYNAMIC" ? r.DynamicRule!.Trim() : null, r.Visibility, unit, r.Type == GroupRules.Collaboration ? r.AllowGuests ?? false : null, r.IsAssignableToRole), ct);
        // A BlueID before contract 1.84 cannot read the kind and refuses the whole request.
        if (r.Type == GroupRules.Collaboration && created is { State: SourceState.Rejected, ErrorCode: "bad_request" }) throw new AppException(501, "awaiting_blueid", "B-59");
        return created.OrThrow();
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

public sealed record UpdateGroup(string Id, string? DisplayName, string? Description, string? Visibility, string? DynamicRule,
    string? MailLocalPart = null, string? Domain = null, bool? AllowGuests = null) : IRequest<DirectoryGroup>;

public sealed class UpdateGroupHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<UpdateGroup, DirectoryGroup>
{
    public async Task<DirectoryGroup> Handle(UpdateGroup r, CancellationToken ct)
    {
        var group = (await directory.GetGroupAsync(r.Id, ct)).OrThrow();
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (r.DisplayName is not null && r.DisplayName.Trim() != group.DisplayName) changes["displayName"] = GroupRules.Name(r.DisplayName);
        // At BlueID null leaves a field as it is and "" clears it (contract 8.4).
        if (r.Description is not null && r.Description.Trim() != (group.Description ?? "")) changes["description"] = GroupRules.Description(r.Description) ?? "";
        if (r.Visibility is not null && r.Visibility != group.Visibility) changes["visibility"] = GroupRules.Visibility(r.Visibility);
        if (r.AllowGuests is { } guests && guests != group.AllowGuests)
        {
            if (group.Type != GroupRules.Collaboration) throw AppException.Invalid("group_guest_setting_not_allowed", "allowGuests");
            changes["allowGuests"] = guests;
        }
        if (r.DynamicRule is not null && r.DynamicRule.Trim() != (group.DynamicRule ?? ""))
        {
            if (group.Membership != "DYNAMIC") throw AppException.Invalid("dynamic_rule_not_dynamic", "dynamicRule");
            changes["dynamicRule"] = GroupRules.Rule(r.DynamicRule);
        }
        if (r.MailLocalPart is not null || r.Domain is not null)
        {
            // A plain security group has no address to change (docs/11 M-113).
            if (group.Type == "SECURITY") throw AppException.Invalid("group_without_mail", "mailLocalPart");
            var mail = await GroupRules.AddressAsync(directory, r.MailLocalPart, r.Domain, ct);
            if (!string.Equals(mail, group.Mail, StringComparison.OrdinalIgnoreCase)) changes["mail"] = mail;
        }
        if (changes.Count == 0) return group;
        return (await blueIdAdmin.UpdateGroupAsync(r.Id, changes, group.DisplayName, ct)).OrThrow();
    }
}

/// <summary>One more address, or one fewer, that reaches the members of a group with mail (docs/11 M-113; BlueID contract 1.44).</summary>
public sealed record AddGroupAlias(string Id, string? MailLocalPart, string? Domain) : IRequest<DirectoryGroup>;

public sealed class AddGroupAliasHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<AddGroupAlias, DirectoryGroup>
{
    public async Task<DirectoryGroup> Handle(AddGroupAlias r, CancellationToken ct)
    {
        var group = (await directory.GetGroupAsync(r.Id, ct)).OrThrow();
        if (group.Type == "SECURITY") throw AppException.Invalid("group_without_mail", "mailLocalPart");
        var address = await GroupRules.AddressAsync(directory, r.MailLocalPart, r.Domain, ct);
        return (await blueIdAdmin.ChangeGroupAliasAsync(r.Id, address, true, group.DisplayName, ct)).OrThrow();
    }
}

public sealed record RemoveGroupAlias(string Id, string Address) : IRequest<DirectoryGroup>;

public sealed class RemoveGroupAliasHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<RemoveGroupAlias, DirectoryGroup>
{
    public async Task<DirectoryGroup> Handle(RemoveGroupAlias r, CancellationToken ct)
    {
        var group = (await directory.GetGroupAsync(r.Id, ct)).OrThrow();
        return (await blueIdAdmin.ChangeGroupAliasAsync(r.Id, r.Address, false, group.DisplayName, ct)).OrThrow();
    }
}

public sealed record GetDeletedGroups : IRequest<SourceDto<IReadOnlyList<DeletedGroup>>>;

public sealed class GetDeletedGroupsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetDeletedGroups, SourceDto<IReadOnlyList<DeletedGroup>>>
{
    public async Task<SourceDto<IReadOnlyList<DeletedGroup>>> Handle(GetDeletedGroups r, CancellationToken ct) => blueIdAdmin.AdminApiEnabled
        ? SourceDto.From(Systems.BlueId, (await blueIdAdmin.ListDeletedGroupsAsync(ct)).Map<IReadOnlyList<DeletedGroup>>(l => l.OrderByDescending(g => g.DeletedAt).ToList()))
        : SourceDto.Awaiting<IReadOnlyList<DeletedGroup>>(Systems.BlueId, "B-02");
}

public sealed record RestoreGroup(string Id) : IRequest<RestoredGroup>;

public sealed class RestoreGroupHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RestoreGroup, RestoredGroup>
{
    public async Task<RestoredGroup> Handle(RestoreGroup r, CancellationToken ct)
    {
        var name = (await blueIdAdmin.ListDeletedGroupsAsync(ct)).Value?.FirstOrDefault(g => g.Id == r.Id)?.DisplayName;
        return (await blueIdAdmin.RestoreGroupAsync(r.Id, name, ct)).OrThrow();
    }
}

public sealed record DeleteGroupPermanently(string Id) : IRequest<Unit>;

public sealed class DeleteGroupPermanentlyHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DeleteGroupPermanently, Unit>
{
    public async Task<Unit> Handle(DeleteGroupPermanently r, CancellationToken ct)
    {
        var name = (await blueIdAdmin.ListDeletedGroupsAsync(ct)).Value?.FirstOrDefault(g => g.Id == r.Id)?.DisplayName;
        (await blueIdAdmin.DeleteGroupPermanentlyAsync(r.Id, name, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record DeleteGroup(string Id) : IRequest<Unit>;

public sealed class DeleteGroupHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<DeleteGroup, Unit>
{
    public async Task<Unit> Handle(DeleteGroup r, CancellationToken ct)
    {
        var group = (await directory.GetGroupAsync(r.Id, ct)).OrThrow();
        (await blueIdAdmin.DeleteGroupAsync(r.Id, group.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record ChangeGroupOwner(string GroupId, string UserId, bool Add) : IRequest<Unit>;

public sealed class ChangeGroupOwnerHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<ChangeGroupOwner, Unit>
{
    public async Task<Unit> Handle(ChangeGroupOwner r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.UserId)) throw AppException.Invalid("owner_required", "userId");
        var group = (await directory.GetGroupAsync(r.GroupId, ct)).OrThrow();
        (await blueIdAdmin.ChangeGroupOwnerAsync(r.GroupId, r.UserId, r.Add, group.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record ChangeGroupLicense(string GroupId, string Sku, bool Assign, IReadOnlyList<string>? DisabledPlans = null) : IRequest<IReadOnlyList<string>>;

public sealed class ChangeGroupLicenseHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory, IProductAdmin products) : IRequestHandler<ChangeGroupLicense, IReadOnlyList<string>>
{
    public async Task<IReadOnlyList<string>> Handle(ChangeGroupLicense r, CancellationToken ct)
    {
        if (r.Assign && !products.Products.SelectMany(p => p.Skus).Contains(r.Sku, StringComparer.Ordinal)) throw AppException.Invalid("license_sku_unknown", "sku");
        var group = (await directory.GetGroupAsync(r.GroupId, ct)).OrThrow();
        (await blueIdAdmin.ChangeGroupLicenseAsync(r.GroupId, r.Sku, r.Assign, group.DisplayName, ct, r.DisabledPlans)).OrThrow();
        return (await blueIdAdmin.ListGroupLicensesAsync(r.GroupId, ct)).OrThrow();
    }
}

/// <summary>The apps a group's license turns off for its members (docs/11 M-167, contract 1.54).</summary>
public sealed record SetGroupLicensePlans(string GroupId, string Sku, IReadOnlyList<string> DisabledPlans) : IRequest<IReadOnlyList<GroupLicensePlans>>;

public sealed class SetGroupLicensePlansHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<SetGroupLicensePlans, IReadOnlyList<GroupLicensePlans>>
{
    public async Task<IReadOnlyList<GroupLicensePlans>> Handle(SetGroupLicensePlans r, CancellationToken ct)
    {
        var group = (await directory.GetGroupAsync(r.GroupId, ct)).OrThrow();
        return (await blueIdAdmin.SetGroupLicensePlansAsync(r.GroupId, r.Sku, r.DisabledPlans ?? [], group.DisplayName, ct)).OrThrow();
    }
}

internal static class GroupRules
{
    /// <summary>People who work together: one group, and each product opens its own part for it (contract 1.84, B-59).</summary>
    public const string Collaboration = "COLLABORATION";

    /// <summary>name@domain on one of the organization's verified domains.</summary>
    public static async Task<string> AddressAsync(IBlueIdDirectory directory, string? localPart, string? domainName, CancellationToken ct)
    {
        var local = localPart?.Trim() ?? "";
        if (local.Length is 0 or > 64 || !local.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_') || local.StartsWith('.') || local.EndsWith('.'))
            throw AppException.Invalid("mail_invalid", "mailLocalPart");
        var domain = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(d => string.Equals(d.Name, domainName, StringComparison.OrdinalIgnoreCase) && d.Verified)
            ?? throw AppException.Invalid("domain_not_verified", "domain");
        return local + "@" + domain.Name;
    }

    public static string Name(string? v) =>
        string.IsNullOrWhiteSpace(v) || v.Trim().Length > 256 ? throw AppException.Invalid("display_name_invalid", "displayName") : v.Trim();

    public static string? Description(string? v) =>
        v is { Length: > 1024 } ? throw AppException.Invalid("too_long", "description") : string.IsNullOrWhiteSpace(v) ? null : v.Trim();

    public static string? Visibility(string? v) =>
        v is null or "PUBLIC" or "PRIVATE" ? v : throw AppException.Invalid("group_visibility_invalid", "visibility");

    public static string Rule(string? v) =>
        string.IsNullOrWhiteSpace(v) || v.Length > 2048 ? throw AppException.Invalid("dynamic_rule_invalid", "dynamicRule") : v.Trim();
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
