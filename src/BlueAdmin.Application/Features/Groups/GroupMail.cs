using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Groups;

/// <summary>Who outside the organization can write to a group and which contacts get its mail (docs/11 M-118, M-120).</summary>
public sealed record GetGroupMail(string GroupId) : IRequest<SourceDto<MailGroup>>;

public sealed class GetGroupMailHandler(IMailGroups groups, IProductAdmin products) : IRequestHandler<GetGroupMail, SourceDto<MailGroup>>
{
    public async Task<SourceDto<MailGroup>> Handle(GetGroupMail r, CancellationToken ct) =>
        SourceDto.From(Systems.Mail, await groups.GetAsync(r.GroupId, ct), products.Find(Systems.Mail)?.AdminCenterUrl);
}

/// <summary>Null = unchanged; <paramref name="Contacts"/> replaces the whole list.</summary>
public sealed record UpdateGroupMail(string GroupId, string? Etag, bool? AllowExternalSenders, IReadOnlyList<string>? Contacts, string? Name) : IRequest<MailGroup>
{
    public const int MaxContacts = 500;
}

public sealed class UpdateGroupMailHandler(IMailGroups groups) : IRequestHandler<UpdateGroupMail, MailGroup>
{
    public async Task<MailGroup> Handle(UpdateGroupMail r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        if (r.AllowExternalSenders is null && r.Contacts is null) throw AppException.Invalid("no_changes");
        if (r.Contacts is { Count: > UpdateGroupMail.MaxContacts }) throw AppException.Invalid("too_many_contacts", "contacts");
        var contacts = r.Contacts?.Distinct(StringComparer.Ordinal).ToList();
        // The log says who came and went; the count is right only for the version the admin changes.
        var before = contacts is null ? null : (await groups.GetAsync(r.GroupId, ct)).Value;
        IReadOnlyList<string>? was = before?.Etag == r.Etag ? before?.Contacts?.Select(c => c.Id).ToList() ?? [] : null;
        return (await groups.UpdateAsync(r.GroupId, r.Etag, r.AllowExternalSenders, contacts, was, r.Name, ct)).OrThrow();
    }
}
