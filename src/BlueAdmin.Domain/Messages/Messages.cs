using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Messages;

public enum PostCategory
{
    PlanForChange,
    StayInformed,
    PreventOrFix,
}

public static class PostTags
{
    public const string MajorUpdate = "MAJOR_UPDATE";
    public const string AdminImpact = "ADMIN_IMPACT";
    public const string UserImpact = "USER_IMPACT";
    public const string DataPrivacy = "DATA_PRIVACY";
    public const string FeatureUpdate = "FEATURE_UPDATE";
    public const string Retirement = "RETIREMENT";

    public static readonly IReadOnlyList<string> All = [MajorUpdate, AdminImpact, UserImpact, DataPrivacy, FeatureUpdate, Retirement];
}

public sealed class Post : Entity
{
    public LocalizedText Title { get; set; } = new();
    public LocalizedText Body { get; set; } = new();
    public PostCategory Category { get; set; }
    public List<string> Services { get; set; } = [];
    public List<string> Tags { get; set; } = [];
    public DateTimeOffset? ActBy { get; set; }
    public DateTimeOffset PublishedAt { get; set; }

    /// <summary>Tenants that see it; null = every tenant.</summary>
    public List<string>? Audience { get; set; }

    public bool VisibleTo(string tenantId, DateTimeOffset now) =>
        DeletedAt is null && PublishedAt <= now && (Audience is null || Audience.Contains(tenantId, StringComparer.Ordinal));
}

public sealed class PostRead : Entity
{
    public Guid PostId { get; set; }
    public string UserSub { get; set; } = "";
    public DateTimeOffset? ReadAt { get; set; }
    public bool Archived { get; set; }
    public bool Favorite { get; set; }

    /// <summary>"Was this helpful?" (docs/11 M-285): null = not answered. Operators see the totals per post.</summary>
    public bool? Helpful { get; set; }
}

public enum DigestFrequency
{
    None,
    Daily,
    Weekly,
}

public sealed class DigestPrefs : Entity
{
    public string UserSub { get; set; } = "";
    public DigestFrequency Frequency { get; set; }
    public List<string> Services { get; set; } = [];
    public List<string> ExtraEmails { get; set; } = [];

    /// <summary>Address the digest goes to (the admin's own mail, from the session).</summary>
    public string? Email { get; set; }
    public string? Locale { get; set; }
    public string? TimeZone { get; set; }

    /// <summary>Also send an email when an incident affecting the tenant opens or changes (spec 6.8).</summary>
    public bool IncidentEmails { get; set; }

    /// <summary>Services shown on Service health and sent in incident emails (docs/11 M-279); empty = all.</summary>
    public List<string> HealthServices { get; set; } = [];

    /// <summary>Incidents this admin follows (docs/11 M-280): emailed on every update, even with <see cref="IncidentEmails"/> off.</summary>
    public List<Guid> WatchedIncidents { get; set; } = [];

    public DateTimeOffset? LastSentAt { get; set; }
}
