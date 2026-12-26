using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using MediatR;

namespace BlueAdmin.Application.Features.Addins;

/// <summary>
/// Add-ins of the organisation (admin center Integrated apps › Add-ins, docs/11 M-203, M-204): BlueOffice owns the catalogue and checks the
/// manifests (P-OFFICE-15, admin contract 5.6); BlueAdmin deploys, assigns, updates and removes through it.
/// </summary>
public sealed record AddinListDto(SourceDto<IReadOnlyList<OfficeAddin>> Addins, string? NextCursor);

public sealed record ListAddins(string? Search, string? Cursor, int Top = 100) : IRequest<AddinListDto>;

public sealed record GetAddin(string Id) : IRequest<OfficeAddin>;

/// <summary>Who gets an add-in: ids only; BlueOffice answers with names.</summary>
public sealed record AssignmentInput(string? Mode, string? Scope, IReadOnlyList<string>? Users, IReadOnlyList<string>? Groups);

public sealed record CheckAddin(JsonElement? Manifest, string? ManifestUrl) : IRequest<OfficeAddin>;

public sealed record DeployAddin(JsonElement? Manifest, string? ManifestUrl, bool Trusted, AssignmentInput? Assignment) : IRequest<OfficeAddin>;

public sealed record UpdateAddin(string Id, string? Etag, JsonElement? Manifest, string? ManifestUrl, bool? Enabled, bool? Trusted, AssignmentInput? Assignment, bool CheckOnly = false) : IRequest<OfficeAddin>;

public sealed record RemoveAddin(string Id) : IRequest<Unit>;

internal static class AddinInput
{
    /// <summary>Contract 5.6: characters of a manifest, people and groups of one assignment.</summary>
    public const int MaxManifestChars = 65_536;
    public const int MaxAssigned = 500;

    /// <summary>The manifest itself or its address, never both. BlueOffice checks what is in it.</summary>
    public static Dictionary<string, JsonElement> Source(JsonElement? manifest, string? url, bool required)
    {
        var body = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var file = manifest is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } m ? m : (JsonElement?)null;
        if (file is not null && url is not null) throw AppException.Invalid("addin_one_source", "manifestUrl");
        if (file is { } f)
        {
            if (f.ValueKind != JsonValueKind.Object) throw AppException.Invalid("manifest_invalid", "manifest");
            if (f.GetRawText().Length > MaxManifestChars) throw AppException.Invalid("manifest_too_large", "manifest");
            body["manifest"] = f;
        }
        else if (url is not null)
        {
            var address = url.Trim();
            if (address.Length > 2000 || !Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != Uri.UriSchemeHttps || u.UserInfo.Length > 0) throw AppException.Invalid("manifest_url_invalid", "manifestUrl");
            body["manifestUrl"] = JsonSerializer.SerializeToElement(address);
        }
        else if (required) throw AppException.Invalid("field_required", "manifest");
        return body;
    }

    public static JsonElement Assignment(AssignmentInput a)
    {
        if (a.Mode is not ("AVAILABLE" or "DEPLOYED")) throw AppException.Invalid("field_invalid", "assignment.mode");
        if (a.Scope is not ("EVERYONE" or "SPECIFIC")) throw AppException.Invalid("field_invalid", "assignment.scope");
        var specific = a.Scope == "SPECIFIC";
        var users = specific ? Ids(a.Users, "assignment.users") : [];
        var groups = specific ? Ids(a.Groups, "assignment.groups") : [];
        if (specific && users.Count + groups.Count == 0) throw AppException.Invalid("addin_nobody_assigned", "assignment.users");
        if (users.Count + groups.Count > MaxAssigned) throw AppException.Invalid("addin_too_many_assigned", "assignment.users");
        return JsonSerializer.SerializeToElement(new { mode = a.Mode, scope = a.Scope, users, groups });
    }

    private static List<string> Ids(IReadOnlyList<string>? ids, string field)
    {
        if (ids?.Any(string.IsNullOrWhiteSpace) == true) throw AppException.Invalid("field_invalid", field);
        return (ids ?? []).Distinct(StringComparer.Ordinal).ToList();
    }
}

public sealed class ListAddinsHandler(IOfficeAddins addins, IProductAdmin products) : IRequestHandler<ListAddins, AddinListDto>
{
    public async Task<AddinListDto> Handle(ListAddins r, CancellationToken ct)
    {
        if (r.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        var result = await addins.ListAsync(r.Search, r.Cursor, r.Top, ct);
        return new AddinListDto(SourceDto.From(Systems.Office, result.Map<IReadOnlyList<OfficeAddin>>(p => p.Items), products.Find(Systems.Office)?.AdminCenterUrl), result.Value?.NextCursor);
    }
}

public sealed class GetAddinHandler(IOfficeAddins addins) : IRequestHandler<GetAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(GetAddin r, CancellationToken ct) => (await addins.GetAsync(r.Id, ct)).OrThrow();
}

public sealed class CheckAddinHandler(IOfficeAddins addins) : IRequestHandler<CheckAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(CheckAddin r, CancellationToken ct) => (await addins.CheckAsync(AddinInput.Source(r.Manifest, r.ManifestUrl, true), ct)).OrThrow();
}

public sealed class DeployAddinHandler(IOfficeAddins addins) : IRequestHandler<DeployAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(DeployAddin r, CancellationToken ct)
    {
        var body = AddinInput.Source(r.Manifest, r.ManifestUrl, true);
        var target = r.ManifestUrl?.Trim() ?? (body["manifest"].TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString()! : "");
        body["trusted"] = JsonSerializer.SerializeToElement(r.Trusted);
        body["assignment"] = AddinInput.Assignment(r.Assignment ?? throw AppException.Invalid("field_required", "assignment"));
        return (await addins.DeployAsync(body, target, ct)).OrThrow();
    }
}

public sealed class UpdateAddinHandler(IOfficeAddins addins) : IRequestHandler<UpdateAddin, OfficeAddin>
{
    public async Task<OfficeAddin> Handle(UpdateAddin r, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(r.Etag)) throw new AppException(412, "if_match_required");
        var body = AddinInput.Source(r.Manifest, r.ManifestUrl, false);
        if (r.Enabled is { } on) body["enabled"] = JsonSerializer.SerializeToElement(on);
        if (r.Trusted is { } trusted) body["trusted"] = JsonSerializer.SerializeToElement(trusted);
        if (r.Assignment is { } a) body["assignment"] = AddinInput.Assignment(a);
        if (body.Count == 0) throw AppException.Invalid("no_changes");
        var current = (await addins.GetAsync(r.Id, ct)).OrThrow();
        return (r.CheckOnly ? await addins.CheckUpdateAsync(r.Id, r.Etag, body, current.Name, ct) : await addins.UpdateAsync(r.Id, r.Etag, body, current.Name, ct)).OrThrow();
    }
}

public sealed class RemoveAddinHandler(IOfficeAddins addins) : IRequestHandler<RemoveAddin, Unit>
{
    public async Task<Unit> Handle(RemoveAddin r, CancellationToken ct)
    {
        // The name is read first so the audit row says what it was.
        var current = (await addins.GetAsync(r.Id, ct)).OrThrow();
        (await addins.RemoveAsync(r.Id, current.Name, ct)).OrThrow();
        return Unit.Value;
    }
}
