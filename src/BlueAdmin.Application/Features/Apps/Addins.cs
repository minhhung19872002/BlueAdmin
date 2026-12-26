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

public sealed record UpdateAddin(string Id, string? Etag, string? Name, AddinChange Change) : IRequest<OfficeAddin>;

public sealed record RemoveAddin(string Id, string? Name) : IRequest<Unit>;

internal static class AddinRules
{
    public const int MaxPeople = 500;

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
        return (await addins.UpdateAsync(r.Id, r.Etag, r.Name, r.Change, ct)).OrThrow();
    }
}

public sealed class RemoveAddinHandler(IOfficeAddins addins) : IRequestHandler<RemoveAddin, Unit>
{
    public async Task<Unit> Handle(RemoveAddin r, CancellationToken ct)
    {
        (await addins.RemoveAsync(r.Id, r.Name, ct)).OrThrow();
        return Unit.Value;
    }
}
