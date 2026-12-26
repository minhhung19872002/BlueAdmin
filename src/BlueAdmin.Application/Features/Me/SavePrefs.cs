using BlueAdmin.Application.Abstractions;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Me;

public sealed record SavePrefs(IReadOnlyList<HomeCard>? HomeLayout, IReadOnlyList<string>? PinnedNav, bool? SimplifiedView, string? Locale, string? TimeZone, IReadOnlyList<string>? DismissedActions, bool? NavPinnedOnly = null, IReadOnlyList<string>? FavoriteSetupSteps = null) : IRequest<PrefsDto>, IRetryOnConflict;

public sealed class SavePrefsHandler(ICurrentAdmin admin, IBlueAdminDb db) : IRequestHandler<SavePrefs, PrefsDto>
{
    public static readonly IReadOnlySet<string> Locales = new HashSet<string>(StringComparer.Ordinal) { "en", "vi" };

    public async Task<PrefsDto> Handle(SavePrefs request, CancellationToken ct)
    {
        if (request.Locale is not null && !Locales.Contains(request.Locale)) throw AppException.Invalid("locale_unsupported", "locale");
        if (request.TimeZone is not null && !TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZone, out _)) throw AppException.Invalid("time_zone_invalid", "timeZone");
        var known = GetMeHandler.DefaultHome.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);
        if (request.HomeLayout is not null && request.HomeLayout.Any(c => !known.Contains(c.Key))) throw AppException.Invalid("home_card_unknown", "homeLayout");
        if (request.PinnedNav is { Count: > 20 }) throw AppException.Invalid("too_many_pins", "pinnedNav");
        if (request.FavoriteSetupSteps is { } favs && (favs.Count > 50 || favs.Any(f => string.IsNullOrWhiteSpace(f) || f.Length > 64)))
            throw AppException.Invalid("favorites_invalid", "favoriteSetupSteps");

        var prefs = await db.UserPrefs.FirstOrDefaultAsync(p => p.TenantId == admin.TenantId && p.UserSub == admin.Sub, ct);
        if (prefs is null)
        {
            prefs = new UserPrefs { TenantId = admin.TenantId, UserSub = admin.Sub, CreatedBy = admin.Sub };
            db.UserPrefs.Add(prefs);
        }
        if (request.HomeLayout is not null) prefs.HomeLayout = request.HomeLayout.DistinctBy(c => c.Key).ToList();
        if (request.PinnedNav is not null) prefs.PinnedNav = request.PinnedNav.Distinct(StringComparer.Ordinal).ToList();
        if (request.SimplifiedView is not null) prefs.SimplifiedView = request.SimplifiedView.Value;
        if (request.NavPinnedOnly is not null) prefs.NavPinnedOnly = request.NavPinnedOnly.Value;
        if (request.Locale is not null) prefs.Locale = request.Locale;
        if (request.TimeZone is not null) prefs.TimeZone = request.TimeZone;
        if (request.FavoriteSetupSteps is not null) prefs.FavoriteSetupSteps = request.FavoriteSetupSteps.Distinct(StringComparer.Ordinal).ToList();
        if (request.DismissedActions is not null) prefs.DismissedActions = request.DismissedActions.Distinct(StringComparer.Ordinal).Take(500).ToList();
        await db.SaveChangesAsync(ct);
        return GetMeHandler.ToDto(prefs);
    }
}
