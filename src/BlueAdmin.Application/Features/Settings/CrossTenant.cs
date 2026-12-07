using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Settings;

/// <summary>
/// Cross-tenant access (A-067): how people of this organization and of partner organizations work together — as guests, by external
/// access (chat, calls) and direct connect (shared channels). Kept by BlueID (contract 4.1, 4.6); both sides must allow.
/// </summary>
public sealed record CrossTenantDto(SourceDto<CrossTenantPolicy> Policy, bool CanEdit);

public sealed record GetCrossTenant : IRequest<CrossTenantDto>;

public sealed record SaveCrossTenant(CrossTenantChange? Change) : IRequest<CrossTenantDto>;

public sealed record DeleteCrossTenantPartner(string PartnerTenantId, string? Name) : IRequest<CrossTenantDto>;

public sealed class GetCrossTenantHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetCrossTenant, CrossTenantDto>
{
    public async Task<CrossTenantDto> Handle(GetCrossTenant r, CancellationToken ct) =>
        new(blueIdAdmin.AdminApiEnabled
                ? SourceDto.From(Systems.BlueId, await blueIdAdmin.GetCrossTenantAsync(ct))
                : SourceDto.Awaiting<CrossTenantPolicy>(Systems.BlueId, "B-02"),
            admin.Has(Permission.SecuritySettingsWrite));
}

public sealed class SaveCrossTenantHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SaveCrossTenant, CrossTenantDto>
{
    public async Task<CrossTenantDto> Handle(SaveCrossTenant r, CancellationToken ct)
    {
        var c = r.Change ?? throw AppException.Invalid("field_required", "change");
        var domain = string.IsNullOrWhiteSpace(c.PartnerDomain) ? null : c.PartnerDomain.Trim().ToLowerInvariant();
        var partner = string.IsNullOrWhiteSpace(c.PartnerTenantId) ? null : c.PartnerTenantId;
        if (domain is not null && (domain.Length > 253 || !domain.Contains('.', StringComparison.Ordinal) || domain.Any(char.IsWhiteSpace)))
        {
            throw AppException.Invalid("field_invalid", "partnerDomain");
        }
        // The default must say every value: null there would mean nothing to follow.
        if (partner is null && domain is null && (c.ExternalAccessInbound is null || c.ExternalAccessOutbound is null || c.DirectConnectInbound is null || c.DirectConnectOutbound is null))
        {
            throw AppException.Invalid("field_required", "externalAccessInbound");
        }
        var saved = (await blueIdAdmin.PutCrossTenantAsync(c with { PartnerDomain = partner is null ? domain : null, PartnerTenantId = partner }, ct)).OrThrow();
        return new CrossTenantDto(SourceDto.From(Systems.BlueId, SourceResult<CrossTenantPolicy>.Ok(saved)), true);
    }
}

public sealed class DeleteCrossTenantPartnerHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DeleteCrossTenantPartner, CrossTenantDto>
{
    public async Task<CrossTenantDto> Handle(DeleteCrossTenantPartner r, CancellationToken ct) =>
        new(SourceDto.From(Systems.BlueId, SourceResult<CrossTenantPolicy>.Ok((await blueIdAdmin.DeleteCrossTenantPartnerAsync(r.PartnerTenantId, r.Name, ct)).OrThrow())), true);
}
