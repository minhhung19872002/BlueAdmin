using System.Text.Json;

namespace BlueAdmin.Application.Abstractions;

/// <summary>Systems BlueAdmin talks to (keys used in config, audit and the UI).</summary>
public static class Systems
{
    /// <summary>BlueID /directory/v1 and /admin/v1.</summary>
    public const string BlueId = "ID";
    public const string Mail = "MAIL";
    public const string Chat = "CHAT";
    public const string Drive = "DRIVE";
    public const string Office = "OFFICE";

    /// <summary>The billing gateway in front of the external payment provider (D17, docs/07).</summary>
    public const string Billing = "BILLING";

    public static readonly IReadOnlyList<string> Products = [Mail, Chat, Drive, Office];
}

/// <summary>How the call is authenticated (spec section 2).</summary>
public enum CallIdentity
{
    /// <summary>Delegated token of the signed-in admin (default).</summary>
    Admin,

    /// <summary>BlueAdmin's own read-only application token (background jobs without a person).</summary>
    App,

    /// <summary>No token (public health endpoints).</summary>
    Anonymous,
}

/// <summary>What the audit row of a write says (spec principle 3).</summary>
public sealed record AuditInfo(string Action, string? TargetType, string? Target, string? TargetName = null, IReadOnlyDictionary<string, string>? Details = null);

public sealed record DownstreamRequest
{
    public required string System { get; init; }
    public required HttpMethod Method { get; init; }

    /// <summary>Path relative to the system base (e.g. <c>/directory/v1/users</c> or <c>/blueadmin/v1/summary</c>).</summary>
    public required string Path { get; init; }

    public object? Body { get; init; }
    public CallIdentity Identity { get; init; } = CallIdentity.Admin;

    /// <summary>Tenant for <see cref="CallIdentity.App"/> calls.</summary>
    public string? AppTenant { get; init; }

    /// <summary>Overrides the system's token scope (e.g. <c>admin.readwrite</c> for /admin/v1).</summary>
    public string? Scope { get; init; }

    public TimeSpan? Timeout { get; init; }

    /// <summary>Cache successful GET answers this long (per tenant, admin, system and path). Null = no cache.</summary>
    public TimeSpan? CacheFor { get; init; }

    public string? IfMatch { get; init; }
    public string? Accept { get; init; }

    /// <summary>Required for every non-GET call: one audit row is written whatever happens.</summary>
    public AuditInfo? Audit { get; init; }
}

public sealed record DownstreamResponse(JsonElement Data, string? ETag, string? ContractVersion, string? RawText)
{
    /// <summary>The bytes of an answer that is a picture, with its media type; such an answer has no text.</summary>
    public byte[]? Image { get; init; }
    public string? MediaType { get; init; }
}

/// <summary>
/// The single way BlueAdmin calls another system (spec 8, D3): token on behalf of the admin, timeout, short cache for reads,
/// one audit row for every write (also when it fails), errors mapped to <see cref="SourceState"/>.
/// </summary>
public interface IDownstream
{
    Task<SourceResult<DownstreamResponse>> SendAsync(DownstreamRequest request, CancellationToken ct);

    /// <summary>True when the system has a base address configured.</summary>
    bool IsConfigured(string system);

    /// <summary>Drops cached answers of the current admin for a system (after a write).</summary>
    Task InvalidateAsync(string system, string pathPrefix, CancellationToken ct);
}
