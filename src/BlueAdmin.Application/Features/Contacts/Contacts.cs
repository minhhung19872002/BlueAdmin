using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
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

/// <summary>Contacts as CSV (admin center "Export contacts", A-019): BlueAdmin pages through BlueMail's list (P-MAIL-12).</summary>
public sealed record ExportContacts(string? Search) : IRequest<string>
{
    public const int MaxRows = 50_000;
    public const string Header = "displayName,email,givenName,familyName,company,jobTitle,phone,hiddenFromDirectory";
}

public sealed class ExportContactsHandler(IMailContacts contacts, IActionRecorder recorder) : IRequestHandler<ExportContacts, string>
{
    public async Task<string> Handle(ExportContacts r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append(ExportContacts.Header).Append(",createdAt,id\r\n");
        string? cursor = null;
        var rows = 0;
        do
        {
            var page = (await contacts.ListAsync(r.Search, cursor, 500, ct)).OrThrow();
            foreach (var c in page.Items)
            {
                if (++rows > ExportContacts.MaxRows) throw AppException.Invalid(Csv.TooManyRows);
                sb.AppendJoin(',', new[]
                {
                    c.DisplayName, c.Email, c.GivenName ?? "", c.FamilyName ?? "", c.Company ?? "", c.JobTitle ?? "", c.Phone ?? "",
                    c.HiddenFromDirectory ? "true" : "false", c.CreatedAt?.ToString("O", System.Globalization.CultureInfo.InvariantCulture) ?? "", c.Id,
                }.Select(Csv.Escape)).Append("\r\n");
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        await recorder.RecordAsync("contact.export", "contacts", "all", null, true,
            details: new Dictionary<string, string> { ["rows"] = rows.ToString(System.Globalization.CultureInfo.InvariantCulture) }, ct: ct);
        return sb.ToString();
    }
}

/// <summary>
/// "Add multiple contacts" (A-019): a CSV with the export's columns (displayName and email required), at most 200 rows.
/// Each row is one create at BlueMail with its own audit row; a refused row does not stop the others.
/// </summary>
public sealed record ImportContacts(string? Csv) : IRequest<ContactImportResult>
{
    public const int MaxRows = 200;
}

public sealed record ContactImportRow(int Row, string? Email, bool Ok, string? Code, string? Field);

public sealed record ContactImportResult(int Added, int Failed, IReadOnlyList<ContactImportRow> Rows);

public sealed class ImportContactsHandler(IMailContacts contacts, IActionRecorder recorder) : IRequestHandler<ImportContacts, ContactImportResult>
{
    private static readonly string[] Required = ["displayName", "email"];

    public async Task<ContactImportResult> Handle(ImportContacts r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Csv)) throw AppException.Invalid("csv_empty", "csv");
        var table = Csv.Parse(r.Csv);
        if (table.Count < 2) throw AppException.Invalid("csv_empty", "csv");
        var header = table[0].Select(h => h.Trim()).ToList();
        if (header.FirstOrDefault(h => h.Length > 0 && !ContactFields.Writable.Contains(h) && h is not "createdAt" and not "id") is { } unknown)
            throw AppException.Invalid("csv_column_unknown", unknown);
        if (!header.Contains("displayName") || !header.Contains("email")) throw AppException.Invalid("csv_columns_missing", "csv");
        if (table.Count - 1 > ImportContacts.MaxRows) throw AppException.Invalid("csv_too_many_rows", "csv");

        var results = new List<ContactImportRow>();
        for (var i = 1; i < table.Count; i++)
        {
            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            for (var c = 0; c < header.Count && c < table[i].Count; c++)
            {
                var name = header[c];
                var cell = Unescape(table[i][c].Trim());
                if (!ContactFields.Writable.Contains(name) || cell.Length == 0) continue;
                values[name] = name == "hiddenFromDirectory"
                    ? JsonSerializer.SerializeToElement(cell.Equals("true", StringComparison.OrdinalIgnoreCase) || cell == "1")
                    : JsonSerializer.SerializeToElement(cell);
            }
            var email = values.TryGetValue("email", out var e) ? e.GetString() : null;
            var missing = Required.FirstOrDefault(f => !values.ContainsKey(f));
            if (missing is not null)
            {
                results.Add(new ContactImportRow(i + 1, email, false, "field_required", missing));
                continue;
            }
            var created = await contacts.CreateAsync(values, ct);
            results.Add(created.IsOk
                ? new ContactImportRow(i + 1, email, true, null, null)
                : new ContactImportRow(i + 1, email, false, created.ErrorCode ?? created.State.ToString(), created.Errors.Count > 0 ? created.Errors[0].Field : null));
        }
        var added = results.Count(x => x.Ok);
        await recorder.RecordAsync("contact.import", "contacts", "csv", null, added > 0 || results.Count == 0,
            details: new Dictionary<string, string>
            {
                ["added"] = added.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["failed"] = (results.Count - added).ToString(System.Globalization.CultureInfo.InvariantCulture),
            }, ct: ct);
        return new ContactImportResult(added, results.Count - added, results);
    }

    /// <summary>Undoes the export's guard against formulas ("'+84…" back to "+84…"), so an exported file imports as it was.</summary>
    private static string Unescape(string cell) => cell.Length > 1 && cell[0] == '\'' && "=+-@".Contains(cell[1], StringComparison.Ordinal) ? cell[1..] : cell;
}
