using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>
/// The organization's own way to ask for a license (docs/11 M-170, BlueID 1.57, B-49): while it is on, "My account" shows the message and
/// link instead of taking requests; those already sent still wait for an answer.
/// </summary>
public sealed record LicenseRequestProcess(bool OwnProcess, string? Message, string? Url);

public sealed record LicenseRequestProcessDto(SourceDto<LicenseRequestProcess> Process, bool CanEdit);

public sealed record GetLicenseRequestProcess : IRequest<LicenseRequestProcessDto>;

public sealed record SaveLicenseRequestProcess(bool OwnProcess, string? Message, string? Url) : IRequest<LicenseRequestProcessDto>;

public static class LicenseRequestProcessRules
{
    public const string Kind = "license-requests";
    public const int MaxMessage = 1000;
    public const int MaxUrl = 2048;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static SourceDto<LicenseRequestProcess> Read(SourceResult<JsonElement> r) =>
        // A BlueID before contract 1.57 does not have it.
        r.State is SourceState.NotFound or SourceState.Unsupported
            ? SourceDto.Awaiting<LicenseRequestProcess>(Systems.BlueId, "B-49")
            : SourceDto.From(Systems.BlueId, r.Map(e => e.Deserialize<LicenseRequestProcess>(Json) ?? new LicenseRequestProcess(false, null, null)));
}

public sealed class GetLicenseRequestProcessHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetLicenseRequestProcess, LicenseRequestProcessDto>
{
    public async Task<LicenseRequestProcessDto> Handle(GetLicenseRequestProcess r, CancellationToken ct) => blueIdAdmin.AdminApiEnabled
        ? new(LicenseRequestProcessRules.Read(await blueIdAdmin.GetPolicyAsync(LicenseRequestProcessRules.Kind, ct)), admin.Has(Permission.AutoClaimWrite))
        : new(SourceDto.Awaiting<LicenseRequestProcess>(Systems.BlueId, "B-02"), false);
}

public sealed class SaveLicenseRequestProcessHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SaveLicenseRequestProcess, LicenseRequestProcessDto>
{
    public async Task<LicenseRequestProcessDto> Handle(SaveLicenseRequestProcess r, CancellationToken ct)
    {
        var message = string.IsNullOrWhiteSpace(r.Message) ? null : r.Message.Trim();
        var url = string.IsNullOrWhiteSpace(r.Url) ? null : r.Url.Trim();
        if (r.OwnProcess && message is null || message?.Length > LicenseRequestProcessRules.MaxMessage) throw AppException.Invalid("license_request_policy_message_invalid", "message");
        if (url is not null && (url.Length > LicenseRequestProcessRules.MaxUrl || !Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps))
            throw AppException.Invalid("license_request_policy_url_invalid", "url");
        var body = new Dictionary<string, JsonElement>
        {
            ["ownProcess"] = JsonSerializer.SerializeToElement(r.OwnProcess),
            ["message"] = JsonSerializer.SerializeToElement(message),
            ["url"] = JsonSerializer.SerializeToElement(url),
        };
        var saved = await blueIdAdmin.PutPolicyAsync(LicenseRequestProcessRules.Kind, body, [.. body.Keys], ct);
        saved.OrThrow();
        return new(LicenseRequestProcessRules.Read(saved), true);
    }
}
