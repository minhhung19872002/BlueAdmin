using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Prefs;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Users;

/// <summary>
/// User templates (admin center "User templates", inventory A-018): saved defaults for adding people — domain, licences, usage
/// location and profile fields. A template is BlueAdmin's own setting, not directory data: the person is still created at BlueID.
/// </summary>
public sealed record UserTemplateDto(
    Guid Id, string Name, string? Description, string? Domain, IReadOnlyList<string> Licenses, string? UsageLocation,
    string? JobTitle, string? Department, string? Office, DateTimeOffset? UpdatedAt);

public sealed record UserTemplateInput(
    string Name, string? Description, string? Domain, IReadOnlyList<string>? Licenses, string? UsageLocation,
    string? JobTitle, string? Department, string? Office);

public sealed record GetUserTemplates : IRequest<IReadOnlyList<UserTemplateDto>>;

public sealed record SaveUserTemplate(Guid? Id, UserTemplateInput Input) : IRequest<UserTemplateDto>;

public sealed record DeleteUserTemplate(Guid Id) : IRequest<Unit>;

internal static class UserTemplateMap
{
    public static UserTemplateDto Dto(UserTemplate t) =>
        new(t.Id, t.Name, t.Description, t.Domain, t.Licenses, t.UsageLocation, t.JobTitle, t.Department, t.Office, t.UpdatedAt);
}

public sealed class GetUserTemplatesHandler(IBlueAdminDb db, ICurrentAdmin admin) : IRequestHandler<GetUserTemplates, IReadOnlyList<UserTemplateDto>>
{
    public async Task<IReadOnlyList<UserTemplateDto>> Handle(GetUserTemplates r, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.AsNoTracking().FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        return (prefs?.UserTemplates ?? []).OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).Select(UserTemplateMap.Dto).ToList();
    }
}

public sealed class SaveUserTemplateHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder, IProductAdmin products)
    : IRequestHandler<SaveUserTemplate, UserTemplateDto>
{
    public const int MaxTemplates = 50;

    public async Task<UserTemplateDto> Handle(SaveUserTemplate r, CancellationToken ct)
    {
        var i = r.Input;
        var name = i.Name?.Trim() ?? "";
        if (name.Length is 0 or > 64) throw AppException.Invalid("template_name_invalid", "name");
        if (i.Description is { Length: > 200 }) throw AppException.Invalid("too_long", "description");
        foreach (var (value, field) in new[] { (i.JobTitle, "jobTitle"), (i.Department, "department"), (i.Office, "office") })
        {
            if (value is { Length: > 128 }) throw AppException.Invalid("too_long", field);
        }
        var domain = string.IsNullOrWhiteSpace(i.Domain) ? null : i.Domain.Trim().ToLowerInvariant();
        if (domain is { Length: > 253 }) throw AppException.Invalid("domain_invalid", "domain");
        var location = string.IsNullOrWhiteSpace(i.UsageLocation) ? null : i.UsageLocation.Trim().ToUpperInvariant();
        if (location is not null && (location.Length != 2 || !location.All(char.IsAsciiLetterUpper))) throw AppException.Invalid("location_invalid", "usageLocation");
        var skus = (i.Licenses ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var known = products.Products.SelectMany(p => p.Skus).ToHashSet(StringComparer.Ordinal);
        if (skus.Any(s => !known.Contains(s))) throw AppException.Invalid("sku_unknown", "licenses");

        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        if (prefs is null)
        {
            prefs = new OrgPrefs { TenantId = admin.TenantId, CreatedBy = admin.Sub };
            db.OrgPrefs.Add(prefs);
        }
        var list = prefs.UserTemplates.ToList();
        if (list.Any(t => t.Id != r.Id && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw AppException.Conflict("template_name_taken");
        }
        UserTemplate template;
        if (r.Id is { } id)
        {
            template = list.FirstOrDefault(t => t.Id == id) ?? throw AppException.NotFound("template_not_found");
        }
        else
        {
            if (list.Count >= MaxTemplates) throw AppException.Invalid("too_many_templates", null);
            template = new UserTemplate();
            list.Add(template);
        }
        template.Name = name;
        template.Description = string.IsNullOrWhiteSpace(i.Description) ? null : i.Description.Trim();
        template.Domain = domain;
        template.Licenses = skus;
        template.UsageLocation = location;
        template.JobTitle = Clean(i.JobTitle);
        template.Department = Clean(i.Department);
        template.Office = Clean(i.Office);
        template.UpdatedAt = DateTimeOffset.UtcNow;
        // A new list instance so EF sees the JSON column change.
        prefs.UserTemplates = list;
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync(r.Id is null ? "user.template.create" : "user.template.update", "userTemplate", template.Id.ToString(), name, true,
            details: new Dictionary<string, string> { ["licenses"] = skus.Count.ToString(CultureInfo.InvariantCulture) }, ct: ct);
        return UserTemplateMap.Dto(template);
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

public sealed class DeleteUserTemplateHandler(IBlueAdminDb db, ICurrentAdmin admin, IActionRecorder recorder) : IRequestHandler<DeleteUserTemplate, Unit>
{
    public async Task<Unit> Handle(DeleteUserTemplate r, CancellationToken ct)
    {
        var prefs = await db.OrgPrefs.FirstOrDefaultAsync(o => o.TenantId == admin.TenantId, ct);
        var template = prefs?.UserTemplates.FirstOrDefault(t => t.Id == r.Id) ?? throw AppException.NotFound("template_not_found");
        prefs!.UserTemplates = prefs.UserTemplates.Where(t => t.Id != r.Id).ToList();
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("user.template.delete", "userTemplate", r.Id.ToString(), template.Name, true, ct: ct);
        return Unit.Value;
    }
}
