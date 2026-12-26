using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Integrations.Products;

/// <summary>A value with the product's own words for it (contract 3.2).</summary>
public sealed record LabeledValue(string Value, string? Label);

/// <summary>A person or group an add-in is given to.</summary>
public sealed record AddinPrincipal(string Id, string? DisplayName);

/// <param name="Mode">AVAILABLE: people see it and install it themselves. DEPLOYED: it is there without them doing anything.</param>
/// <param name="Scope">EVERYONE or SPECIFIC (then <paramref name="Users"/> and <paramref name="Groups"/>).</param>
public sealed record AddinAssignment(string Mode, string Scope, IReadOnlyList<AddinPrincipal>? Users, IReadOnlyList<AddinPrincipal>? Groups);

/// <summary>An add-in of the organisation at BlueOffice (P-OFFICE-15, admin contract 5.6).</summary>
public sealed record OfficeAddin(
    string Id, string Name, string? Description, string? Publisher, string? Version, IReadOnlyList<LabeledValue>? Apps, IReadOnlyList<LabeledValue>? Permissions,
    IReadOnlyList<string>? Origins, string? Source, string? ManifestUrl, bool Trusted, bool Enabled, AddinAssignment? Assignment, int? Installs,
    DateTimeOffset? CreatedAt, DateTimeOffset? UpdatedAt, string? Etag);

/// <summary>BlueOffice's add-in catalogue (<c>/blueadmin/v1/addins</c>). BlueOffice owns and checks the manifests.</summary>
public interface IOfficeAddins
{
    Task<SourceResult<Page<OfficeAddin>>> ListAsync(string? search, string? cursor, int top, CancellationToken ct);
    Task<SourceResult<OfficeAddin>> GetAsync(string id, CancellationToken ct);

    /// <summary>What deploying would give (<c>dryRun</c>): nothing is kept.</summary>
    Task<SourceResult<OfficeAddin>> CheckAsync(IReadOnlyDictionary<string, JsonElement> source, CancellationToken ct);

    /// <summary>What a new version of an add-in would be, with its permissions (<c>dryRun</c>): nothing is kept.</summary>
    Task<SourceResult<OfficeAddin>> CheckUpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct);

    /// <param name="target">For the audit row: the manifest's id, or its address.</param>
    Task<SourceResult<OfficeAddin>> DeployAsync(IReadOnlyDictionary<string, JsonElement> body, string target, CancellationToken ct);
    Task<SourceResult<OfficeAddin>> UpdateAsync(string id, string etag, IReadOnlyDictionary<string, JsonElement> values, string? name, CancellationToken ct);
    Task<SourceResult<bool>> RemoveAsync(string id, string? name, CancellationToken ct);
}
