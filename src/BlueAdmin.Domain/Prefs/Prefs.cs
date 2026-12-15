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
    public DateTimeOffset? UpdatedAt { get; set; }
}

public sealed class ReportPrivacy
{
    /// <summary>Show pseudonyms instead of person and site names in usage reports (spec 6.7).</summary>
    public bool ConcealNames { get; set; } = true;
}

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

    /// <summary>Secret of the pseudonyms; changes the pseudonyms when rotated.</summary>
    public string ConcealSalt { get; set; } = Convert.ToHexString(Guid.NewGuid().ToByteArray());
}
