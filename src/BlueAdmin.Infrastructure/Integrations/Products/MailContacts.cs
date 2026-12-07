using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;
using BlueAdmin.Infrastructure.Integrations.Downstream;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueMail contacts client (P-MAIL-12) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class MailContacts(IDownstream downstream) : IMailContacts
{
    private const string System = "MAIL";
    private const string Base = "/blueadmin/v1/contacts";

    public async Task<SourceResult<Page<MailContact>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct)
    {
        var qs = "?top=" + Math.Clamp(top, 1, 500);
        if (!string.IsNullOrWhiteSpace(search)) qs += "&search=" + Q(search.Trim());
        if (!string.IsNullOrEmpty(cursor)) qs += "&cursor=" + Q(cursor);
        return (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + qs }, ct)).As<Page<MailContact>>();
    }

    public async Task<SourceResult<MailContact>> GetAsync(string id, CancellationToken ct)
    {
        var r = (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + "/" + Q(id) }, ct)).As<MailContact>();
        // The ETag header is the version to send back in If-Match (contract 3.4).
        return r.IsOk && r.Value!.Etag is null && r.ETag is not null ? SourceResult<MailContact>.Ok(r.Value with { Etag = r.ETag }, r.ETag, r.ContractVersion) : r;
    }

    public async Task<SourceResult<MailContact>> CreateAsync(IReadOnlyDictionary<string, JsonElement> values, CancellationToken ct)
    {
        var email = values.TryGetValue("email", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()?.Trim().ToLowerInvariant() : null;
        var name = values.TryGetValue("displayName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Post, Path = Base, Body = values,
            Audit = new AuditInfo("contact.create", "contact", email, name, new Dictionary<string, string> { ["fields"] = string.Join(',', values.Keys) }),
        }, ct)).As<MailContact>();
    }

    public async Task<SourceResult<MailContact>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Patch, Path = Base + "/" + Q(id), Body = values, IfMatch = etag,
            Audit = new AuditInfo("contact.update", "contact", id, name, new Dictionary<string, string> { ["fields"] = string.Join(',', values.Keys) }),
        }, ct)).As<MailContact>();

    public async Task<SourceResult<bool>> DeleteAsync(string id, string? name, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Delete, Path = Base + "/" + Q(id),
            Audit = new AuditInfo("contact.delete", "contact", id, name, null),
        }, ct)).AsDone();
}
