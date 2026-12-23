using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Settings;

/// <summary>
/// Support access (docs/11 M-231, like Customer Lockbox): when on, a platform operator's support session waits until a global admin of the
/// organization approves it. The setting and the requests are BlueID's (contract 1.47, B-39).
/// </summary>
public sealed record SupportAccessDto(SourceDto<bool?> ApprovalRequired, SourceDto<IReadOnlyList<SupportAccessRequest>> Requests, bool CanEdit);

public sealed record GetSupportAccess : IRequest<SupportAccessDto>;

public sealed class GetSupportAccessHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetSupportAccess, SupportAccessDto>
{
    public async Task<SupportAccessDto> Handle(GetSupportAccess request, CancellationToken ct)
    {
        var policy = await blueIdAdmin.GetPolicyAsync(SupportAccessRules.Kind, ct);
        // A BlueID before contract 1.47 has neither address.
        if (policy.State is SourceState.NotFound or SourceState.Unsupported)
            return new SupportAccessDto(SourceDto.Awaiting<bool?>(Systems.BlueId, "B-39"), SourceDto.Awaiting<IReadOnlyList<SupportAccessRequest>>(Systems.BlueId, "B-39"), false);
        return new SupportAccessDto(
            SourceDto.From(Systems.BlueId, policy.Map(SupportAccessRules.Required)),
            SourceDto.From(Systems.BlueId, await blueIdAdmin.ListSupportAccessRequestsAsync(ct)),
            admin.Has(Permission.SupportAccessWrite) && !admin.IsSupportSession);
    }
}

public static class SupportAccessRules
{
    public const string Kind = "support-access";

    public static bool? Required(JsonElement policy) =>
        policy.ValueKind == JsonValueKind.Object && policy.TryGetProperty("approvalRequired", out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;

    /// <summary>An operator inside a support session acts as the admin, but the organization's say over such sessions is not theirs.</summary>
    public static void NotFromSupport(ICurrentAdmin admin)
    {
        if (admin.IsSupportSession) throw AppException.Forbidden();
    }
}

public sealed record SetSupportAccess(bool ApprovalRequired) : IRequest<SupportAccessDto>;

public sealed class SetSupportAccessHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, ISender mediator) : IRequestHandler<SetSupportAccess, SupportAccessDto>
{
    public async Task<SupportAccessDto> Handle(SetSupportAccess r, CancellationToken ct)
    {
        SupportAccessRules.NotFromSupport(admin);
        var body = new Dictionary<string, JsonElement> { ["approvalRequired"] = JsonSerializer.SerializeToElement(r.ApprovalRequired) };
        (await blueIdAdmin.PutPolicyAsync(SupportAccessRules.Kind, body, ["approvalRequired"], ct)).OrThrow();
        return await mediator.Send(new GetSupportAccess(), ct);
    }
}

public sealed record DecideSupportAccess(string Id, bool Approve) : IRequest<SupportAccessRequest>;

public sealed class DecideSupportAccessHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<DecideSupportAccess, SupportAccessRequest>
{
    public async Task<SupportAccessRequest> Handle(DecideSupportAccess r, CancellationToken ct)
    {
        SupportAccessRules.NotFromSupport(admin);
        return (await blueIdAdmin.DecideSupportAccessRequestAsync(r.Id, r.Approve, ct)).OrThrow();
    }
}
