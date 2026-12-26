using System.Text.Json;
using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

public sealed record MailGroupContact(string Id, string DisplayName, string Email);

/// <summary>What a group with an email address has at BlueMail and not at BlueID (P-MAIL-22, admin contract 5.5).</summary>
/// <param name="WhoCanPost">Read only: ANYONE, DOMAIN, MEMBERS or MANAGERS; the last two refuse outsiders whatever <paramref name="AllowExternalSenders"/> says.</param>
/// <param name="OtherExternalMembers">Read only: outside addresses typed in at BlueMail's own console.</param>
public sealed record MailGroup(
    string Id, string? Name, string? Email, bool AllowExternalSenders, string? WhoCanPost, bool Moderated,
    IReadOnlyList<MailGroupContact>? Contacts, IReadOnlyList<string>? OtherExternalMembers, string? Etag);

/// <summary>BlueMail's side of a BlueID group (<c>/blueadmin/v1/groups/{id}</c>).</summary>
public interface IMailGroups
{
    Task<SourceResult<MailGroup>> GetAsync(string id, CancellationToken ct);
    Task<SourceResult<MailGroup>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, IReadOnlyDictionary<string, string> details, CancellationToken ct);
}
