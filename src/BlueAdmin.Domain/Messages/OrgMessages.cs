using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Messages;

public enum OrgMessageState
{
    Draft,
    Pending,
    Approved,
    Rejected,
    Cancelled,
}

/// <summary>A group the message is for: the id decides, the name is what the admin saw when choosing it.</summary>
public sealed record OrgMessageGroup(string Id, string Name);

/// <summary>
/// A short message an organization shows its own people inside the Blue products (docs/11 M-273): written and approved here, read by each
/// product's server (docs/05, 2.6). Not to be confused with <see cref="Post"/>, which the platform writes for admins.
/// </summary>
public sealed class OrgMessage : Entity
{
    public LocalizedText Title { get; set; } = new();
    public LocalizedText Body { get; set; } = new();
    public LocalizedText ButtonText { get; set; } = new();
    public string? ButtonUrl { get; set; }

    /// <summary>System keys (MAIL, CHAT, DRIVE, OFFICE).</summary>
    public List<string> Products { get; set; } = [];

    /// <summary>Empty = every member of the organization.</summary>
    public List<OrgMessageGroup> Groups { get; set; } = [];
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }

    /// <summary>Shown before the others.</summary>
    public bool Urgent { get; set; }

    /// <summary>What it is for, to find and compare messages: one of the objectives the page offers.</summary>
    public string Objective { get; set; } = "OTHER";

    /// <summary>Days after which someone who closed it without clicking sees it again; 0 = closed once is closed for good.</summary>
    public int RepeatDays { get; set; }
    public OrgMessageState State { get; set; }
    public string? AuthorName { get; set; }
    public string? DecidedBy { get; set; }
    public string? DecidedByName { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }

    public bool ShowsAt(DateTimeOffset now) => DeletedAt is null && State == OrgMessageState.Approved && StartAt <= now && now < EndAt;
}

/// <summary>What one person did with one message in one product: the first time of each. Admins only ever see how many people.</summary>
public sealed class OrgMessageReceipt : Entity
{
    public Guid MessageId { get; set; }
    public string UserSub { get; set; } = "";
    public string Product { get; set; } = "";
    public DateTimeOffset? ShownAt { get; set; }
    public DateTimeOffset? ClickedAt { get; set; }
    public DateTimeOffset? DismissedAt { get; set; }

    /// <summary>The latest time, for a message that comes back (<see cref="OrgMessage.RepeatDays"/>).</summary>
    public DateTimeOffset? LastDismissedAt { get; set; }
}

/// <summary>When a product last asked for an organization's messages: one that never did does not show them.</summary>
public sealed class OrgMessageReader : Entity
{
    public string Product { get; set; } = "";
    public DateTimeOffset LastReadAt { get; set; }
}
