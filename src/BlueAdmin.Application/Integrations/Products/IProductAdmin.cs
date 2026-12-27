using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>A product registered with BlueAdmin (operator configuration, admin contract 2.1).</summary>
public sealed record ProductInfo(string Key, string Name, string Resource, string? BaseUrl, string? AdminCenterUrl, string Scope)
{
    /// <summary>License SKUs of the product at BlueID (operator configuration; the tenant's seats come from BlueID, request B-11).</summary>
    public IReadOnlyList<string> Skus { get; init; } = [];
}

/// <summary>
/// The admin contract client (docs/05-hop-dong-quan-tri.md). One instance serves every product; the product key selects base
/// address, resource and scope. Answers <see cref="SourceState.Unsupported"/> when the product has not implemented the endpoint.
/// </summary>
public interface IProductAdmin
{
    IReadOnlyList<ProductInfo> Products { get; }
    ProductInfo? Find(string key);

    /// <summary>The products this session can ask: none for someone of a partner, BlueID gives them no token for a product (contract 1.87).</summary>
    IReadOnlyList<ProductInfo> OpenTo(ICurrentAdmin admin) => admin.Partner is null ? Products : [];

    Task<SourceResult<ProductSummary>> GetSummaryAsync(string product, CallIdentity identity, string? appTenant, CancellationToken ct);
    Task<SourceResult<ProductHealth>> GetHealthAsync(string product, CallIdentity identity, string? appTenant, CancellationToken ct);
    Task<SourceResult<JsonElement>> GetUserCardAsync(string product, string sub, CancellationToken ct);
    Task<SourceResult<JsonElement>> PatchUserCardAsync(string product, string sub, string etag, IReadOnlyDictionary<string, JsonElement> values, string? userName, CancellationToken ct);
    Task<SourceResult<ProvisioningState>> GetProvisioningAsync(string product, string sub, CancellationToken ct);
    Task<SourceResult<IReadOnlyList<OffboardingStep>>> GetOffboardingStepsAsync(string product, string sub, CancellationToken ct);
    Task<SourceResult<OffboardingResult>> RunOffboardingAsync(string product, string sub, IReadOnlyList<OffboardingSelection> steps, bool dryRun, Guid requestId, string? userName, CancellationToken ct);
    Task<SourceResult<OperationInfo>> GetOperationAsync(string product, string id, CancellationToken ct);
    Task<SourceResult<IReadOnlyList<DnsRecord>>> GetDomainRecordsAsync(string product, string domain, bool check, CancellationToken ct);
    Task<SourceResult<IReadOnlyList<ReportDefinition>>> ListReportsAsync(string product, CancellationToken ct);
    Task<SourceResult<ReportData>> GetReportAsync(string product, string name, string period, string? cursor, CancellationToken ct, string? groupBy = null);
    Task<SourceResult<JsonElement>> GetSettingsAsync(string product, CancellationToken ct);
    Task<SourceResult<JsonElement>> PatchSettingsAsync(string product, string etag, IReadOnlyDictionary<string, JsonElement> values, CancellationToken ct);
    Task<SourceResult<JsonElement>> GetAuditAsync(string product, AuditQuery query, CancellationToken ct);

    /// <summary><c>GET /blueadmin/v1/feedback</c> (contract 11.1, optional).</summary>
    Task<SourceResult<ProductFeedbackPage>> GetFeedbackAsync(string product, DateTimeOffset from, DateTimeOffset to, string? kind, string? cursor, CancellationToken ct);
    Task<SourceResult<IReadOnlyList<LinkItem>>> GetLinksAsync(string product, CancellationToken ct);

    /// <summary>Admin contract 9.1 (MAIL only): a notification mail from the organization's address, with BlueAdmin's app token for the tenant.</summary>
    Task<SourceResult<bool>> SendNotificationMailAsync(string product, string tenantId, string fromAddress, string? fromName, IReadOnlyList<string> to, string subject, string text, CancellationToken ct);
}

public sealed record AuditQuery(DateTimeOffset From, DateTimeOffset To, string? Actor, string? Action, string? Target, string? Q, int Top, string? Cursor);
