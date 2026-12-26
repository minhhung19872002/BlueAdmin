using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueOffice add-ins client (P-OFFICE-15) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class OfficeAddins(IDownstream downstream) : IOfficeAddins
{
    private const string System = "OFFICE";
    private const string Base = "/blueadmin/v1/addins";

    public async Task<SourceResult<AddinList>> ListAsync(CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base }, ct)).As<AddinList>();

    public async Task<SourceResult<OfficeAddin>> DeployAsync(AddinChange addin, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Post, Path = Base, Body = Body(addin),
            Audit = new AuditInfo("addin.deploy", "addin", null, null, Details(addin)),
        }, ct)).As<OfficeAddin>();

    public async Task<SourceResult<OfficeAddin>> UpdateAsync(string id, string etag, string? name, AddinChange change, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Patch, Path = Base + "/" + Q(id), Body = Body(change), IfMatch = etag,
            Audit = new AuditInfo("addin.update", "addin", id, name, Details(change)),
        }, ct)).As<OfficeAddin>();

    public async Task<SourceResult<bool>> RemoveAsync(string id, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Delete, Path = Base + "/" + Q(id),
            Audit = new AuditInfo("addin.remove", "addin", id, name, null),
        }, ct)).AsDone();

    /// <summary>Only what changes is sent (contract 3.4).</summary>
    private static Dictionary<string, object> Body(AddinChange c)
    {
        var body = new Dictionary<string, object>();
        if (c.Manifest is not null) body["manifest"] = c.Manifest;
        if (c.Enabled is { } enabled) body["enabled"] = enabled;
        if (c.Trusted is { } trusted) body["trusted"] = trusted;
        if (c.Assignment is { } a) body["assignment"] = new { mode = a.Mode, users = a.Users ?? [], groups = a.Groups ?? [] };
        return body;
    }

    private static Dictionary<string, string> Details(AddinChange c)
    {
        var d = new Dictionary<string, string>();
        if (c.Manifest is not null) d["manifest"] = c.Manifest.Length.ToString(CultureInfo.InvariantCulture);
        if (c.Enabled is { } enabled) d["enabled"] = enabled ? "true" : "false";
        if (c.Trusted is { } trusted) d["trusted"] = trusted ? "true" : "false";
        if (c.Assignment is { } a)
        {
            d["assignment"] = a.Mode;
            d["users"] = (a.Users?.Count ?? 0).ToString(CultureInfo.InvariantCulture);
            d["groups"] = (a.Groups?.Count ?? 0).ToString(CultureInfo.InvariantCulture);
        }
        return d;
    }
}
