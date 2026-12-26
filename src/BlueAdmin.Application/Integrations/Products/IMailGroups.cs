using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>An outside address that gets the mail of a group: a contact of the organization.</summary>
public sealed record MailGroupContact(string Id, string? DisplayName, string? Email);

/// <summary>
/// The mail side of a BlueID group (P-MAIL-22, admin contract 5.4). <paramref name="WhoCanPost"/> other than everyone still refuses outsiders;
/// <paramref name="OtherExternalMembers"/> are outside addresses that are not contacts, read only.
/// </summary>
public sealed record MailGroup(
    string Id, string? Name, string? Email, bool AllowExternalSenders, string? WhoCanPost, bool Moderated,
    IReadOnlyList<MailGroupContact>? Contacts, IReadOnlyList<string>? OtherExternalMembers, string? Etag);

/// <summary>BlueMail's side of groups (<c>/blueadmin/v1/groups/{id}</c>). BlueMail owns the data; <c>group_not_found</c> = it keeps no mail for the group.</summary>
public interface IMailGroups
{
    Task<SourceResult<MailGroup>> GetAsync(string groupId, CancellationToken ct);
    Task<SourceResult<MailGroup>> UpdateAsync(string groupId, string etag, bool? allowExternalSenders, IReadOnlyList<string>? contacts, IReadOnlyList<string>? contactsBefore, string? name, CancellationToken ct);
}
