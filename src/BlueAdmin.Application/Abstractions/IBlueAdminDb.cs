using BlueAdmin.Domain.Audit;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Domain.Support;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Abstractions;

/// <summary>BlueAdmin's own database (spec 5) as the features see it.</summary>
public interface IBlueAdminDb
{
    DbSet<Incident> Incidents { get; }
    DbSet<ProbeResult> ProbeResults { get; }
    DbSet<Post> Posts { get; }
    DbSet<PostRead> PostReads { get; }
    DbSet<DigestPrefs> DigestPrefs { get; }
    DbSet<OrgMessage> OrgMessages { get; }
    DbSet<OrgMessageReceipt> OrgMessageReceipts { get; }
    DbSet<OrgMessageReader> OrgMessageReaders { get; }
    DbSet<SupportRequest> SupportRequests { get; }
    DbSet<SupportMessage> SupportMessages { get; }
    DbSet<SupportAttachmentBlob> SupportAttachmentBlobs { get; }
    DbSet<AdminFeedback> AdminFeedback { get; }
    DbSet<UserPrefs> UserPrefs { get; }
    DbSet<OrgPrefs> OrgPrefs { get; }
    DbSet<BlueAdmin.Domain.Reports.AdoptionSnapshot> AdoptionSnapshots { get; }
    DbSet<PushSubscription> PushSubscriptions { get; }
    DbSet<AdminAction> AdminActions { get; }
    DbSet<BlueAdmin.Domain.Operations.Operation> Operations { get; }

    Task<int> SaveChangesAsync(CancellationToken ct = default);

    /// <summary>Next human number of a support request (database sequence, unique across tenants).</summary>
    Task<long> NextSupportNumberAsync(CancellationToken ct);

    /// <summary>Work only one process may do at a time; null when another one is at it. The lock goes with its connection, so a crash frees it.</summary>
    Task<IAsyncDisposable?> TryLockAsync(string name, CancellationToken ct);

    /// <summary>The same, waiting a few seconds for its turn.</summary>
    async Task<IAsyncDisposable> LockAsync(string name, CancellationToken ct)
    {
        for (var tries = 0; tries < 100; tries++)
        {
            if (await TryLockAsync(name, ct) is { } turn) return turn;
            await Task.Delay(100, ct);
        }
        throw new AppException(503, "temporarily_unavailable");
    }

    /// <summary>
    /// Changes the organization's settings as they are now, one change at a time: settings, lists and entries of a list that others save at the
    /// same moment are all kept. The row is made when there is none. <paramref name="change"/> only touches the row; what it throws saves nothing.
    /// </summary>
    Task<OrgPrefs> ChangeOrgPrefsAsync(string tenantId, string by, Action<OrgPrefs> change, CancellationToken ct);

    /// <summary>Someone else changed or made the same row first.</summary>
    bool IsConflict(Exception ex);

    /// <summary>Drops what is loaded and not saved, to read it again.</summary>
    void Forget();
}

/// <summary>Records an action that does not call another system (BlueAdmin's own data), one row per action (spec principle 3).</summary>
public interface IActionRecorder
{
    Task RecordAsync(string action, string? targetType, string? target, string? targetName, bool success, string? errorCode = null,
        IReadOnlyDictionary<string, string>? details = null, CancellationToken ct = default);
}

/// <summary>Error with a stable code returned by BlueAdmin's API (spec 0.7).</summary>
public sealed class AppException(int status, string code, string? field = null) : Exception(code)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public string? Field { get; } = field;

    public static AppException NotFound(string code) => new(404, code);
    public static AppException Invalid(string code, string? field = null) => new(400, code, field);
    public static AppException Forbidden(string code = "forbidden") => new(403, code);
    public static AppException Conflict(string code) => new(409, code);
}
