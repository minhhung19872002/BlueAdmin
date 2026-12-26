using System.Globalization;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Groups;

/// <summary>A group's mail settings, kept by BlueMail (docs/11 M-110, M-118, M-120; P-MAIL-22): outside senders, and mail contacts as members.</summary>
public sealed record GetGroupMail(string Id) : IRequest<SourceDto<MailGroup>>;

/// <param name="Contacts">Ids of the organisation's mail contacts: the whole list, or null to leave it.</param>
public sealed record UpdateGroupMail(string Id, string? Etag, bool? AllowExternalSenders, IReadOnlyList<string>? Contacts) : IRequest<MailGroup>
{
    public const int MaxContacts = 500;
}

public sealed class GetGroupMailHandler(IMailGroups groups, IProductAdmin products) : IRequestHandler<GetGroupMail, SourceDto<MailGroup>>
{
    public async Task<SourceDto<MailGroup>> Handle(GetGroupMail r, CancellationToken ct) =>
        SourceDto.From(Systems.Mail, await groups.GetAsync(r.Id, ct), products.Find(Systems.Mail)?.AdminCenterUrl);
}

public sealed class UpdateGroupMailHandler(IMailGroups groups) : IRequestHandler<UpdateGroupMail, MailGroup>
{
    public async Task<MailGroup> Handle(UpdateGroupMail r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        if (r.AllowExternalSenders is null && r.Contacts is null) throw AppException.Invalid("no_changes");
        if (r.Contacts is { Count: > UpdateGroupMail.MaxContacts }) throw AppException.Invalid("group_contacts_limit", "contacts");
        if (r.Contacts?.Any(string.IsNullOrWhiteSpace) == true) throw AppException.Invalid("field_invalid", "contacts");

        // Read first: the audit row then says which group it was and how many contacts came and went.
        var current = (await groups.GetAsync(r.Id, ct)).OrThrow();
        var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var details = new Dictionary<string, string>(StringComparer.Ordinal);
        if (r.AllowExternalSenders is { } external)
        {
            values["allowExternalSenders"] = JsonSerializer.SerializeToElement(external);
            details["allowExternalSenders"] = external ? "true" : "false";
        }
        if (r.Contacts is { } wanted)
        {
            var had = (current.Contacts ?? []).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
            var ids = wanted.Distinct(StringComparer.Ordinal).ToList();
            values["contacts"] = JsonSerializer.SerializeToElement(ids);
            details["contactsAdded"] = ids.Count(i => !had.Contains(i)).ToString(CultureInfo.InvariantCulture);
            details["contactsRemoved"] = had.Except(ids).Count().ToString(CultureInfo.InvariantCulture);
        }
        return (await groups.UpdateAsync(r.Id, r.Etag, values, current.Name, details, ct)).OrThrow();
    }
}
