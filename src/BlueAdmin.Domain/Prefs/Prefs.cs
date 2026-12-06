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

public sealed class ReportPrivacy
{
    /// <summary>Show pseudonyms instead of person and site names in usage reports (spec 6.7).</summary>
    public bool ConcealNames { get; set; } = true;
}

public sealed class OrgPrefs : Entity
{
    public List<LauncherTile> LauncherTiles { get; set; } = [];
    public ReportPrivacy ReportPrivacy { get; set; } = new();

    /// <summary>Secret of the pseudonyms; changes the pseudonyms when rotated.</summary>
    public string ConcealSalt { get; set; } = Convert.ToHexString(Guid.NewGuid().ToByteArray());
}
