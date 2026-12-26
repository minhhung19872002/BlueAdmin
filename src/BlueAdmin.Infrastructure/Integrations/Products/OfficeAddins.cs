using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;
using BlueAdmin.Infrastructure.Integrations.Downstream;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueOffice add-ins client (P-OFFICE-15) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class OfficeAddins(IDownstream downstream) : IOfficeAddins
{
    private const string Base = "/blueadmin/v1/addins";

    /// <summary>BlueOffice may fetch a manifest from its address first (at most 10 s, contract 5.6).</summary>
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(20);

    public async Task<SourceResult<Page<OfficeAddin>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct)
    {
        var qs = "?top=" + Math.Clamp(top, 1, 500);
        if (!string.IsNullOrWhiteSpace(search)) qs += "&search=" + Q(search.Trim());
        if (!string.IsNullOrEmpty(cursor)) qs += "&cursor=" + Q(cursor);
        return (await downstream.SendAsync(new DownstreamRequest { System = Systems.Office, Method = HttpMethod.Get, Path = Base + qs }, ct)).As<Page<OfficeAddin>>();
    }

    public async Task<SourceResult<OfficeAddin>> GetAsync(string id, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = Systems.Office, Method = HttpMethod.Get, Path = Base + "/" + Q(id) }, ct)).As<OfficeAddin>();

    public async Task<SourceResult<OfficeAddin>> CheckAsync(IReadOnlyDictionary<string, JsonElement> source, CancellationToken ct)
    {
        var body = new Dictionary<string, JsonElement>(source, StringComparer.Ordinal) { ["dryRun"] = JsonSerializer.SerializeToElement(true) };
        return (await Write(HttpMethod.Post, Base, body, null, new AuditInfo("addin.check", "addin", Target(source), null, null), ct)).As<OfficeAddin>();
    }

    public async Task<SourceResult<OfficeAddin>> CheckUpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct)
    {
        var body = new Dictionary<string, JsonElement>(values, StringComparer.Ordinal) { ["dryRun"] = JsonSerializer.SerializeToElement(true) };
        return (await Write(HttpMethod.Patch, Base + "/" + Q(id), body, etag, new AuditInfo("addin.check", "addin", id, name, null), ct)).As<OfficeAddin>();
    }

    public async Task<SourceResult<OfficeAddin>> DeployAsync(IReadOnlyDictionary<string, JsonElement> body, string target, CancellationToken ct) =>
        (await Write(HttpMethod.Post, Base, body, null, new AuditInfo("addin.deploy", "addin", target, null, Details(body)), ct)).As<OfficeAddin>();

    public async Task<SourceResult<OfficeAddin>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct) =>
        (await Write(HttpMethod.Patch, Base + "/" + Q(id), values, etag, new AuditInfo("addin.update", "addin", id, name, Details(values)), ct)).As<OfficeAddin>();

    public async Task<SourceResult<bool>> RemoveAsync(string id, string? name, CancellationToken ct) =>
        (await Write(HttpMethod.Delete, Base + "/" + Q(id), null, null, new AuditInfo("addin.remove", "addin", id, name, null), ct)).AsDone();

    private Task<SourceResult<DownstreamResponse>> Write(HttpMethod method, string path, object? body, string? etag, AuditInfo audit, CancellationToken ct) =>
        downstream.SendAsync(new DownstreamRequest { System = Systems.Office, Method = method, Path = path, Body = body, IfMatch = etag, Timeout = FetchTimeout, Audit = audit }, ct);

    private static string Target(IReadOnlyDictionary<string, JsonElement> body) =>
        body.TryGetValue("manifestUrl", out var url) ? url.GetString() ?? ""
        : body.TryGetValue("manifest", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()! : "";

    /// <summary>The audit row says what changed and who gets it, never the manifest itself.</summary>
    private static Dictionary<string, string> Details(IReadOnlyDictionary<string, JsonElement> body)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal) { ["fields"] = string.Join(',', body.Keys) };
        foreach (var key in new[] { "enabled", "trusted" })
        {
            if (body.TryGetValue(key, out var v)) d[key] = v.GetRawText();
        }
        if (body.TryGetValue("manifestUrl", out var url)) d["manifestUrl"] = url.GetString() ?? "";
        if (body.TryGetValue("assignment", out var a))
        {
            d["mode"] = a.GetProperty("mode").GetString()!;
            d["scope"] = a.GetProperty("scope").GetString()!;
            foreach (var who in new[] { "users", "groups" })
            {
                if (a.GetProperty(who).GetArrayLength() > 0) d[who] = string.Join(',', a.GetProperty(who).EnumerateArray().Take(20).Select(x => x.GetString()));
            }
        }
        return d;
    }
}
