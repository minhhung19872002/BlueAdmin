using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Contacts;

/// <summary>
/// Organisation mail contacts (admin center Users › Contacts, inventory A-019): outside addresses in the address book.
/// BlueMail owns them (P-MAIL-12); BlueAdmin lists, adds, edits and deletes through its admin contract.
/// </summary>
public sealed record ContactListDto(SourceDto<IReadOnlyList<MailContact>> Contacts, string? NextCursor, bool CanEdit, string? AdminCenterUrl);

public sealed record ListContacts(string? Search, string? Cursor, int Top = 100) : IRequest<ContactListDto>;

public sealed record GetContact(string Id) : IRequest<MailContact>;

public sealed record CreateContact(IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<MailContact>;

public sealed record UpdateContact(string Id, string? Etag, IReadOnlyDictionary<string, JsonElement>? Values) : IRequest<MailContact>;

public sealed record DeleteContact(string Id) : IRequest<Unit>;

internal static class ContactFields
{
    /// <summary>The fields BlueMail accepts (P-MAIL-12); anything else is refused here rather than sent.</summary>
    public static readonly IReadOnlySet<string> Writable = new HashSet<string>(StringComparer.Ordinal)
    {
        "displayName", "email", "givenName", "familyName", "company", "jobTitle", "phone", "hiddenFromDirectory",
    };

    public static IReadOnlyDictionary<string, JsonElement> Check(IReadOnlyDictionary<string, JsonElement>? values)
    {
        if (values is null || values.Count == 0) throw AppException.Invalid("no_changes");
        if (values.Keys.FirstOrDefault(k => !Writable.Contains(k)) is { } unknown) throw AppException.Invalid("field_unknown", unknown);
        return values;
    }
}

public sealed class ListContactsHandler(IMailContacts contacts, IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<ListContacts, ContactListDto>
{
    public async Task<ContactListDto> Handle(ListContacts r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var mail = products.Find(Systems.Mail);
        var result = await contacts.ListAsync(r.Search, r.Cursor, r.Top, ct);
        return new ContactListDto(
            SourceDto.From(Systems.Mail, result.Map<IReadOnlyList<MailContact>>(p => p.Items), mail?.AdminCenterUrl),
            result.Value?.NextCursor, admin.Has(Permission.ContactsWrite), mail?.AdminCenterUrl);
    }
}

public sealed class GetContactHandler(IMailContacts contacts) : IRequestHandler<GetContact, MailContact>
{
    public async Task<MailContact> Handle(GetContact r, CancellationToken ct) => (await contacts.GetAsync(r.Id, ct)).OrThrow();
}

public sealed class CreateContactHandler(IMailContacts contacts) : IRequestHandler<CreateContact, MailContact>
{
    public async Task<MailContact> Handle(CreateContact r, CancellationToken ct)
    {
        var values = ContactFields.Check(r.Values);
        foreach (var required in new[] { "displayName", "email" })
        {
            if (!values.TryGetValue(required, out var v) || v.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(v.GetString()))
            {
                throw AppException.Invalid("field_required", required);
            }
        }
        return (await contacts.CreateAsync(values, ct)).OrThrow();
    }
}

public sealed class UpdateContactHandler(IMailContacts contacts) : IRequestHandler<UpdateContact, MailContact>
{
    public async Task<MailContact> Handle(UpdateContact r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        var values = ContactFields.Check(r.Values);
        var name = values.TryGetValue("displayName", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
        return (await contacts.UpdateAsync(r.Id, r.Etag, values, name, ct)).OrThrow();
    }
}

public sealed class DeleteContactHandler(IMailContacts contacts) : IRequestHandler<DeleteContact, Unit>
{
    public async Task<Unit> Handle(DeleteContact r, CancellationToken ct)
    {
        // The name is read first so the audit row says whom it was (the id alone means nothing to a reader).
        var current = await contacts.GetAsync(r.Id, ct);
        if (current.State == SourceState.NotFound) throw AppException.NotFound("contact_not_found");
        (await contacts.DeleteAsync(r.Id, current.Value?.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}
