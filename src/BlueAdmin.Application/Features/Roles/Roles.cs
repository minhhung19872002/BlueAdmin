using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Roles;

/// <summary>One admin role and what it lets its holder do in BlueAdmin (BlueAdmin's own permission map, spec 6.4).</summary>
public sealed record RoleDto(string Code, bool Privileged, IReadOnlyList<string> Permissions, SourceDto<object> Holders);

public sealed record RolesDto(
    IReadOnlyList<RoleDto> Roles,
    IReadOnlyList<string> MyRoles,
    Capability Assign,
    Capability ScopeByOrgUnit,
    SourceDto<object> ProductRoles,
    SourceDto<object> GlobalAdmins);

public sealed record GetRoles : IRequest<RolesDto>;

public sealed class GetRolesHandler(ICurrentAdmin admin) : IRequestHandler<GetRoles, RolesDto>
{
    private static readonly IReadOnlySet<string> Privileged = new HashSet<string>(StringComparer.Ordinal)
    {
        AdminRoles.GlobalAdmin, AdminRoles.PrivilegedRoleAdmin, AdminRoles.SecurityAdmin, AdminRoles.UserAdmin,
    };

    public Task<RolesDto> Handle(GetRoles request, CancellationToken ct)
    {
        // Role holders, assignment and product-declared roles are BlueID data not in contract 1.21 (request B-10).
        var roles = AdminRoles.Known.Where(r => r != AdminRoles.PlatformOperator)
            .Select(code => new RoleDto(code, Privileged.Contains(code),
                PermissionMap.All(new HashSet<string>(StringComparer.Ordinal) { code }).Where(p => p is not (Permission.SignedIn or Permission.AdminCenter)).Select(p => p.ToString()).ToList(),
                SourceDto.Awaiting<object>(Systems.BlueId, "B-10")))
            .ToList();
        return Task.FromResult(new RolesDto(
            roles,
            admin.Roles.OrderBy(r => r, StringComparer.Ordinal).ToList(),
            new Capability(false, "B-10"),
            new Capability(false, "B-10"),
            SourceDto.Awaiting<object>(Systems.BlueId, "B-10"),
            SourceDto.Awaiting<object>(Systems.BlueId, "B-10")));
    }
}
