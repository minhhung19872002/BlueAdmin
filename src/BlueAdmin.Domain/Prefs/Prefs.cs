using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Prefs;

public sealed class HomeCard
{
    public string Key { get; set; } = "";
    public bool Visible { get; set; } = true;
}

public sealed class UserPrefs : Entity
{
    public string UserSub { get; set; } = "";
    public List<HomeCard> HomeLayout { get; set; } = [];
    public List<string> PinnedNav { get; set; } = [];
    public bool SimplifiedView { get; set; }

    /// <summary>The rail shows only pinned entries ("Show pinned", admin center navigation, A-007).</summary>
    public bool NavPinnedOnly { get; set; }
    public string? Locale { get; set; }
    public string? TimeZone { get; set; }
    public List<string> DismissedActions { get; set; } = [];
    /// <summary>Setup guide steps this admin marked as favorites (A-051).</summary>
    public List<string> FavoriteSetupSteps { get; set; } = [];
}

public sealed class LauncherTile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string Url { get; set; } = "";
    public string? Description { get; set; }
    public string? IconUrl { get; set; }
}

/// <summary>Saved defaults for adding people (admin center "User templates").</summary>
public sealed class UserTemplate
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string? Domain { get; set; }
    public List<string> Licenses { get; set; } = [];
    public string? UsageLocation { get; set; }
    public string? JobTitle { get; set; }
    public string? Department { get; set; }
    public string? Office { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

/// <summary>A saved filter of Active users (admin center "Filter set > New filter", docs/11 M-055, M-057): shared by the organization's admins.</summary>
public sealed class UserFilter
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string View { get; set; } = "active";
    public string? Search { get; set; }
    public string? Domain { get; set; }
    public string? Location { get; set; }
    public string? Department { get; set; }
    public string? JobTitle { get; set; }
    public string? Source { get; set; }
    public string? Role { get; set; }
    public string? Office { get; set; }
    /// <summary>"allowed" or "blocked".</summary>
    public string? SignIn { get; set; }
    /// <summary>The licence the people hold.</summary>
    public string? Sku { get; set; }
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class ReportPrivacy
{
    /// <summary>Show pseudonyms instead of person and site names in usage reports (spec 6.7).</summary>
    public bool ConcealNames { get; set; } = true;

    /// <summary>Work out the adoption score and show its page (docs/11 M-215); off hides it for the whole organization.</summary>
    public bool AdoptionScore { get; set; } = true;
}

/// <summary>
/// Ownerless group policy (docs/11 M-133, like "Microsoft 365 Groups › Ownerless groups" of the Microsoft 365 admin center): how many members
/// of a group without an owner get an email asking them to take it on, and an optional note from the admins.
/// </summary>
public sealed record OwnerlessGroupPolicy
{
    public int MembersToNotify { get; init; } = 2;
    public string? Note { get; init; }
    public DateTimeOffset? LastNotifiedAt { get; init; }
    public int LastGroups { get; init; }

    /// <summary>How many weekly emails go out on their own about a group nobody owns (D25); 0 = only when an admin asks.</summary>
    public int Weeks { get; init; }

    /// <summary>The admin who saved the policy: who members should answer, and the language of the emails.</summary>
    public string? ContactName { get; init; }
    public string? Locale { get; init; }

    /// <summary>Weekly emails sent so far, by group id; a group that got an owner is dropped.</summary>
    public Dictionary<string, OwnerlessReminder> Reminders { get; init; } = [];
}

public sealed record OwnerlessReminder(int Sent, DateTimeOffset LastAt);

/// <summary>Who gets billing emails and when (A-047). BlueAdmin's own setting: the provider and BlueID send none to admins.</summary>
public sealed class BillingNotifications
{
    /// <summary>Addresses that get billing emails (at most 10).</summary>
    public List<string> Recipients { get; set; } = [];

    /// <summary>Remind before a subscription ends (from BlueID's validTo).</summary>
    public bool ExpiryReminders { get; set; } = true;

    /// <summary>How many days before the end the reminder goes out (7, 14 or 30).</summary>
    public int DaysBefore { get; set; } = 30;

    /// <summary>Language of the emails.</summary>
    public string? Locale { get; set; }

    /// <summary>Reminders already sent, as "sku|validTo" (one per subscription period).</summary>
    public List<string> Sent { get; set; } = [];
}

/// <summary>The organization's sender of notification mails and how the last send through BlueMail went.</summary>
public sealed class NotificationSender
{
    public string? Address { get; set; }
    public string? DisplayName { get; set; }
    public DateTimeOffset? LastAttemptAt { get; set; }
    public bool? LastOk { get; set; }

    /// <summary>BlueMail's error code of the last failed send (the mail then went from the platform's address).</summary>
    public string? LastError { get; set; }
}

/// <summary>An office of the organization and the networks it uses (docs/11 M-292), so connection quality can be shown per office.</summary>
public sealed class NetworkLocation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string? City { get; set; }
    public string? Country { get; set; }

    /// <summary>Address ranges in CIDR form (IPv4 or IPv6), such as 10.1.0.0/16.</summary>
    public List<string> Subnets { get; set; } = [];

    /// <summary>Public addresses the office reaches the internet from (CIDR), optional.</summary>
    public List<string> EgressRanges { get; set; } = [];
}

public sealed class OrgPrefs : Entity
{
    /// <summary>Sign admins out of BlueAdmin after this many idle minutes (A-063); null = the platform limit (60).</summary>
    public int? IdleTimeoutMinutes { get; set; }

    public BillingNotifications BillingNotifications { get; set; } = new();

    /// <summary>Address the organization's notification mails come from (A-068, admin contract 9.1); empty = the platform's.</summary>
    public NotificationSender NotificationSender { get; set; } = new();

    public List<LauncherTile> LauncherTiles { get; set; } = [];
    public ReportPrivacy ReportPrivacy { get; set; } = new();
    public List<UserTemplate> UserTemplates { get; set; } = [];
    public List<UserFilter> UserFilters { get; set; } = [];
    public OwnerlessGroupPolicy OwnerlessGroups { get; set; } = new();
    public List<NetworkLocation> NetworkLocations { get; set; } = [];

    /// <summary>The BlueID group whose members are the priority accounts (docs/11 M-074); null until the first one is marked.</summary>
    public string? PriorityGroupId { get; set; }

    /// <summary>Secret of the pseudonyms; changes the pseudonyms when rotated.</summary>
    public string ConcealSalt { get; set; } = Convert.ToHexString(Guid.NewGuid().ToByteArray());
}
