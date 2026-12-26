using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>Admin contract 1.0 client (docs/05-hop-dong-quan-tri.md) through <see cref="IDownstream"/>.</summary>
public sealed class ProductAdmin(IDownstream downstream, IOptions<BlueAdminOptions> options) : IProductAdmin
{
    private const string Base = "/blueadmin/v1";

    public IReadOnlyList<ProductInfo> Products => options.Value.Products
        .Select(p => new ProductInfo(p.Key.ToUpperInvariant(), p.Name, p.Resource, string.IsNullOrWhiteSpace(p.BaseUrl) ? null : p.BaseUrl, p.AdminCenterUrl, p.Scope) { Skus = p.Skus })
        .ToList();

    public ProductInfo? Find(string key) => Products.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    private Task<SourceResult<DownstreamResponse>> Get(string product, string path, CancellationToken ct, TimeSpan? cache = null,
        CallIdentity identity = CallIdentity.Admin, string? appTenant = null, string? accept = null, TimeSpan? timeout = null) =>
        downstream.SendAsync(new DownstreamRequest
        {
            System = product.ToUpperInvariant(), Method = HttpMethod.Get, Path = Base + path, CacheFor = cache, Identity = identity,
            AppTenant = appTenant, Accept = accept, Timeout = timeout,
        }, ct);

    public async Task<SourceResult<bool>> SendNotificationMailAsync(string product, string tenantId, string fromAddress, string? fromName, IReadOnlyList<string> to,
        string subject, string text, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = product.ToUpperInvariant(), Method = HttpMethod.Post, Path = Base + "/notifications/mail", Identity = CallIdentity.App, AppTenant = tenantId,
            Body = new { from = new { address = fromAddress, name = fromName }, to, subject, text },
            Audit = new AuditInfo("notification.mail.send", "notification", fromAddress, subject,
                new Dictionary<string, string> { ["product"] = product, ["recipients"] = to.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) }),
        }, ct)).AsDone();

    private Task<SourceResult<DownstreamResponse>> Write(string product, HttpMethod method, string path, object body, AuditInfo audit, CancellationToken ct, string? ifMatch = null) =>
        downstream.SendAsync(new DownstreamRequest
        {
            System = product.ToUpperInvariant(), Method = method, Path = Base + path, Body = body, Audit = audit, IfMatch = ifMatch,
        }, ct);

    public async Task<SourceResult<ProductSummary>> GetSummaryAsync(string product, CallIdentity identity, string? appTenant, CancellationToken ct) =>
        (await Get(product, "/summary", ct, TimeSpan.FromSeconds(60), identity, appTenant)).As<ProductSummary>();

    public async Task<SourceResult<ProductHealth>> GetHealthAsync(string product, CallIdentity identity, string? appTenant, CancellationToken ct) =>
        (await Get(product, "/health", ct, TimeSpan.FromSeconds(30), identity, appTenant)).As<ProductHealth>();

    public async Task<SourceResult<JsonElement>> GetUserCardAsync(string product, string sub, CancellationToken ct) =>
        (await Get(product, "/users/" + Q(sub) + "/card", ct)).AsJson();

    public async Task<SourceResult<JsonElement>> PatchUserCardAsync(string product, string sub, string etag, IReadOnlyDictionary<string, JsonElement> values, string? userName, CancellationToken ct) =>
        (await Write(product, HttpMethod.Patch, "/users/" + Q(sub) + "/card", new { values },
            new AuditInfo("product.card.update", "user", sub, userName, new Dictionary<string, string> { ["product"] = product, ["fields"] = string.Join(',', values.Keys) }), ct, etag)).AsJson();

    public async Task<SourceResult<ProvisioningState>> GetProvisioningAsync(string product, string sub, CancellationToken ct) =>
        (await Get(product, "/users/" + Q(sub) + "/provisioning", ct)).As<ProvisioningState>();

    public async Task<SourceResult<IReadOnlyList<OffboardingStep>>> GetOffboardingStepsAsync(string product, string sub, CancellationToken ct)
    {
        var r = await Get(product, "/users/" + Q(sub) + "/offboarding", ct);
        if (!r.IsOk) return r.As<IReadOnlyList<OffboardingStep>>();
        var data = r.Value!.Data;
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("steps", out var steps)) data = steps;
        try
        {
            return SourceResult<IReadOnlyList<OffboardingStep>>.Ok(data.Deserialize<List<OffboardingStep>>(Json) ?? []);
        }
        catch (JsonException)
        {
            return SourceResult<IReadOnlyList<OffboardingStep>>.Fail(SourceState.Unavailable, "malformed_answer");
        }
    }

    public async Task<SourceResult<OffboardingResult>> RunOffboardingAsync(string product, string sub, IReadOnlyList<OffboardingSelection> steps, bool dryRun, Guid requestId, string? userName, CancellationToken ct)
    {
        var body = new { steps = steps.Select(s => new { id = s.Id, parameters = s.Parameters ?? new Dictionary<string, JsonElement>() }), dryRun, requestId };
        if (dryRun)
        {
            // A dry run changes nothing (contract 6.2): a read, not an audited write.
            var preview = await downstream.SendAsync(new DownstreamRequest
            {
                System = product.ToUpperInvariant(), Method = HttpMethod.Post, Path = Base + "/users/" + Q(sub) + "/offboarding", Body = body,
                Audit = new AuditInfo("offboarding.preview", "user", sub, userName, new Dictionary<string, string> { ["product"] = product }),
            }, ct);
            return NameSteps(preview.As<OffboardingResult>(), steps);
        }
        return NameSteps((await Write(product, HttpMethod.Post, "/users/" + Q(sub) + "/offboarding", body,
            new AuditInfo("offboarding.run", "user", sub, userName, new Dictionary<string, string> { ["product"] = product, ["steps"] = string.Join(',', steps.Select(s => s.Id)), ["requestId"] = requestId.ToString("D") }), ct)).As<OffboardingResult>(), steps);
    }

    /// <summary>
    /// A refused parameter as "&lt;step&gt;.&lt;parameter&gt;", also when the product names it by the step's place in the request:
    /// <c>steps[0].parameters.user</c> (docs/05, 6.2).
    /// </summary>
    private static SourceResult<OffboardingResult> NameSteps(SourceResult<OffboardingResult> r, IReadOnlyList<OffboardingSelection> steps) =>
        r.Errors.Count == 0 ? r : r with { Errors = r.Errors.Select(e => e with { Field = StepField(e.Field, steps) }).ToList() };

    private static string? StepField(string? field, IReadOnlyList<OffboardingSelection> steps)
    {
        const string open = "steps[", parameters = "].parameters.";
        if (field is null || !field.StartsWith(open, StringComparison.Ordinal) || field.IndexOf(parameters, StringComparison.Ordinal) is not (> 0 and var end)) return field;
        return int.TryParse(field.AsSpan(open.Length, end - open.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var i) && i < steps.Count
            ? steps[i].Id + "." + field[(end + parameters.Length)..]
            : field;
    }

    public async Task<SourceResult<OperationInfo>> GetOperationAsync(string product, string id, CancellationToken ct) =>
        (await Get(product, "/operations/" + Q(id), ct)).As<OperationInfo>();

    public async Task<SourceResult<IReadOnlyList<DnsRecord>>> GetDomainRecordsAsync(string product, string domain, bool check, CancellationToken ct) =>
        (await Get(product, "/domains/" + Q(domain) + "/records" + (check ? "?check=true" : ""), ct, check ? null : TimeSpan.FromMinutes(5), timeout: check ? TimeSpan.FromSeconds(10) : null)).AsItems<DnsRecord>();

    public async Task<SourceResult<IReadOnlyList<ReportDefinition>>> ListReportsAsync(string product, CancellationToken ct) =>
        (await Get(product, "/reports", ct, TimeSpan.FromMinutes(10))).AsItems<ReportDefinition>();

    public async Task<SourceResult<ReportData>> GetReportAsync(string product, string name, string period, string? cursor, CancellationToken ct, string? groupBy = null) =>
        (await Get(product, "/reports/" + Q(name) + "?period=" + Q(period) + "&top=500" + (groupBy is null ? "" : "&groupBy=" + Q(groupBy)) + (cursor is null ? "" : "&cursor=" + Q(cursor)), ct, TimeSpan.FromMinutes(5), timeout: TimeSpan.FromSeconds(10))).As<ReportData>();

    public async Task<SourceResult<JsonElement>> GetSettingsAsync(string product, CancellationToken ct) =>
        (await Get(product, "/settings", ct)).AsJson();

    public async Task<SourceResult<JsonElement>> PatchSettingsAsync(string product, string etag, IReadOnlyDictionary<string, JsonElement> values, CancellationToken ct) =>
        (await Write(product, HttpMethod.Patch, "/settings", new { values },
            new AuditInfo("product.settings.update", "setting", product, null, new Dictionary<string, string> { ["fields"] = string.Join(',', values.Keys) }), ct, etag)).AsJson();

    public async Task<SourceResult<JsonElement>> GetAuditAsync(string product, AuditQuery query, CancellationToken ct)
    {
        var qs = $"?from={Q(query.From.UtcDateTime.ToString("O"))}&to={Q(query.To.UtcDateTime.ToString("O"))}&top={query.Top}";
        if (query.Actor is not null) qs += "&actor=" + Q(query.Actor);
        if (query.Action is not null) qs += "&action=" + Q(query.Action);
        if (query.Target is not null) qs += "&target=" + Q(query.Target);
        if (query.Q is not null) qs += "&q=" + Q(query.Q);
        if (query.Cursor is not null) qs += "&cursor=" + Q(query.Cursor);
        return (await Get(product, "/audit" + qs, ct, timeout: TimeSpan.FromSeconds(10))).AsJson();
    }

    public async Task<SourceResult<ProductFeedbackPage>> GetFeedbackAsync(string product, DateTimeOffset from, DateTimeOffset to, string? kind, string? cursor, CancellationToken ct)
    {
        var qs = $"?from={Q(from.UtcDateTime.ToString("O"))}&to={Q(to.UtcDateTime.ToString("O"))}&top=100";
        if (kind is not null) qs += "&kind=" + Q(kind);
        if (cursor is not null) qs += "&cursor=" + Q(cursor);
        return (await Get(product, "/feedback" + qs, ct, timeout: TimeSpan.FromSeconds(10))).As<ProductFeedbackPage>();
    }

    public async Task<SourceResult<IReadOnlyList<LinkItem>>> GetLinksAsync(string product, CancellationToken ct) =>
        (await Get(product, "/links", ct, TimeSpan.FromMinutes(10))).AsItems<LinkItem>();
}
