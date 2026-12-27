using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>A shared space of BlueDrive / BlueSite (P-DRIVE-12, contract 1.0). <c>Owners</c> are BlueID subs, the primary owner first.
/// <c>ExternalSharing</c> null = the organisation's level (BlueDrive a93ed96); <c>EffectiveExternalSharing</c> is what applies.
/// <c>DeletedAt</c> is set for a deleted site only (docs/05, 12.1).</summary>
public sealed record DriveSite(
    string Id, string Name, string? Url, IReadOnlyList<string> Owners, long StorageUsedBytes, long? StorageQuotaBytes, string? ExternalSharing,
    DateTimeOffset? CreatedAt, DateTimeOffset? LastActivityAt, string? Etag, string? EffectiveExternalSharing = null,
    DateTimeOffset? DeletedAt = null, string? DeletedBy = null, DateTimeOffset? RestoreUntil = null, string? GroupId = null);

/// <summary>BlueDrive's sites (<c>/blueadmin/v1/sites</c>, P-DRIVE-12). BlueDrive owns them; deletes are soft and can be restored for a while.</summary>
public interface IDriveSites
{
    Task<SourceResult<Page<DriveSite>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct);
    Task<SourceResult<DriveSite>> GetAsync(string id, CancellationToken ct);
    Task<SourceResult<DriveSite>> CreateAsync(string name, IReadOnlyList<string> owners, CancellationToken ct);
    Task<SourceResult<DriveSite>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct);
    Task<SourceResult<bool>> DeleteAsync(string id, string? name, CancellationToken ct);

    /// <summary>Deleted sites that can still be restored (docs/05, 12.1); Unsupported from a BlueDrive that does not have them, never an empty list.</summary>
    Task<SourceResult<Page<DriveSite>>> ListDeletedAsync(string? search, string? cursor, int top, CancellationToken ct);
    Task<SourceResult<DriveSite>> RestoreAsync(string id, string? name, CancellationToken ct);

    /// <summary>Deletes a deleted site for good (P-DRIVE-23); <c>site_on_hold</c> while a retention policy keeps it.</summary>
    Task<SourceResult<bool>> PurgeAsync(string id, string? name, CancellationToken ct);
}
