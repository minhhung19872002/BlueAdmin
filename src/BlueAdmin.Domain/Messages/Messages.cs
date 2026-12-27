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
    public const string NewFeature = "NEW_FEATURE";
    public const string DeferredFeature = "DEFERRED_FEATURE";

    public static readonly IReadOnlyList<string> All = [MajorUpdate, AdminImpact, UserImpact, DataPrivacy, FeatureUpdate, Retirement, NewFeature, DeferredFeature];
}

/// <summary>"Status for your org" of a change (docs/11 M-282).</summary>
public enum RolloutStatus
{
    Scheduled,
    RollingOut,
    Launched,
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

    /// <summary>When the change starts reaching organizations, and when it has reached all of them; null = the post is not about a rollout.</summary>
    public DateTimeOffset? RolloutStartAt { get; set; }
    public DateTimeOffset? RolloutEndAt { get; set; }

    public RolloutStatus? RolloutAt(DateTimeOffset now) =>
        RolloutStartAt is not { } start ? null
        : now < start ? RolloutStatus.Scheduled
        : RolloutEndAt is { } end && now < end ? RolloutStatus.RollingOut
        : RolloutStatus.Launched;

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

    /// <summary>"This change isn't relevant to my organization", said with a "no".</summary>
    public bool NotRelevant { get; set; }

    /// <summary>What the admin added to the answer; operators read it without the name.</summary>
    public string? FeedbackComment { get; set; }
}

public enum DigestFrequency
{
    None,
    Daily,
    Weekly,
}

/// <summary>An incident email that could not be sent, and since when.</summary>
public sealed record IncidentRetry(Guid IncidentId, DateTimeOffset Since);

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

    /// <summary>Kinds of issue sent in incident emails (<c>Incident</c>, <c>Advisory</c>); empty = both.</summary>
    public List<string> HealthKinds { get; set; } = [];

    /// <summary>Incidents this admin follows (docs/11 M-280): emailed on every update, even with <see cref="IncidentEmails"/> off.</summary>
    public List<Guid> WatchedIncidents { get; set; } = [];

    /// <summary>Incident emails to try again, one per incident: it goes with the incident as it is by then.</summary>
    public List<IncidentRetry> IncidentRetries { get; set; } = [];

    public DateTimeOffset? LastSentAt { get; set; }

    /// <summary>The admin may not read the message center now (roles as BlueID last told, contract 1.85): nothing of it is emailed.</summary>
    public bool MessagesPaused { get; set; }

    /// <summary>The same for service health and its incidents.</summary>
    public bool HealthPaused { get; set; }

    /// <summary>An email of its own for each new post tagged "Major update" or "Data privacy", whatever the digest (docs/11 M-283).</summary>
    public bool MajorUpdateEmails { get; set; }
    public bool DataPrivacyEmails { get; set; }

    /// <summary>When either was turned on: older posts are not sent.</summary>
    public DateTimeOffset? NoticesSince { get; set; }

    /// <summary>Posts of the last days already sent.</summary>
    public List<Guid> NotifiedPosts { get; set; } = [];
}
