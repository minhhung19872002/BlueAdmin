using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Support;

public enum SupportSeverity
{
    A,
    B,
    C,
}

public enum SupportStatus
{
    New,
    InProgress,
    WaitingCustomer,
    Resolved,
    Closed,
}

public enum SupportKind
{
    Technical,

    /// <summary>Buy more seats / renewal request (spec 6.5).</summary>
    Commercial,

    /// <summary>A service problem the tenant's admin reports from Service health (A-072, "Report an issue").</summary>
    ServiceIssue,
}

public sealed class SupportContact
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string? Phone { get; set; }
    public string? PreferredLanguage { get; set; }
}

public sealed class SupportAttachment
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string Sha256 { get; set; } = "";
}

public enum NudgeStep
{
    /// <summary>The organization asks support to move on.</summary>
    Nudged,

    /// <summary>Support has seen it.</summary>
    Acknowledged,

    /// <summary>Support answered or finished what was asked.</summary>
    Actioned,
}

/// <summary>One entry of a request's nudge timeline (docs/11 M-188).</summary>
public sealed class SupportNudge
{
    public NudgeStep Step { get; set; }
    public DateTimeOffset At { get; set; }
    public string By { get; set; } = "";
    public string? ByName { get; set; }

    /// <summary>Nudged only: NoUpdate, MoreUrgent, NotSolved or Other.</summary>
    public string? Reason { get; set; }
    public string? Note { get; set; }
}

public sealed class SupportRequest : Entity
{
    /// <summary>Human number, unique: BA-000123.</summary>
    public string Number { get; set; } = "";
    public string Title { get; set; } = "";
    public string Description { get; set; } = "";
    public string Service { get; set; } = "";
    public SupportKind Kind { get; set; }
    public SupportSeverity Severity { get; set; } = SupportSeverity.C;
    public SupportContact Contact { get; set; } = new();
    public SupportStatus Status { get; set; } = SupportStatus.New;
    public string? AssignedTo { get; set; }
    public string? AssignedToName { get; set; }
    public List<SupportAttachment> Attachments { get; set; } = [];
    public string? TenantName { get; set; }

    /// <summary>Oldest first.</summary>
    public List<SupportNudge> Nudges { get; set; } = [];

    /// <summary>Where the nudge stands. Nudging again after support has seen it does not take it back to the start; after it is done, it does.</summary>
    public NudgeStep? NudgeStatus()
    {
        NudgeStep? status = null;
        foreach (var n in Nudges)
            status = n.Step == NudgeStep.Nudged && status == NudgeStep.Acknowledged ? status : n.Step;
        return status;
    }

    public bool NudgeWaits => NudgeStatus() is NudgeStep.Nudged or NudgeStep.Acknowledged;

    /// <summary>Support's step on a nudge that still waits for it; false when there is nothing to answer.</summary>
    public bool AnswerNudge(NudgeStep step, string by, string? byName, DateTimeOffset at)
    {
        if (!NudgeWaits || NudgeStatus() == step) return false;
        Nudges = [.. Nudges, new SupportNudge { Step = step, At = at, By = by, ByName = byName }];
        return true;
    }

    /// <summary>First operator answer due (by severity, spec 7).</summary>
    public DateTimeOffset? ResponseDueAt { get; set; }
    public DateTimeOffset? FirstResponseAt { get; set; }

    /// <summary>Commercial requests: SKU and seats asked.</summary>
    public string? Sku { get; set; }
    public int? Seats { get; set; }

    public static TimeSpan ResponseTarget(SupportSeverity severity) => severity switch
    {
        SupportSeverity.A => TimeSpan.FromHours(1),
        SupportSeverity.B => TimeSpan.FromHours(4),
        _ => TimeSpan.FromHours(8),
    };
}

public enum AuthorSide
{
    Customer,
    Operator,
}

public sealed class SupportMessage : Entity
{
    public Guid RequestId { get; set; }
    public string AuthorSub { get; set; } = "";
    public string? AuthorName { get; set; }
    public AuthorSide AuthorSide { get; set; }
    public string Body { get; set; } = "";
    public List<SupportAttachment> Attachments { get; set; } = [];
}

/// <summary>Attachment bytes (kept in BlueAdmin's own database, max 10 MB each).</summary>
public sealed class SupportAttachmentBlob : Entity
{
    public Guid RequestId { get; set; }
    public byte[] Content { get; set; } = [];
}

/// <summary>"Give feedback" about BlueAdmin itself (docs/11 M-018): read by the platform operators.</summary>
public sealed class AdminFeedback : Entity
{
    /// <summary>1–5, or null when the admin only wrote.</summary>
    public int? Rating { get; set; }

    public string Text { get; set; } = "";

    /// <summary>The page the admin was on (path only).</summary>
    public string? Page { get; set; }

    /// <summary>The admin allowed the operators to contact them; only then are their name and address kept.</summary>
    public bool ContactAllowed { get; set; }

    public string? ContactName { get; set; }
    public string? ContactEmail { get; set; }
}
