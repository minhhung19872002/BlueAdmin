using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Operations;

public enum OperationState
{
    Queued,
    Running,
    Succeeded,
    PartiallySucceeded,
    Failed,

    /// <summary>The process stopped while running; items not done stay <c>Pending</c>.</summary>
    Interrupted,
}

/// <summary>One item of a background operation (a user of a bulk action, a CSV row).</summary>
public sealed class OperationItem
{
    public string Key { get; set; } = "";
    public string? Label { get; set; }

    /// <summary>Pending | Succeeded | Failed | Skipped.</summary>
    public string State { get; set; } = "Pending";
    public string? Code { get; set; }
    public string? Request { get; set; }
    public string? ResultId { get; set; }

    /// <summary>The rejected parameter a product named for this step, as "&lt;step&gt;.&lt;parameter&gt;".</summary>
    public string? Field { get; set; }

    /// <summary>The product's own sentence for a skipped or failed step, already in the admin's language (admin contract 6).</summary>
    public string? Message { get; set; }
}

/// <summary>A background operation started by an admin (bulk actions, CSV import, offboarding): progress and per-item results.</summary>
public sealed class Operation : Entity
{
    public string Kind { get; set; } = "";
    public OperationState State { get; set; } = OperationState.Queued;
    public string StartedBy { get; set; } = "";
    public string? StartedByName { get; set; }
    public int Total { get; set; }
    public int Done { get; set; }
    public int Failed { get; set; }
    public List<OperationItem> Items { get; set; } = [];
    public Dictionary<string, string> Parameters { get; set; } = [];
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>What was asked (items and parameters): the same action sent twice has the same one.</summary>
    public string? Fingerprint { get; set; }

    /// <summary>Unique in the organization among the operations that wait or run.</summary>
    public string? RunningKey { get; set; }

    /// <summary>Last sign of the process that runs it; without one for a while, the process is gone.</summary>
    public DateTimeOffset? HeartbeatAt { get; set; }
}
