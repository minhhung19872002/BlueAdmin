using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations;
using BlueAdmin.Application.Integrations.BlueId;
using MediatR;

namespace BlueAdmin.Application.Features.Settings;

/// <summary>Custom themes (docs/11 M-237): a color and logos for the people of some groups. BlueID keeps them (contract 1.51, B-43), at most five.</summary>
public sealed record GetOrgThemes : IRequest<SourceDto<IReadOnlyList<BrandingTheme>>>;

public sealed class GetOrgThemesHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetOrgThemes, SourceDto<IReadOnlyList<BrandingTheme>>>
{
    public async Task<SourceDto<IReadOnlyList<BrandingTheme>>> Handle(GetOrgThemes request, CancellationToken ct)
    {
        var themes = await blueIdAdmin.ListThemesAsync(ct);
        // A BlueID before contract 1.51 does not have the address.
        return themes.State is SourceState.NotFound or SourceState.Unsupported
            ? SourceDto.Awaiting<IReadOnlyList<BrandingTheme>>(Systems.BlueId, "B-43")
            : SourceDto.From(Systems.BlueId, themes);
    }
}

/// <summary>Adds a theme, or changes the one with <paramref name="Id"/>.</summary>
public sealed record SaveOrgTheme(string? Id, string? Name, string? AccentColor, IReadOnlyList<string>? GroupIds) : IRequest<BrandingTheme>;

public sealed class SaveOrgThemeHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SaveOrgTheme, BrandingTheme>
{
    public const int MaxGroups = 20;

    public async Task<BrandingTheme> Handle(SaveOrgTheme r, CancellationToken ct)
    {
        var name = r.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64) throw AppException.Invalid("theme_name_invalid", "name");
        var color = r.AccentColor?.Trim().ToLowerInvariant() ?? "";
        if (color.Length != 7 || color[0] != '#' || !color.Skip(1).All(char.IsAsciiHexDigit)) throw AppException.Invalid("color_invalid", "accentColor");
        var groups = (r.GroupIds ?? []).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.Ordinal).ToList();
        if (groups.Count is 0 or > MaxGroups) throw AppException.Invalid("theme_groups_invalid", "groupIds");
        return (await blueIdAdmin.SaveThemeAsync(r.Id, name, color, groups, ct)).OrThrow();
    }
}

public sealed record DeleteOrgTheme(string Id) : IRequest<Unit>;

public sealed class DeleteOrgThemeHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<DeleteOrgTheme, Unit>
{
    public async Task<Unit> Handle(DeleteOrgTheme r, CancellationToken ct)
    {
        var name = (await blueIdAdmin.ListThemesAsync(ct)).Value?.FirstOrDefault(x => x.Id == r.Id)?.Name;
        (await blueIdAdmin.DeleteThemeAsync(r.Id, name, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record OrderOrgThemes(IReadOnlyList<string>? Ids) : IRequest<Unit>;

public sealed class OrderOrgThemesHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<OrderOrgThemes, Unit>
{
    public async Task<Unit> Handle(OrderOrgThemes r, CancellationToken ct)
    {
        if (r.Ids is not { Count: > 0 }) throw AppException.Invalid("theme_order_invalid", "ids");
        (await blueIdAdmin.OrderThemesAsync(r.Ids, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>The theme's logo, or the one for dark backgrounds (<paramref name="Kind"/> logo, logo-dark); no image removes it.</summary>
public sealed record SetOrgThemeLogo(string Id, string Kind, string? Base64) : IRequest<Unit>;

public sealed class SetOrgThemeLogoHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetOrgThemeLogo, Unit>
{
    public async Task<Unit> Handle(SetOrgThemeLogo r, CancellationToken ct)
    {
        if (r.Kind is not ("logo" or "logo-dark")) throw AppException.NotFound("image_not_found");
        if (r.Base64 is not null) BrandingImages.Check(r.Base64, r.Kind);
        (await blueIdAdmin.SetThemeLogoAsync(r.Id, r.Kind, r.Base64, ct)).OrThrow();
        return Unit.Value;
    }
}
