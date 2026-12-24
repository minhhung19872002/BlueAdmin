using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Users;

/// <summary>
/// Saved filters of Active users (admin center "Filter set > New filter", edit and delete a custom view; docs/11 M-055, M-057):
/// a view with search and filters, kept by BlueAdmin for the organization's admins. Running one still lists people from BlueID.
/// </summary>
public sealed record UserFilterDto(
    Guid Id, string Name, string View, string? Search, string? Domain, string? Location, string? Department, string? JobTitle, string? Source, string? Role,
    string? Office, string? SignIn, string? Sku, DateTimeOffset? UpdatedAt);

public sealed record UserFilterInput(
    string Name, string? View, string? Search, string? Domain, string? Location, string? Department, string? JobTitle, string? Source, string? Role,
    string? Office = null, string? SignIn = null, string? Sku = null);

public sealed record GetUserFilters : IRequest<IReadOnlyList<UserFilterDto>>;

public sealed record SaveUserFilter(Guid? Id, UserFilterInput Input) : IRequest<UserFilterDto>;

public sealed record DeleteUserFilter(Guid Id) : IRequest<Unit>;

internal static class UserFilterMap
{
    public static UserFilterDto Dto(UserFilter f) =>
        new(f.Id, f.Name, f.View, f.Search, f.Domain, f.Location, f.Department, f.JobTitle, f.Source, f.Role, f.Office, f.SignIn, f.Sku, f.UpdatedAt);
}

public sealed class GetUserFiltersHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetUserFilters, IReadOnlyList<UserFilterDto>>
{
    public async Task<IReadOnlyList<UserFilterDto>> Handle(GetUserFilters r, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        return (prefs?.UserFilters ?? []).OrderBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).Select(UserFilterMap.Dto).ToList();
    }
}

public sealed class SaveUserFilterHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, UserPages pages) : IRequestHandler<SaveUserFilter, UserFilterDto>
{
    public const int MaxFilters = 50;

    public async Task<UserFilterDto> Handle(SaveUserFilter r, CancellationToken ct)
    {
        var i = r.Input;
        var name = i.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64) throw AppException.Invalid("filter_name_invalid", "name");
        var view = string.IsNullOrWhiteSpace(i.View) ? UserViews.Active : i.View.Trim();
        if (i.Search is { Length: > 200 }) throw AppException.Invalid("search_too_long", "search");
        // The same checks as running it: a saved filter that BlueID would refuse is refused now.
        ListUsers.BuildFilter(view, i.Search, i.Domain, i.Location, i.Department, i.JobTitle, Clean(i.Source), i.Office, Clean(i.SignIn));
        if (Clean(i.Sku) is { } sku) pages.CheckSku(sku);
        var role = Clean(i.Role);
        if (role is not null)
        {
            if (view != UserViews.Admins) throw AppException.Invalid("role_needs_admins_view", "role");
            if (role.Length > 64 || !role.All(c => char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || c == '_')) throw AppException.Invalid("role_invalid", "role");
        }

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        var list = prefs.UserFilters.ToList();
        if (list.Any(f => f.Id != r.Id && string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase))) throw AppException.Conflict("filter_name_taken");
        UserFilter filter;
        if (r.Id is { } id)
        {
            filter = list.FirstOrDefault(f => f.Id == id) ?? throw AppException.NotFound("filter_not_found");
        }
        else
        {
            if (list.Count >= MaxFilters) throw AppException.Invalid("too_many_filters", null);
            filter = new UserFilter();
            list.Add(filter);
        }
        filter.Name = name;
        filter.View = view;
        filter.Search = Clean(i.Search);
        filter.Domain = Clean(i.Domain)?.ToLowerInvariant();
        filter.Location = Clean(i.Location)?.ToUpperInvariant();
        filter.Department = Clean(i.Department);
        filter.JobTitle = Clean(i.JobTitle);
        filter.Source = Clean(i.Source);
        filter.Role = role;
        filter.Office = Clean(i.Office);
        filter.SignIn = Clean(i.SignIn);
        filter.Sku = Clean(i.Sku);
        filter.UpdatedAt = DateTimeOffset.UtcNow;
        // A new list instance so EF sees the JSON column change.
        prefs.UserFilters = list;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Id is null ? "user.filter.create" : "user.filter.update", "userFilter", filter.Id.ToString(), name, true,
            details: new Dictionary<string, string> { ["view"] = view }, ct: ct);
        return UserFilterMap.Dto(filter);
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

public sealed class DeleteUserFilterHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder) : IRequestHandler<DeleteUserFilter, Unit>
{
    public async Task<Unit> Handle(DeleteUserFilter r, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        var filter = prefs?.UserFilters.FirstOrDefault(f => f.Id == r.Id) ?? throw AppException.NotFound("filter_not_found");
        prefs!.UserFilters = prefs.UserFilters.Where(f => f.Id != r.Id).ToList();
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("user.filter.delete", "userFilter", r.Id.ToString(), filter.Name, true, ct: ct);
        return Unit.Value;
    }
}
