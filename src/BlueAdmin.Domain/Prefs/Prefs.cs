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

public sealed class ReportPrivacy
{
    /// <summary>Show pseudonyms instead of person and site names in usage reports (spec 6.7).</summary>
    public bool ConcealNames { get; set; } = true;
}

public sealed class OrgPrefs : Entity
{
    public List<LauncherTile> LauncherTiles { get; set; } = [];
    public ReportPrivacy ReportPrivacy { get; set; } = new();
    public List<UserTemplate> UserTemplates { get; set; } = [];

    /// <summary>Secret of the pseudonyms; changes the pseudonyms when rotated.</summary>
    public string ConcealSalt { get; set; } = Convert.ToHexString(Guid.NewGuid().ToByteArray());
}
