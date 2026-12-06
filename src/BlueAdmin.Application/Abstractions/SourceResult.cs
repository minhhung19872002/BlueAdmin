namespace BlueAdmin.Application.Abstractions;

/// <summary>
/// Outcome of one call to another system (D5). A page shows each source with its own state; one failing source never
/// fails the page (spec principle 4, 5).
/// </summary>
public enum SourceState
{
    Ok,

    /// <summary>The target has not implemented the endpoint (404/501 without a contract code).</summary>
    Unsupported,

    /// <summary>5xx, timeout, network error.</summary>
    Unavailable,

    Forbidden,
    NotFound,

    /// <summary>400/409/412/422 with error codes.</summary>
    Rejected,

    /// <summary>Different contract MAJOR version.</summary>
    Incompatible,

    /// <summary>The operator has not configured this system.</summary>
    NotConfigured,

    /// <summary>BlueID refused a token for the target (request B-04 not done, or session expired).</summary>
    TokenUnavailable,

    /// <summary>The capability needs a BlueID change not yet in the contract (code in <see cref="SourceResult{T}.Reason"/>).</summary>
    AwaitingBlueId,
}

public sealed record ApiError(string Code, string? Field);

public sealed record SourceResult<T>
{
    public required SourceState State { get; init; }
    public T? Value { get; init; }
    public string? Reason { get; init; }
    public int? HttpStatus { get; init; }
    public IReadOnlyList<ApiError> Errors { get; init; } = [];
    public string? Message { get; init; }
    public string? ETag { get; init; }
    public string? ContractVersion { get; init; }

    public bool IsOk => State == SourceState.Ok;

    public string? ErrorCode => Errors.Count > 0 ? Errors[0].Code : null;

    public static SourceResult<T> Ok(T value, string? etag = null, string? contractVersion = null) =>
        new() { State = SourceState.Ok, Value = value, ETag = etag, ContractVersion = contractVersion };

    public static SourceResult<T> Fail(SourceState state, string? reason = null, int? status = null, IReadOnlyList<ApiError>? errors = null, string? message = null) =>
        new() { State = state, Reason = reason, HttpStatus = status, Errors = errors ?? [], Message = message };

    public SourceResult<TOut> Map<TOut>(Func<T, TOut> map) => IsOk
        ? new SourceResult<TOut> { State = State, Value = map(Value!), ETag = ETag, ContractVersion = ContractVersion, HttpStatus = HttpStatus }
        : SourceResult<TOut>.Fail(State, Reason, HttpStatus, Errors, Message);

    /// <summary>Carries a failure over to another value type (never call on Ok).</summary>
    public SourceResult<TOut> Forward<TOut>() => SourceResult<TOut>.Fail(State, Reason, HttpStatus, Errors, Message);
}
