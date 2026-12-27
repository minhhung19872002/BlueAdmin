using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Roles;

/// <summary>Someone holding a role: a person, a group or, for product roles, an app.</summary>
/// <param name="Via">The group or partner that gives this person the role; taken away there only.</param>
public sealed record RoleHolder(string AssignmentId, string Type, string Id, string? Name, string Scope, string? Via = null);

/// <summary>One admin role: BlueID's name and description, what it lets its holder do in BlueAdmin (spec 6.4), who holds it.</summary>
public sealed record RoleDto(string Code, string? DisplayName, string? Description, bool Privileged, IReadOnlyList<string> Permissions, SourceDto<IReadOnlyList<RoleHolder>> Holders);

/// <summary>A role a product declares (BlueID admin-roles, <c>source = product</c>) and its holders.</summary>
public sealed record ProductRoleDto(string? Product, string? Resource, string ResourceId, string Code, string? DisplayName, string? Description,
    IReadOnlyList<string> AssignableTo, SourceDto<IReadOnlyList<RoleHolder>> Holders);

public sealed record RolesDto(
    IReadOnlyList<RoleDto> Roles,
    IReadOnlyList<string> MyRoles,
    Capability Assign,
    Capability ScopeByOrgUnit,
    Capability AssignToGroups,
    SourceDto<IReadOnlyList<ProductRoleDto>> ProductRoles,
    SourceDto<IReadOnlyList<RoleHolder>> GlobalAdmins);

public sealed record GetRoles : IRequest<RolesDto>;

public static class RoleRules
{
    /// <summary>Roles whose holders can change everything, roles included: assigning them needs the global permission (spec 8).</summary>
    public static readonly IReadOnlySet<string> Privileged = new HashSet<string>(StringComparer.Ordinal)
    {
        AdminRoles.GlobalAdmin, AdminRoles.PrivilegedRoleAdmin, AdminRoles.SecurityAdmin, AdminRoles.UserAdmin,
    };

    public static RoleHolder Holder(AdminRoleAssignment a) => a.UserId is null && a.GroupId is not null
        ? new(a.Id, "group", a.GroupId, a.GroupName, a.Scope)
        : new(a.Id, "user", a.UserId ?? "", a.UserPrincipalName, a.Scope, a.PartnershipId is not null ? a.PartnerName ?? a.PartnershipId : a.GroupId is null ? null : a.GroupName ?? a.GroupId);

    /// <summary>BlueID gives admin roles to groups since contract 1.86 (B-57): its roles then say so.</summary>
    public static bool ForGroups(IEnumerable<AdminRoleDefinition> definitions) => definitions.Any(d => d.Source == "blueid" && d.AssignableTo.Contains("GROUP"));

    public static RoleHolder Holder(AppRoleAssignment a) =>
        new(a.Id, a.GroupId is not null ? "group" : a.ApplicationId is not null ? "application" : "user", a.UserId ?? a.GroupId ?? a.ApplicationId ?? "", a.PrincipalName, "TENANT");
}

public sealed class GetRolesHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetRoles, RolesDto>
{
    public async Task<RolesDto> Handle(GetRoles request, CancellationToken ct)
    {
        // Role catalog and holders from BlueID /admin/v1 (contract 1.23, B-10); what a role allows in BlueAdmin is BlueAdmin's own map.
        var definitionsTask = blueIdAdmin.ListAdminRolesAsync(ct);
        var assignmentsTask = blueIdAdmin.ListAdminRoleAssignmentsAsync(ct);
        await Task.WhenAll(definitionsTask, assignmentsTask);
        var definitions = definitionsTask.Result;
        var assignments = assignmentsTask.Result;
        var blueIdRoles = (definitions.Value ?? []).Where(d => d.Source == "blueid").ToDictionary(d => d.Code, StringComparer.Ordinal);

        SourceDto<IReadOnlyList<RoleHolder>> HoldersOf(string code) => SourceDto.From(Systems.BlueId,
            assignments.Map<IReadOnlyList<RoleHolder>>(l => l.Where(a => a.Role == code).Select(RoleRules.Holder).OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToList()));

        var codes = AdminRoles.Known.Where(r => r != AdminRoles.PlatformOperator).Concat(blueIdRoles.Keys).Distinct(StringComparer.Ordinal);
        var roles = codes.Select(code => new RoleDto(code,
                blueIdRoles.GetValueOrDefault(code)?.DisplayName, blueIdRoles.GetValueOrDefault(code)?.Description,
                RoleRules.Privileged.Contains(code),
                PermissionMap.All(new HashSet<string>(StringComparer.Ordinal) { code }).Where(p => p is not (Permission.SignedIn or Permission.AdminCenter)).Select(p => p.ToString()).ToList(),
                HoldersOf(code)))
            .ToList();

        return new RolesDto(
            roles,
            admin.Roles.OrderBy(r => r, StringComparer.Ordinal).ToList(),
            blueIdAdmin.AdminApiEnabled ? new Capability(admin.Has(Permission.RolesWrite), null) : new Capability(false, "B-02"),
            // Roles scoped to an organisational unit are in the contract (scope ORG_UNIT); BlueAdmin assigns tenant-wide roles only.
            new Capability(false, null),
            RoleRules.ForGroups(blueIdRoles.Values) ? new Capability(admin.Has(Permission.RolesWrite), null) : new Capability(false, "B-57"),
            await ProductRolesAsync(definitions, ct),
            HoldersOf(AdminRoles.GlobalAdmin));
    }

    private async Task<SourceDto<IReadOnlyList<ProductRoleDto>>> ProductRolesAsync(SourceResult<IReadOnlyList<AdminRoleDefinition>> definitions, CancellationToken ct)
    {
        if (!definitions.IsOk) return SourceDto.From(Systems.BlueId, definitions.Map<IReadOnlyList<ProductRoleDto>>(_ => []));
        var declared = definitions.Value!.Where(d => d.Source == "product" && !string.IsNullOrEmpty(d.ResourceId)).ToList();
        var byResource = new Dictionary<string, SourceResult<IReadOnlyList<AppRoleAssignment>>>(StringComparer.Ordinal);
        foreach (var resourceId in declared.Select(d => d.ResourceId!).Distinct(StringComparer.Ordinal))
            byResource[resourceId] = await blueIdAdmin.ListAppRoleAssignmentsAsync(resourceId, ct);
        IReadOnlyList<ProductRoleDto> list = declared
            .OrderBy(d => d.Product, StringComparer.Ordinal).ThenBy(d => d.Code, StringComparer.Ordinal)
            .Select(d => new ProductRoleDto(d.Product, d.Resource, d.ResourceId!, d.Code, d.DisplayName, d.Description, d.AssignableTo,
                SourceDto.From(Systems.BlueId, byResource[d.ResourceId!].Map<IReadOnlyList<RoleHolder>>(l => l.Where(a => a.Role == d.Code).Select(RoleRules.Holder).ToList()))))
            .ToList();
        return SourceDto.From(Systems.BlueId, SourceResult<IReadOnlyList<ProductRoleDto>>.Ok(list));
    }
}

/// <summary>Give a person, or a group made for it (contract 1.86), a BlueID admin role for the whole tenant. Sensitive: recent sign-in.</summary>
public sealed record AssignAdminRole(string Role, string? UserId, string? GroupId = null) : IRequest<Unit>;

public sealed class AssignAdminRoleHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<AssignAdminRole, Unit>
{
    public async Task<Unit> Handle(AssignAdminRole r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.UserId) && string.IsNullOrWhiteSpace(r.GroupId)) throw AppException.Invalid("user_required", "userId");
        if (!string.IsNullOrWhiteSpace(r.UserId) && !string.IsNullOrWhiteSpace(r.GroupId)) throw AppException.Invalid("principal_required", "userId");
        if (RoleRules.Privileged.Contains(r.Role) && !admin.Has(Permission.RolesWriteGlobal)) throw new AppException(403, "forbidden");
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        var definitions = (await blueIdAdmin.ListAdminRolesAsync(ct)).OrThrow();
        if (!definitions.Any(d => d.Source == "blueid" && d.Code == r.Role)) throw AppException.Invalid("role_unknown", "role");
        if (string.IsNullOrWhiteSpace(r.GroupId))
        {
            (await blueIdAdmin.AssignAdminRoleAsync(r.UserId!, r.Role, null, ct)).OrThrow();
            return Unit.Value;
        }
        if (!RoleRules.ForGroups(definitions)) throw new AppException(501, "awaiting_blueid", "B-57");
        (await blueIdAdmin.AssignAdminRoleToGroupAsync(r.GroupId, r.Role, null, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>Take a BlueID admin role away. The tenant keeps at least one global admin.</summary>
public sealed record RemoveAdminRole(string AssignmentId) : IRequest<Unit>;

public sealed class RemoveAdminRoleHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<RemoveAdminRole, Unit>
{
    public async Task<Unit> Handle(RemoveAdminRole r, CancellationToken ct)
    {
        var assignments = (await blueIdAdmin.ListAdminRoleAssignmentsAsync(ct)).OrThrow();
        var a = assignments.FirstOrDefault(x => x.Id == r.AssignmentId) ?? throw AppException.NotFound("role_assignment_not_found");
        if (RoleRules.Privileged.Contains(a.Role) && !admin.Has(Permission.RolesWriteGlobal)) throw new AppException(403, "forbidden");
        if (a is { UserId: not null, GroupId: not null }) throw new AppException(409, "role_from_group");
        if (a.PartnershipId is not null) throw new AppException(409, "role_from_partner");
        // Only people who have the role themselves count: a group could be emptied (contract 1.86).
        if (a.Role == AdminRoles.GlobalAdmin && a.UserId is not null && assignments.Count(x => x.Role == AdminRoles.GlobalAdmin && x.GroupId is null) <= 1) throw new AppException(422, "last_global_admin");
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        (await blueIdAdmin.RemoveAdminRoleAsync(a, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>Give or take a product's role for a person or, where the product allows it, a group.</summary>
public sealed record ChangeProductRole(string ResourceId, string Role, string? UserId, string? GroupId, bool Assign) : IRequest<Unit>;

public sealed class ChangeProductRoleHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<ChangeProductRole, Unit>
{
    public async Task<Unit> Handle(ChangeProductRole r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.UserId) == string.IsNullOrEmpty(r.GroupId)) throw AppException.Invalid("principal_required", "userId");
        var definition = (await blueIdAdmin.ListAdminRolesAsync(ct)).OrThrow()
            .FirstOrDefault(d => d.Source == "product" && d.ResourceId == r.ResourceId && d.Code == r.Role) ?? throw AppException.Invalid("role_unknown", "role");
        if (r.GroupId is not null && !definition.AssignableTo.Contains("GROUP")) throw AppException.Invalid("role_not_for_groups", "groupId");
        (await blueIdAdmin.ChangeAppRoleAsync(r.ResourceId, r.Role, r.UserId, r.GroupId, r.Assign, null, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>
/// Everyone who holds an admin role, as CSV (admin center "Export admin list", inventory A-031): BlueID roles (tenant-wide or for a unit)
/// and the roles products declare. Built from the same answer as the roles page; one audit row.
/// </summary>
public sealed record ExportAdmins : IRequest<string>;

public sealed class ExportAdminsHandler(ISender mediator, IActionRecorder recorder) : IRequestHandler<ExportAdmins, string>
{
    public async Task<string> Handle(ExportAdmins r, CancellationToken ct)
    {
        var roles = await mediator.Send(new GetRoles(), ct);
        if (roles.Roles.Any(x => !x.Holders.Ok)) throw new AppException(503, "source_unavailable");
        // Product roles too: without their holders the file would look like nobody has them.
        if (roles.ProductRoles.State == nameof(SourceState.Unavailable) || roles.ProductRoles.Value?.Any(x => x.Holders.State == nameof(SourceState.Unavailable)) == true)
            throw new AppException(503, "source_unavailable");
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append("source,product,role,roleName,holderType,holder,holderId,scope,viaGroup\r\n");
        var rows = 0;
        void Row(string source, string? product, string code, string? name, RoleHolder h)
        {
            sb.AppendJoin(',', new[] { source, product ?? "", code, name ?? "", h.Type, h.Name ?? "", h.Id, h.Scope, h.Via ?? "" }.Select(Csv.Escape)).Append("\r\n");
            rows++;
        }
        foreach (var role in roles.Roles)
        {
            foreach (var h in role.Holders.Value ?? []) Row("blueid", null, role.Code, role.DisplayName, h);
        }
        foreach (var role in roles.ProductRoles.Value ?? [])
        {
            foreach (var h in role.Holders.Value ?? []) Row("product", role.Product, role.Code, role.DisplayName, h);
        }
        await recorder.RecordAsync("role.export", "roles", "all", null, true,
            details: new Dictionary<string, string> { ["rows"] = rows.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct: ct);
        return sb.ToString();
    }
}
