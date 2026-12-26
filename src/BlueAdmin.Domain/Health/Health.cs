using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Health;

/// <summary>Services shown on the service health page (spec 5, health.incidents.service).</summary>
public static class ServiceKeys
{
    public const string Mail = "MAIL";
    public const string Chat = "CHAT";
    public const string Drive = "DRIVE";
    public const string Office = "OFFICE";
    public const string Site = "SITE";
    public const string Id = "ID";
    public const string Admin = "ADMIN";

    public static readonly IReadOnlyList<string> All = [Id, Mail, Chat, Drive, Office, Site, Admin];

    public static bool IsKnown(string? value) => value is not null && All.Contains(value);
}

public enum IncidentStatus
{
    Investigating,
    ServiceDegraded,
    ServiceInterrupted,
    Restoring,
    Resolved,
    PostIncidentReport,

    /// <summary>Fixed, but some people need longer to get back to normal.</summary>
    ExtendedRecovery,

    /// <summary>Waits for more information from the organizations affected.</summary>
    InvestigationSuspended,
    FalsePositive,
}

/// <summary>Where the cause is; one in the organization's own environment is for its admins to fix.</summary>
public enum IncidentOrigin
{
    Platform,
    Organization,
}

public enum IncidentClassification
{
    Incident,
    Advisory,
}

public enum ComponentStatus
{
    Operational,
    Degraded,
    Interrupted,
}

public sealed class IncidentUpdate
{
    public Guid? Id { get; set; }
    public DateTimeOffset At { get; set; }
    public LocalizedText Text { get; set; } = new();
    public IncidentStatus Status { get; set; }
    public string? Author { get; set; }
}

public sealed class Incident : Entity
{
    public string Service { get; set; } = ServiceKeys.Mail;
    public LocalizedText Title { get; set; } = new();
    public IncidentStatus Status { get; set; }
    public IncidentClassification Classification { get; set; }
    public IncidentOrigin Origin { get; set; }
    public LocalizedText Impact { get; set; } = new();
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset? EndAt { get; set; }

    /// <summary>Tenants affected; null = every tenant.</summary>
    public List<string>? AffectedTenants { get; set; }

    public List<IncidentUpdate> Updates { get; set; } = [];
    public bool AutoDetected { get; set; }

    /// <summary>When an operator schedules it; not visible to tenants before.</summary>
    public DateTimeOffset? PublishAt { get; set; }

    /// <summary>Scheduled, and nobody was emailed yet: the emails go when it becomes visible.</summary>
    public bool NoticePending { get; set; }

    public static bool IsClosed(IncidentStatus status) => status is IncidentStatus.Resolved or IncidentStatus.PostIncidentReport or IncidentStatus.FalsePositive;

    public bool IsOpen => !IsClosed(Status);

    public bool AppliesTo(string tenantId) => AffectedTenants is null || AffectedTenants.Contains(tenantId, StringComparer.Ordinal);
}

public sealed class ProbeResult : Entity
{
    public string Service { get; set; } = ServiceKeys.Mail;
    public string Component { get; set; } = "";
    public DateTimeOffset CheckedAt { get; set; }
    public ComponentStatus Status { get; set; }
    public int? LatencyMs { get; set; }
    public string? Message { get; set; }
}
