using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;

namespace BlueAdmin.Application.Features.Users;

/// <summary>List views of spec 6.2.1 (left navigation + filters).</summary>
public static class UserViews
{
    public const string Active = "active";
    public const string Guests = "guests";
    public const string Resources = "resources";
    public const string SharedMailboxes = "sharedMailboxes";
    public const string Rooms = "rooms";
    public const string Blocked = "blocked";
    public const string Members = "members";

    /// <summary>Members of the organization's priority accounts group (docs/11 M-074).</summary>
    public const string Priority = "priority";

    /// <summary>People with a mailbox at BlueMail and no mail licence (docs/11 M-056).</summary>
    public const string MailboxUnlicensed = "mailboxUnlicensed";

    /// <summary>"Users with errors" (docs/11 M-054): people with a license that gives them nothing now.</summary>
    public const string LicenseErrors = "licenseErrors";

    public const string Admins = "admins";
    public const string Licensed = "licensed";
    public const string Unlicensed = "unlicensed";

    /// <summary>Views the directory API cannot filter (roles, licences): GET /admin/v1/users with <c>isAdmin</c>/<c>licensed</c> (contract 1.23, B-03).</summary>
    public static readonly IReadOnlyDictionary<string, (bool? IsAdmin, bool? Licensed)> AdminApi = new Dictionary<string, (bool?, bool?)>(StringComparer.Ordinal)
    {
        [Admins] = (true, null),
        [Licensed] = (null, true),
        [Unlicensed] = (null, false),
    };

    public static string? Filter(string view) => view switch
    {
        Active or Admins or Licensed or Unlicensed or Priority or MailboxUnlicensed or LicenseErrors => "accountType ne \"RESOURCE\"",
        Members => "accountType eq \"MEMBER\"",
        Guests => "accountType eq \"GUEST\"",
        Resources => "accountType eq \"RESOURCE\"",
        // Resource kinds (contract 1.19): the admin center keeps shared mailboxes and rooms on separate pages (A-025, A-026).
        SharedMailboxes => "accountType eq \"RESOURCE\" and resourceKind eq \"SHARED_MAILBOX\"",
        Rooms => "accountType eq \"RESOURCE\" and resourceKind ne \"SHARED_MAILBOX\"",
        Blocked => "accountEnabled eq false and accountType ne \"RESOURCE\"",
        _ => null,
    };
}

public sealed record UserRow(
    string Id,
    string DisplayName,
    string UserPrincipalName,
    string? Mail,
    string AccountType,
    string? ResourceKind,
    bool AccountEnabled,
    string Status,
    IReadOnlyList<string> Licenses,
    string? JobTitle,
    string? Department,
    string? Office,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? LastSignInAt,
    string? UsageLocation = null)
{
    public static UserRow From(DirectoryUser u) => new(u.Id, u.DisplayName, u.UserPrincipalName, u.Mail, u.AccountType, u.Resource?.Kind,
        u.AccountEnabled, u.Status, u.Licenses ?? [], u.JobTitle, u.Department, u.Office, u.CreatedAt, u.LastSignInAt, u.UsageLocation);
}

/// <param name="More">There are more people than the list has, and no next page to reach them.</param>
public sealed record UserListDto(SourceDto<IReadOnlyList<UserRow>> Users, string? NextCursor, long? Count, bool More = false);

/// <summary>Whether an action can run now, and if not which request it waits for (shown as "Chờ BlueID (B-xx)").</summary>
public sealed record Capability(bool Available, string? AwaitingRequest);

public sealed record UserCapabilities(
    Capability Create,
    Capability Edit,
    Capability Delete,
    Capability Licenses,
    Capability SetPassword,
    Capability ResetPassword,
    Capability Block,
    Capability Unblock,
    Capability RevokeSessions,
    Capability ResetMfa,
    Capability ChangeUpn,
    Capability Aliases,
    Capability Manager,
    Capability Roles,
    Capability SignIns,
    Capability Seats,
    Capability DeletedUsers,
    Capability Guests,
    Capability ResourceAccounts);

public sealed record ProductProvisioning(string Product, string Name, SourceDto<ProvisioningState> State);

public sealed record LicenseOption(string Sku, string Product, string? ProductName);

public sealed record UserDetailDto(
    DirectoryUser User,
    string? ETag,
    SourceDto<DirectoryUser> Manager,
    SourceDto<IReadOnlyList<DirectoryUser>> DirectReports,
    SourceDto<IReadOnlyList<DirectoryGroup>> Groups,
    SourceDto<IReadOnlyList<LicenseAssignment>> Licenses,
    SourceDto<IReadOnlyList<AdminRoleAssignment>> Roles,
    SourceDto<IReadOnlyList<SignInEntry>> SignIns,
    IReadOnlyList<ProductTab> Products);

/// <summary>A product's tab in the user panel (spec 6.2.4): the card itself is loaded separately (it can be slow).</summary>
public sealed record ProductTab(string Key, string Name, string? AdminCenterUrl);
