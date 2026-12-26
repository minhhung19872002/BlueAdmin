using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Features.Common;

/// <summary>
/// One source on a page (D5): its state, and the value when Ok. The UI shows "Chờ BlueID (B-xx)" / "chưa hỗ trợ" + link from this,
/// never a broken page.
/// </summary>
public sealed record SourceDto<T>(string System, string State, T? Value, string? Request, string? Code, string? Field, string? AdminUrl)
{
    public bool Ok => State == nameof(SourceState.Ok);
}

public static class SourceDto
{
    public static SourceDto<T> From<T>(string system, SourceResult<T> r, string? adminUrl = null) =>
        new(system, r.State.ToString(), r.IsOk ? r.Value : default,
            r.State is SourceState.AwaitingBlueId or SourceState.TokenUnavailable ? r.Reason : null,
            r.ErrorCode ?? (r.State == SourceState.Ok ? null : r.Reason), r.Errors.Count > 0 ? r.Errors[0].Field : null,
            r.State == SourceState.Ok ? null : adminUrl);

    public static SourceDto<T> Awaiting<T>(string system, string request, string? adminUrl = null) =>
        new(system, nameof(SourceState.AwaitingBlueId), default, request, null, null, adminUrl);

    /// <summary>Throws the stable error of a failed write so the API answers with its code (spec 0.7).</summary>
    public static T OrThrow<T>(this SourceResult<T> r)
    {
        if (r.IsOk) return r.Value!;
        throw r.State switch
        {
            SourceState.Rejected => new AppException(r.HttpStatus is 409 or 412 or 422 ? r.HttpStatus.Value : 400, r.ErrorCode ?? "rejected", r.Errors.Count > 0 ? r.Errors[0].Field : null),
            SourceState.NotFound => new AppException(404, r.ErrorCode ?? "not_found", r.Errors.Count > 0 ? r.Errors[0].Field : null),
            SourceState.Forbidden => new AppException(403, r.ErrorCode ?? "forbidden_at_source"),
            SourceState.AwaitingBlueId => new AppException(501, "awaiting_blueid", r.Reason),
            SourceState.TokenUnavailable => new AppException(401, r.Reason == "session_expired" ? "unauthenticated" : "token_unavailable", r.Reason),
            SourceState.Unsupported => new AppException(501, "unsupported_by_source"),
            SourceState.NotConfigured => new AppException(503, "source_not_configured"),
            SourceState.Incompatible => new AppException(502, "source_incompatible"),
            _ => new AppException(503, "source_unavailable"),
        };
    }
}
