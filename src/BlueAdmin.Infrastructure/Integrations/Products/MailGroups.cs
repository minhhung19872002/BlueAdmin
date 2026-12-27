using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Products;

/// <summary>BlueMail groups client (P-MAIL-22) through <see cref="IDownstream"/>: every write is audited there.</summary>
public sealed class MailGroups(IDownstream downstream) : IMailGroups
{
    private const string System = "MAIL";
    private const string Base = "/blueadmin/v1/groups/";

    public async Task<SourceResult<MailGroup>> GetAsync(string groupId, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = System, Method = HttpMethod.Get, Path = Base + Q(groupId) }, ct)).As<MailGroup>();

    public async Task<SourceResult<MailGroup>> UpdateAsync(string groupId, string etag, bool? allowExternalSenders, IReadOnlyList<string>? contacts, IReadOnlyList<string>? contactsBefore, string? name, CancellationToken ct, bool? copyToMembers = null)
    {
        var body = new Dictionary<string, object>();
        var details = new Dictionary<string, string>();
        if (allowExternalSenders is { } allow) (body["allowExternalSenders"], details["allowExternalSenders"]) = (allow, allow ? "true" : "false");
        if (copyToMembers is { } copy) (body["copyToMembers"], details["copyToMembers"]) = (copy, copy ? "true" : "false");
        if (contacts is not null) (body["contacts"], details["contacts"]) = (contacts, contacts.Count.ToString(CultureInfo.InvariantCulture));
        if (contacts is not null && contactsBefore is not null)
        {
            details["contactsAdded"] = contacts.Except(contactsBefore, StringComparer.Ordinal).Count().ToString(CultureInfo.InvariantCulture);
            details["contactsRemoved"] = contactsBefore.Except(contacts, StringComparer.Ordinal).Count().ToString(CultureInfo.InvariantCulture);
        }
        return (await downstream.SendAsync(new DownstreamRequest
        {
            System = System, Method = HttpMethod.Patch, Path = Base + Q(groupId), Body = body, IfMatch = etag,
            Audit = new AuditInfo("group.mail.update", "group", groupId, name, details),
        }, ct)).As<MailGroup>();
    }

    public async Task<SourceResult<GroupPart>> GetPartAsync(string product, string groupId, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = product, Method = HttpMethod.Get, Path = Base + Q(groupId) }, ct)).As<GroupPart>();
}
