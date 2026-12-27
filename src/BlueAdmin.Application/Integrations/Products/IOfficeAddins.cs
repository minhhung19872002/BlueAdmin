using BlueAdmin.Application.Abstractions;

namespace BlueAdmin.Application.Integrations.Products;

public sealed record AddinPerson(string Id, string? DisplayName);

/// <summary>Who sees the add-in and can install it: <c>EVERYONE</c> or <c>SPECIFIC</c> people and groups. It is never installed for them.</summary>
public sealed record AddinAssignment(string Mode, IReadOnlyList<AddinPerson>? Users, IReadOnlyList<AddinPerson>? Groups);

/// <summary>An add-in of the organization at BlueOffice (P-OFFICE-15, admin contract 9.2). <paramref name="Trusted"/> lets it keep its own web origin.</summary>
public sealed record OfficeAddin(
    string Id, string Name, string? Publisher, string? Description, string? Version, IReadOnlyList<string>? Hosts, IReadOnlyList<string>? Permissions,
    IReadOnlyList<string>? AllowedOrigins, bool Trusted, bool Enabled, AddinAssignment? Assignment, DateTimeOffset? UpdatedAt, string? Etag);

public sealed record AddinList(IReadOnlyList<OfficeAddin> Items);

/// <summary>What a write sends about people: ids only.</summary>
public sealed record AddinAudience(string Mode, IReadOnlyList<string>? Users, IReadOnlyList<string>? Groups);

/// <summary>Null = unchanged. <paramref name="Manifest"/> is the text of the manifest file, checked by BlueOffice.</summary>
public sealed record AddinChange(string? Manifest, bool? Enabled, bool? Trusted, AddinAudience? Assignment);

/// <summary>Reads a manifest from a public https address. Throws <c>manifest_url_unreachable</c> or <c>manifest_too_large</c>.</summary>
public interface IManifestSource
{
    Task<string> ReadAsync(Uri address, CancellationToken ct);
}

/// <summary>BlueOffice's add-ins (<c>/blueadmin/v1/addins</c>). BlueOffice owns the data.</summary>
public interface IOfficeAddins
{
    Task<SourceResult<AddinList>> ListAsync(CancellationToken ct);
    Task<SourceResult<OfficeAddin>> DeployAsync(AddinChange addin, CancellationToken ct);
    Task<SourceResult<OfficeAddin>> UpdateAsync(string id, string etag, string? name, AddinChange change, CancellationToken ct);
    Task<SourceResult<bool>> RemoveAsync(string id, string? name, CancellationToken ct);
}
