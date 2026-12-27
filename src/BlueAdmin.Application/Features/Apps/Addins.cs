using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Apps;

/// <summary>Add-ins deployed to the organization (admin center Integrated apps › Add-ins, docs/11 M-203, M-204), owned by BlueOffice.</summary>
public sealed record GetAddins : IRequest<SourceDto<AddinList>>;

public sealed class GetAddinsHandler(IOfficeAddins addins, IProductAdmin products) : IRequestHandler<GetAddins, SourceDto<AddinList>>
{
    public async Task<SourceDto<AddinList>> Handle(GetAddins r, CancellationToken ct) =>
        SourceDto.From(Systems.Office, await addins.ListAsync(ct), products.Find(Systems.Office)?.AdminCenterUrl);
}

public sealed record DeployAddin(AddinChange Addin) : IRequest<OfficeAddin>;

/// <summary>The manifest at an address, for the admin to look at before deploying it (docs/11 M-203). Changes nothing.</summary>
public sealed record ReadAddinManifest(string? Url) : IRequest<AddinManifest>;

public sealed record AddinManifest(string Manifest);

public sealed class ReadAddinManifestHandler(IManifestSource source) : IRequestHandler<ReadAddinManifest, AddinManifest>
{
    public async Task<AddinManifest> Handle(ReadAddinManifest r, CancellationToken ct)
    {
        if (!Uri.TryCreate(r.Url?.Trim(), UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps || !address.IsDefaultPort || address.UserInfo.Length > 0)
            throw AppException.Invalid("manifest_url_invalid", "url");
        var text = await source.ReadAsync(address, ct);
        // Only a manifest is passed on, not whatever else the address answers.
        return IsManifest(text) ? new AddinManifest(text) : throw AppException.Invalid("manifest_invalid", "url");
    }

    private static bool IsManifest(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record UpdateAddin(string Id, string? Etag, string? Name, AddinChange Change) : IRequest<OfficeAddin>;

public sealed record RemoveAddin(string Id, string? Name) : IRequest<Unit>;

internal static class AddinRules
{
    public const int MaxPeople = 500;

    /// <summary>The name for the log, from BlueOffice; what the caller sent only when BlueOffice does not say.</summary>
    public static async Task<string?> NameAsync(IOfficeAddins addins, string id, string? sent, CancellationToken ct) =>
        (await addins.ListAsync(ct)).Value?.Items?.FirstOrDefault(a => a.Id == id)?.Name ?? sent;

    public static void Check(AddinAudience? a)
    {
        if (a is null) return;
        if (a.Mode is not ("EVERYONE" or "SPECIFIC")) throw AppException.Invalid("field_invalid", "assignment");
        var count = (a.Users?.Count ?? 0) + (a.Groups?.Count ?? 0);
        if (a.Mode == "SPECIFIC" && count == 0) throw AppException.Invalid("addin_audience_empty", "assignment");
        if (count > MaxPeople) throw AppException.Invalid("addin_audience_too_many", "assignment");
    }
}

public sealed class DeployAddinHandler(IOfficeAddins addins) : IRequestHandler<DeployAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(DeployAddin r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Addin.Manifest)) throw AppException.Invalid("field_required", "manifest");
        if (r.Addin.Assignment is null) throw AppException.Invalid("field_required", "assignment");
        AddinRules.Check(r.Addin.Assignment);
        return (await addins.DeployAsync(r.Addin, ct)).OrThrow();
    }
}

public sealed class UpdateAddinHandler(IOfficeAddins addins) : IRequestHandler<UpdateAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(UpdateAddin r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        if (r.Change is { Manifest: null, Enabled: null, Trusted: null, Assignment: null }) throw AppException.Invalid("no_changes");
        AddinRules.Check(r.Change.Assignment);
        return (await addins.UpdateAsync(r.Id, r.Etag, await AddinRules.NameAsync(addins, r.Id, r.Name, ct), r.Change, ct)).OrThrow();
    }
}

public sealed class RemoveAddinHandler(IOfficeAddins addins) : IRequestHandler<RemoveAddin, Unit>
{
    public async Task<Unit> Handle(RemoveAddin r, CancellationToken ct)
    {
        (await addins.RemoveAsync(r.Id, await AddinRules.NameAsync(addins, r.Id, r.Name, ct), ct)).OrThrow();
        return Unit.Value;
    }
}
