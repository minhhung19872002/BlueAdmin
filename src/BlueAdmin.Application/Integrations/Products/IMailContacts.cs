using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>An organisation mail contact: an outside address in the address book (BlueMail P-MAIL-12, contract 1.0).</summary>
public sealed record MailContact(
    string Id, string DisplayName, string Email, string? GivenName, string? FamilyName, string? Company, string? JobTitle, string? Phone,
    bool HiddenFromDirectory, DateTimeOffset? CreatedAt, string? Etag);

/// <summary>BlueMail's organisation contacts (<c>/blueadmin/v1/contacts</c>, P-MAIL-12). BlueMail owns the data.</summary>
public interface IMailContacts
{
    Task<SourceResult<Page<MailContact>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct);
    Task<SourceResult<MailContact>> GetAsync(string id, CancellationToken ct);
    Task<SourceResult<MailContact>> CreateAsync(IReadOnlyDictionary<string, JsonElement> values, CancellationToken ct);
    Task<SourceResult<MailContact>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct);
    Task<SourceResult<bool>> DeleteAsync(string id, string? name, CancellationToken ct);
}
