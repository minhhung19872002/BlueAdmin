using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>Licenses › Errors and issues (docs/11 M-169): assignments that give nothing now. BlueID works them out when asked, so reading again is the re-check.</summary>
public sealed record GetLicenseErrors(string? Cursor) : IRequest<SourceDto<Page<LicenseError>>>;

public sealed class GetLicenseErrorsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetLicenseErrors, SourceDto<Page<LicenseError>>>
{
    public async Task<SourceDto<Page<LicenseError>>> Handle(GetLicenseErrors r, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, await blueIdAdmin.ListLicenseErrorsAsync(r.Cursor, 50, ct));
}

/// <summary>Licenses › Requests (docs/11 M-170): what people asked for in BlueID's "My account".</summary>
public sealed record GetLicenseRequests(string? Status) : IRequest<SourceDto<IReadOnlyList<LicenseRequest>>>;

public sealed class GetLicenseRequestsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetLicenseRequests, SourceDto<IReadOnlyList<LicenseRequest>>>
{
    public async Task<SourceDto<IReadOnlyList<LicenseRequest>>> Handle(GetLicenseRequests r, CancellationToken ct)
    {
        if (r.Status is not (null or "PENDING" or "APPROVED" or "DENIED")) throw AppException.Invalid("license_request_status_invalid", "status");
        return SourceDto.From(Systems.BlueId, await blueIdAdmin.ListLicenseRequestsAsync(r.Status, ct));
    }
}

/// <summary>Approving assigns the license in the same step at BlueID; without a free seat the request stays open.</summary>
/// <param name="DisabledPlans">Apps of the license to leave off (BlueID contract 1.54); only with an approval.</param>
public sealed record DecideLicenseRequest(string Id, bool Approve, string? Message, IReadOnlyList<string>? DisabledPlans = null) : IRequest<LicenseDecision>;

/// <param name="AppsError">Why the apps could not be turned off, when the license itself was assigned; null when all went well.</param>
public sealed record LicenseDecision(LicenseRequest Request, string? AppsError);

public sealed class DecideLicenseRequestHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory) : IRequestHandler<DecideLicenseRequest, LicenseDecision>
{
    public async Task<LicenseDecision> Handle(DecideLicenseRequest r, CancellationToken ct)
    {
        var message = string.IsNullOrWhiteSpace(r.Message) ? null : r.Message.Trim();
        if (message is { Length: > 500 }) throw AppException.Invalid("too_long", "message");
        if (r.DisabledPlans is { Count: > 100 }) throw AppException.Invalid("too_many", "disabledPlans");
        var decided = (await blueIdAdmin.DecideLicenseRequestAsync(r.Id, r.Approve, message, ct)).OrThrow();
        if (!r.Approve || r.DisabledPlans is not { Count: > 0 }) return new LicenseDecision(decided, null);
        // The answer stands whatever happens to the apps: the person has the license, and the admin is told what is left to do.
        var apps = await directory.SetLicensePlansAsync(decided.UserId, decided.Sku, r.DisabledPlans, ct);
        return new LicenseDecision(decided, apps.IsOk ? null : apps.ErrorCode ?? "upstream_failed");
    }
}
