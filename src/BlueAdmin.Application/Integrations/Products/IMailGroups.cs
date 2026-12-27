using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>An outside address that gets the mail of a group: a contact of the organization.</summary>
public sealed record MailGroupContact(string Id, string? DisplayName, string? Email);

/// <summary>
/// The mail side of a BlueID group (P-MAIL-22, admin contract 5.4). <paramref name="WhoCanPost"/> other than everyone still refuses outsiders;
/// <paramref name="OtherExternalMembers"/> are outside addresses that are not contacts, read only. <paramref name="CopyToMembers"/> is null for
/// groups that are not collaboration groups.
/// </summary>
public sealed record MailGroup(
    string Id, string? Name, string? Email, bool AllowExternalSenders, string? WhoCanPost, bool Moderated,
    IReadOnlyList<MailGroupContact>? Contacts, IReadOnlyList<string>? OtherExternalMembers, string? Etag, bool? CopyToMembers = null);

/// <summary>What a product opened for a collaboration group (admin contract 5.4): a shared mailbox, a chat space or a site.</summary>
/// <param name="State">PENDING | PROVISIONED | CLOSED.</param>
/// <param name="Url">Where people open it; null while it cannot be opened.</param>
public sealed record GroupPart(string Id, bool Collaboration = false, string? State = null, string? Url = null, long? StorageUsed = null);

/// <summary>BlueMail's side of groups (<c>/blueadmin/v1/groups/{id}</c>). BlueMail owns the data; <c>group_not_found</c> = it keeps no mail for the group.</summary>
public interface IMailGroups
{
    Task<SourceResult<MailGroup>> GetAsync(string groupId, CancellationToken ct);
    Task<SourceResult<MailGroup>> UpdateAsync(string groupId, string etag, bool? allowExternalSenders, IReadOnlyList<string>? contacts, IReadOnlyList<string>? contactsBefore, string? name, CancellationToken ct, bool? copyToMembers = null);

    /// <summary>The part of one product (MAIL, CHAT, DRIVE) for a collaboration group.</summary>
    Task<SourceResult<GroupPart>> GetPartAsync(string product, string groupId, CancellationToken ct);
}
