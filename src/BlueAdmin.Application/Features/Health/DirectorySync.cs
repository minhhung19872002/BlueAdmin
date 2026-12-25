using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Health;

/// <summary>
/// Directory sync status (A-069): who brings people into the organization from outside — SCIM clients and sync agents (contract 4.4) —
/// and which identity providers people of some domains sign in with (contract 4.3). Read only: BlueID's portal sets them up.
/// </summary>
public sealed record DirectorySyncDto(SourceDto<ProvisioningSetup> Provisioning, SourceDto<FederationSetup> Federation,
    SourceDto<IReadOnlyList<ConnectionProblem>> Problems);

public sealed record GetDirectorySync : IRequest<DirectorySyncDto>;

public sealed class GetDirectorySyncHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetDirectorySync, DirectorySyncDto>
{
    public async Task<DirectorySyncDto> Handle(GetDirectorySync r, CancellationToken ct)
    {
        if (!blueIdAdmin.AdminApiEnabled)
        {
            return new(SourceDto.Awaiting<ProvisioningSetup>(Systems.BlueId, "B-02"), SourceDto.Awaiting<FederationSetup>(Systems.BlueId, "B-02"),
                SourceDto.Awaiting<IReadOnlyList<ConnectionProblem>>(Systems.BlueId, "B-02"));
        }
        var provisioning = blueIdAdmin.GetProvisioningAsync(ct);
        var federation = blueIdAdmin.GetFederationAsync(ct);
        var problems = blueIdAdmin.ConnectionHealthAsync(ct);
        return new(SourceDto.From(Systems.BlueId, await provisioning), SourceDto.From(Systems.BlueId, await federation), SourceDto.From(Systems.BlueId, await problems));
    }
}
