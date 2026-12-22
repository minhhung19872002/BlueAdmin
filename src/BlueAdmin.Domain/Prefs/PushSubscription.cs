using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Prefs;

/// <summary>One browser of an admin that asked for the bell's notifications (docs/11 M-021): where its push service listens and its keys (RFC 8291).</summary>
public sealed class PushSubscription : Entity
{
    public string UserSub { get; set; } = "";
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";

    /// <summary>The server key the browser subscribed with; another key (the client key was replaced) makes the subscription useless.</summary>
    public string ServerKey { get; set; } = "";
    public string? Locale { get; set; }

    /// <summary>The admin may read the message center (as of their last visit): new posts are sent too.</summary>
    public bool Posts { get; set; }

    /// <summary>Last time the admin opened BlueAdmin; a subscription nobody comes back to ends.</summary>
    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>What happened up to here was already looked at.</summary>
    public DateTimeOffset CheckedAt { get; set; }
}
