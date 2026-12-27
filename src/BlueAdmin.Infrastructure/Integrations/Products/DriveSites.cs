using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueDrive sites client (P-DRIVE-12) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class DriveSites(IDownstream downstream) : IDriveSites
{
    private const string System = "DRIVE";
    private const string Base = "/blueadmin/v1/sites";

    public Task<SourceResult<Page<DriveSite>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct) => PageAsync(null, search, cursor, top, ct);

    public async Task<SourceResult<Page<DriveSite>>> ListDeletedAsync(string? search, string? cursor, int top, CancellationToken ct)
    {
        var r = await PageAsync("deleted", search, cursor, top, ct);
        if (!r.IsOk) return r;
        // A BlueDrive from before the parameter ignores it and answers the active sites, which have no deletedAt.
        if (r.Value!.Items.Any(s => s.DeletedAt is null)) return NoDeletedSites;
        if (r.Value.Items.Count > 0) return r;
        // Nothing found looks the same from both: only a BlueDrive that reads the parameter refuses a value it does not know (docs/05, 12.1).
        var probe = await PageAsync("unknown", null, null, 1, ct);
        return probe.State switch
        {
            SourceState.Ok => NoDeletedSites,
            SourceState.Rejected => r,
            _ => probe,
        };
    }

    private static SourceResult<Page<DriveSite>> NoDeletedSites => SourceResult<Page<DriveSite>>.Fail(SourceState.Unsupported);

    private async Task<SourceResult<Page<DriveSite>>> PageAsync(string? status, string? search, string? cursor, int top, CancellationToken ct)
    {
        var qs = "?top=" + Math.Clamp(top, 1, 200);
        if (status is not null) qs += "&status=" + status;
        if (!string.IsNullOrWhiteSpace(search)) qs += "&search=" + Q(search.Trim());
        if (!string.IsNullOrEmpty(cursor)) qs += "&cursor=" + Q(cursor);
        return (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + qs }, ct)).As<Page<DriveSite>>();
    }

    public async Task<SourceResult<DriveSite>> GetAsync(string id, CancellationToken ct)
    {
        var r = (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + "/" + Q(id) }, ct)).As<DriveSite>();
        return r.IsOk && r.Value!.Etag is null && r.ETag is not null ? SourceResult<DriveSite>.Ok(r.Value with { Etag = r.ETag }, r.ETag, r.ContractVersion) : r;
    }

    public async Task<SourceResult<DriveSite>> CreateAsync(string name, IReadOnlyList<string> owners, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Post, Path = Base, Body = new { name, owners },
            Audit = new AuditInfo("site.create", "site", name, name, new Dictionary<string, string> { ["owners"] = string.Join(',', owners) }),
        }, ct)).As<DriveSite>();

    public async Task<SourceResult<DriveSite>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Patch, Path = Base + "/" + Q(id), Body = values, IfMatch = etag,
            Audit = new AuditInfo("site.update", "site", id, name, new Dictionary<string, string> { ["fields"] = string.Join(',', values.Keys.Order(StringComparer.Ordinal)) }),
        }, ct)).As<DriveSite>();

    public async Task<SourceResult<bool>> DeleteAsync(string id, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Delete, Path = Base + "/" + Q(id), Audit = new AuditInfo("site.delete", "site", id, name),
        }, ct)).AsDone();

    public async Task<SourceResult<DriveSite>> RestoreAsync(string id, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Post, Path = Base + "/" + Q(id) + "/restore", Audit = new AuditInfo("site.restore", "site", id, name),
        }, ct)).As<DriveSite>();

    public async Task<SourceResult<bool>> PurgeAsync(string id, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Post, Path = Base + "/" + Q(id) + "/purge", Audit = new AuditInfo("site.purge", "site", id, name),
        }, ct)).AsDone();
}
