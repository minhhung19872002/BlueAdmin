using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;
using BlueAdmin.Infrastructure.Integrations.Downstream;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueMail groups client (P-MAIL-22) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class MailGroups(IDownstream downstream) : IMailGroups
{
    private const string Base = "/blueadmin/v1/groups/";

    public async Task<SourceResult<MailGroup>> GetAsync(string id, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = Systems.Mail, Method = HttpMethod.Get, Path = Base + Q(id) }, ct)).As<MailGroup>();

    public async Task<SourceResult<MailGroup>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, IReadOnlyDictionary<string, string> details, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.Mail, Method = HttpMethod.Patch, Path = Base + Q(id), Body = values, IfMatch = etag,
            Audit = new AuditInfo("group.mail.update", "group", id, name, new Dictionary<string, string>(details)),
        }, ct)).As<MailGroup>();
}
