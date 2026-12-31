using System.Text.Json;
using System.Text.RegularExpressions;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Health;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Roles;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Users;

// ---------- capabilities ----------

public sealed record GetUserCapabilities : IRequest<UserCapabilities>;

public sealed class GetUserCapabilitiesHandler(ICurrentAdmin admin, IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetUserCapabilities, UserCapabilities>
{
    public Task<UserCapabilities> Handle(GetUserCapabilities request, CancellationToken ct) => Task.FromResult(For(admin, blueIdAdmin.AdminApiEnabled));

    /// <summary>What the admin can do on users now; actions BlueID has not opened name the request they wait for.</summary>
    public static UserCapabilities For(ICurrentAdmin admin, bool adminApi)
    {
        // Unit: also for a role over some organizational units only (docs/11 M-146); BlueID refuses people outside them.
        Capability Unit(Permission p) => new(admin.HasInUnit(p), null);
        Capability UnitAdminApi(Permission p) => adminApi ? new(admin.HasInUnit(p), null) : new(false, "B-02");
        Capability Yes(Permission p) => new(admin.Has(p), null);
        Capability AdminApi(Permission p) => adminApi ? new(admin.Has(p), null) : new(false, "B-02");
        return new UserCapabilities(
            // Tenant-wide through /directory/v1, inside a unit through /admin/v1 (contract 1.43, B-35).
            Create: admin.Has(Permission.UsersWrite) ? Yes(Permission.UsersWrite) : UnitAdminApi(Permission.UsersWrite),
            Edit: Unit(Permission.UsersWrite),
            Delete: Unit(Permission.UsersWrite),
            Licenses: Yes(Permission.LicensesWrite),
            SetPassword: AdminApi(Permission.UsersWrite),
            ResetPassword: UnitAdminApi(Permission.UsersResetPassword),
            Block: UnitAdminApi(Permission.UsersWrite),
            Unblock: UnitAdminApi(Permission.UsersWrite),
            RevokeSessions: UnitAdminApi(Permission.UsersResetPassword),
            ResetMfa: UnitAdminApi(Permission.UsersResetPassword),
            ChangeUpn: UnitAdminApi(Permission.UsersWrite),
            Aliases: UnitAdminApi(Permission.UsersWrite),
            Manager: Yes(Permission.UsersWrite),
            Roles: AdminApi(Permission.RolesWrite),
            SignIns: AdminApi(Permission.UsersRead),
            Seats: AdminApi(Permission.UsersRead),
            DeletedUsers: AdminApi(Permission.UsersDelete),
            Guests: AdminApi(Permission.GuestsWrite),
            ResourceAccounts: AdminApi(Permission.ResourcesWrite));
    }
}

// ---------- detail ----------

public sealed record GetUser(string Id) : IRequest<UserDetailDto>;

public sealed class GetUserHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<GetUser, UserDetailDto>
{
    public async Task<UserDetailDto> Handle(GetUser r, CancellationToken ct)
    {
        var user = await directory.GetUserAsync(r.Id, ct);
        if (user.State == SourceState.NotFound) throw AppException.NotFound("user_not_found");
        var u = user.OrThrow();

        // Independent sources in parallel; each keeps its own state (one failing source does not fail the panel).
        var manager = u.ManagerId is null ? Task.FromResult<SourceResult<DirectoryUser>?>(null) : WrapAsync(directory.GetManagerAsync(u.Id, ct));
        var reports = directory.DirectReportsAsync(u.Id, ct);
        var groups = directory.MemberOfAsync(u.Id, ct);
        var licenses = directory.UserLicensesAsync(u.Id, ct);
        // Roles, sign-ins and product settings are tenant-wide matters: not for a role over some units (docs/11 M-146).
        var wide = admin.Has(Permission.UsersRead);
        var roles = wide ? blueIdAdmin.ListAdminRoleAssignmentsAsync(ct) : Task.FromResult(SourceResult<IReadOnlyList<AdminRoleAssignment>>.Fail(SourceState.Forbidden));
        var signIns = wide ? blueIdAdmin.ListSignInsAsync(u.Id, null, null, null, 20, ct) : Task.FromResult(SourceResult<IReadOnlyList<SignInEntry>>.Fail(SourceState.Forbidden));
        await Task.WhenAll(manager, reports, groups, licenses, roles, signIns);

        var managerDto = manager.Result is { } m
            ? SourceDto.From(Systems.BlueId, m)
            : new SourceDto<DirectoryUser>(Systems.BlueId, nameof(SourceState.Ok), null, null, null, null, null);

        return new UserDetailDto(
            u,
            user.ETag,
            managerDto,
            SourceDto.From(Systems.BlueId, reports.Result.Map<IReadOnlyList<DirectoryUser>>(p => p.Items)),
            SourceDto.From(Systems.BlueId, groups.Result.Map<IReadOnlyList<DirectoryGroup>>(p => p.Items)),
            SourceDto.From(Systems.BlueId, licenses.Result.Map<IReadOnlyList<LicenseAssignment>>(p => p.Items)),
            SourceDto.From(Systems.BlueId, roles.Result.Map<IReadOnlyList<AdminRoleAssignment>>(l => l.Where(a => a.UserId == u.Id).ToList())),
            SourceDto.From(Systems.BlueId, signIns.Result),
            u.IsResource || !wide ? [] : products.OpenTo(admin).Select(p => new ProductTab(p.Key, p.Name, p.AdminCenterUrl)).ToList());
    }

    private static async Task<SourceResult<DirectoryUser>?> WrapAsync(Task<SourceResult<DirectoryUser>> t) => await t;
}

// ---------- create (wizard, spec 6.2.2) ----------

/// <summary>First password: BlueID makes one (<c>auto</c>) or the admin types it (<c>manual</c>). BlueID does not mail passwords (D56).</summary>
public sealed record NewUserPassword(string Mode, string? Value, bool ForceChange);

public sealed record CreateUser(
    string UserNameLocalPart,
    string Domain,
    string DisplayName,
    string? GivenName,
    string? FamilyName,
    string? JobTitle,
    string? Department,
    string? Office,
    string? MobilePhone,
    string? ManagerId,
    string? OrgUnitId,
    string? UsageLocation,
    IReadOnlyList<string>? Licenses,
    NewUserPassword? Password,
    // Tenant-wide BlueID admin roles (docs/11 M-061); checked before the account is made.
    IReadOnlyList<string>? Roles = null,
    // Apps turned off, by license (docs/11 M-060, contract 1.54).
    IReadOnlyDictionary<string, IReadOnlyList<string>>? DisabledPlans = null) : IRequest<CreateUserResult>;

public sealed record StepResult(string Step, string State, string? Code, string? Request);

/// <summary><c>Password</c> is BlueID's generated one, in this answer only (shown once, kept nowhere).</summary>
public sealed record CreateUserResult(DirectoryUser User, IReadOnlyList<StepResult> Steps, IReadOnlyList<string> ProvisioningProducts, string? Password = null);

public sealed partial class CreateUserHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, IProductAdmin products, ICurrentAdmin admin, IClock clock, IAppSettings settings)
    : IRequestHandler<CreateUser, CreateUserResult>
{
    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9._%+'-]{0,62}[A-Za-z0-9])?$")]
    private static partial Regex LocalPart();

    public static void Validate(CreateUser r)
    {
        if (string.IsNullOrWhiteSpace(r.DisplayName) || r.DisplayName.Length > 256) throw AppException.Invalid("display_name_invalid", "displayName");
        if (string.IsNullOrWhiteSpace(r.UserNameLocalPart) || !LocalPart().IsMatch(r.UserNameLocalPart) || r.UserNameLocalPart.Contains("..", StringComparison.Ordinal))
        {
            throw AppException.Invalid("user_name_invalid", "userNameLocalPart");
        }
        if (string.IsNullOrWhiteSpace(r.Domain)) throw AppException.Invalid("domain_required", "domain");
        foreach (var (field, value) in new[] { ("givenName", r.GivenName), ("familyName", r.FamilyName), ("jobTitle", r.JobTitle), ("department", r.Department), ("office", r.Office) })
        {
            if (value is { Length: > 128 }) throw AppException.Invalid("too_long", field);
        }
        if (!ProfileRest.ValidLocation(ProfileRest.Location(r.UsageLocation))) throw AppException.Invalid("location_invalid", "usageLocation");
        if (r.Password is { Mode: not ("auto" or "manual") }) throw AppException.Invalid("password_mode_invalid", "password.mode");
        if (r.Password is { Mode: "manual" } p && (string.IsNullOrEmpty(p.Value) || p.Value.Length > 256)) throw AppException.Invalid("password_invalid", "password.value");
    }

    public static bool ValidLocalPart(string? v) => !string.IsNullOrWhiteSpace(v) && LocalPart().IsMatch(v) && !v.Contains("..", StringComparison.Ordinal);

    public async Task<CreateUserResult> Handle(CreateUser r, CancellationToken ct)
    {
        Validate(r);
        var inUnit = !admin.Has(Permission.UsersWrite);
        if (inUnit)
        {
            // An admin of some units: only there, and without what is decided for the whole organization.
            if (string.IsNullOrWhiteSpace(r.OrgUnitId) || !UnitRules.MayCreateIn(admin, r.OrgUnitId.Trim())) throw new AppException(403, "org_unit_outside_scope", "orgUnitId");
            if (r.Licenses is { Count: > 0 } || r.Roles is { Count: > 0 } || !string.IsNullOrWhiteSpace(r.ManagerId)) throw AppException.Forbidden();
        }
        var domains = (await directory.ListDomainsAsync(ct)).OrThrow();
        var domain = domains.Items.FirstOrDefault(d => string.Equals(d.Name, r.Domain.Trim(), StringComparison.OrdinalIgnoreCase));
        if (domain is null || !domain.Verified) throw AppException.Invalid("domain_not_verified", "domain");

        var knownSkus = products.Products.SelectMany(p => p.Skus).ToHashSet(StringComparer.Ordinal);
        var skus = (r.Licenses ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (skus.FirstOrDefault(s => !knownSkus.Contains(s)) is { } unknown) throw AppException.Invalid("license_sku_unknown", "licenses");

        // Everything that can refuse a role is asked first: once the account exists its password is shown only once, in this answer.
        var roles = (r.Roles ?? []).Distinct(StringComparer.Ordinal).ToList();
        if (roles.Count > 0)
        {
            if (!admin.Has(Permission.RolesWrite) || (roles.Any(RoleRules.Privileged.Contains) && !admin.Has(Permission.RolesWriteGlobal))) throw new AppException(403, "forbidden");
            ProductAccess.RequireRecentSignIn(admin, clock, settings);
            var known = (await blueIdAdmin.ListAdminRolesAsync(ct)).OrThrow().Where(d => d.Source == "blueid").Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
            if (roles.Any(x => !known.Contains(x))) throw AppException.Invalid("role_unknown", "roles");
        }

        // The first password goes with the account, so a refused one leaves nobody half made. A generated one is shown once, in this answer.
        // In a unit BlueID wants one always (/admin/v1): without a choice it is random and told to nobody.
        var generated = r.Password is { Mode: "auto" } ? RandomPassword() : null;
        var account = new CreateDirectoryUser
        {
            UserPrincipalName = r.UserNameLocalPart.Trim() + "@" + domain.Name,
            DisplayName = r.DisplayName.Trim(),
            GivenName = Clean(r.GivenName),
            FamilyName = Clean(r.FamilyName),
            JobTitle = Clean(r.JobTitle),
            Department = Clean(r.Department),
            Office = Clean(r.Office),
            MobilePhone = Clean(r.MobilePhone),
            UsageLocation = ProfileRest.Location(r.UsageLocation),
            OrgUnitId = inUnit ? Clean(r.OrgUnitId) : null,
            Password = generated ?? r.Password?.Value ?? (inUnit ? RandomPassword() : null),
            MustChangePassword = r.Password?.ForceChange,
        };
        var created = (await directory.CreateUserAsync(account, ct)).OrThrow();

        var steps = new List<StepResult> { new("account", "Ok", null, null) };
        void Step<T>(string name, SourceResult<T> r) => steps.Add(new(name, r.State.ToString(), r.ErrorCode, r.State == SourceState.AwaitingBlueId ? r.Reason : null));
        if (await ProfileRest.FillAsync(directory, created, r.Office, r.MobilePhone, r.UsageLocation, ct) is { } filled) Step("profile", filled);
        if (Clean(r.ManagerId) is { } manager) Step("manager", await blueIdAdmin.SetManagerAsync(created.Id, manager, created.DisplayName, ct));
        if (!inUnit && Clean(r.OrgUnitId) is { } unit) Step("orgUnit", await blueIdAdmin.SetUserOrgUnitAsync(created.Id, unit, created.DisplayName, ct));
        steps.Add(new("password", r.Password is null ? "Skipped" : "Ok", null, null));
        foreach (var sku in skus)
        {
            var assigned = await directory.AssignLicenseAsync(created.Id, sku, created.DisplayName, ct, r.DisabledPlans?.GetValueOrDefault(sku));
            steps.Add(new("license:" + sku, assigned.State.ToString(), assigned.ErrorCode, assigned.State == SourceState.AwaitingBlueId ? assigned.Reason : null));
        }
        foreach (var role in roles)
        {
            var given = await blueIdAdmin.AssignAdminRoleAsync(created.Id, role, null, ct);
            steps.Add(new("role:" + role, given.State.ToString(), given.ErrorCode, given.State == SourceState.AwaitingBlueId ? given.Reason : null));
        }
        var provisioning = products.Products.Where(p => p.Skus.Any(s => skus.Contains(s) && steps.Any(x => x.Step == "license:" + s && x.State == "Ok"))).Select(p => p.Key).ToList();
        return new CreateUserResult(created, steps, provisioning, generated);
    }

    /// <summary>Twenty random characters in groups of four, without those that look alike; every kind of character is there for any policy.</summary>
    internal static string RandomPassword()
    {
        while (true)
        {
            var c = System.Security.Cryptography.RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789", 20);
            if (c.Any(char.IsAsciiLetterUpper) && c.Any(char.IsAsciiLetterLower) && c.Any(char.IsAsciiDigit)) return string.Join('-', c.Chunk(4).Select(g => new string(g)));
        }
    }

    private static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim();
}

/// <summary>What BlueID did not take while creating the person (/admin/v1, or /directory/v1 before contract 1.90): written right after, with a PATCH.</summary>
internal static class ProfileRest
{
    public static string? Location(string? v) => string.IsNullOrWhiteSpace(v) ? null : v.Trim().ToUpperInvariant();

    public static bool ValidLocation(string? v) => v is null || (v.Length == 2 && v.All(char.IsAsciiLetterUpper));

    /// <summary>Null when nothing was asked for; the person as created when BlueID took everything at once.</summary>
    public static async Task<SourceResult<DirectoryUser>?> FillAsync(IBlueIdDirectory directory, DirectoryUser created, string? office, string? mobilePhone, string? usageLocation, CancellationToken ct)
    {
        var rest = new Dictionary<string, object?>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(office)) rest["office"] = office.Trim();
        if (!string.IsNullOrWhiteSpace(mobilePhone)) rest["mobilePhone"] = mobilePhone.Trim();
        if (Location(usageLocation) is { } location) rest["usageLocation"] = location;
        if (rest.Count == 0) return null;
        foreach (var (field, taken) in new[] { ("office", created.Office), ("mobilePhone", created.MobilePhone), ("usageLocation", created.UsageLocation) })
        {
            if (taken is not null && rest.TryGetValue(field, out var asked) && taken.Equals(asked)) rest.Remove(field);
        }
        if (rest.Count == 0) return SourceResult<DirectoryUser>.Ok(created);
        var current = await directory.GetUserAsync(created.Id, ct);
        return current.IsOk
            ? await directory.PatchUserAsync(created.Id, current.ETag ?? "", rest,
                new AuditInfo("user.update", "user", created.Id, created.DisplayName, new Dictionary<string, string> { ["fields"] = string.Join(",", rest.Keys) }), ct)
            : current;
    }
}

// ---------- edit ----------

public sealed record UpdateUser(string Id, string ETag, IReadOnlyDictionary<string, JsonElement> Changes) : IRequest<UserDetailDto>
{
    /// <summary>Profile fields BlueAdmin edits through PATCH /directory/v1/users/{id} (contract 8.3 user object, request B-15).</summary>
    public static readonly IReadOnlySet<string> Editable = new HashSet<string>(StringComparer.Ordinal)
    {
        "displayName", "givenName", "familyName", "jobTitle", "department", "office", "mobilePhone", "businessPhone", "employeeId",
        "managerId", "orgUnitId", "usageLocation", "pronouns", "namePronunciation",
        // Contract 1.19 (8.6): a resource account's room size and place; BlueID refuses capacity on anything but a room.
        "capacity", "location",
    };

    /// <summary>(BlueID 1.30, B-24) Only when the tenant's profile-fields policy turns them on; an empty string clears them.</summary>
    public static readonly IReadOnlyDictionary<string, int> ProfileFields = new Dictionary<string, int>(StringComparer.Ordinal) { ["pronouns"] = 40, ["namePronunciation"] = 100 };
}

public sealed class UpdateUserHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin, ISender mediator, ICurrentAdmin admin) : IRequestHandler<UpdateUser, UserDetailDto>
{
    public async Task<UserDetailDto> Handle(UpdateUser r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.ETag)) throw new AppException(428, "if_match_required");
        if (r.Changes.Count == 0) throw AppException.Invalid("no_changes");
        var changes = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (key, value) in r.Changes)
        {
            if (!UpdateUser.Editable.Contains(key)) throw AppException.Invalid("field_not_editable", key);
            if (key == "capacity")
            {
                // Contract 8.6: a room's capacity can change but not be removed.
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var capacity) || capacity is < 1 or > 100_000) throw AppException.Invalid("capacity_invalid", key);
                changes[key] = capacity;
                continue;
            }
            if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null)) throw AppException.Invalid("validation_failed", key);
            var s = value.ValueKind == JsonValueKind.Null ? null : value.GetString()?.Trim();
            if (key == "displayName" && string.IsNullOrEmpty(s)) throw AppException.Invalid("display_name_invalid", key);
            if (s is { Length: > 256 }) throw AppException.Invalid("too_long", key);
            if (UpdateUser.ProfileFields.TryGetValue(key, out var max) && s is not null && s.Length > max) throw AppException.Invalid("profile_field_too_long", key);
            if (key == "usageLocation")
            {
                s = ProfileRest.Location(s);
                if (!ProfileRest.ValidLocation(s)) throw AppException.Invalid("location_invalid", key);
            }
            // At BlueID null leaves a field as it is and "" clears it (contract 8.4).
            changes[key] = s ?? "";
        }
        // Contract 1.42, OpenAPI UserPatch: /admin/v1 changes these two elsewhere, and moving someone between units is a tenant-wide matter.
        if (!admin.Has(Permission.UsersWrite) && (changes.ContainsKey("managerId") || changes.ContainsKey("orgUnitId"))) throw AppException.Forbidden();
        if (changes.TryGetValue("managerId", out var mgr) && Equals(mgr, r.Id)) throw AppException.Invalid("manager_self", "managerId");
        var etag = r.ETag;
        var setsManager = changes.Remove("managerId", out var manager);
        var setsUnit = changes.Remove("orgUnitId", out var unit);
        if (setsManager || setsUnit)
        {
            // These two calls have no If-Match and PATCH does not take the fields: the version is looked at first, and read again for the PATCH.
            var current = await directory.GetUserAsync(r.Id, ct);
            var person = current.OrThrow();
            if (current.ETag != r.ETag) throw new AppException(412, "etag_mismatch");
            if (setsManager) (await blueIdAdmin.SetManagerAsync(r.Id, manager is "" ? null : (string?)manager, person.DisplayName, ct)).OrThrow();
            if (setsUnit) (await blueIdAdmin.SetUserOrgUnitAsync(r.Id, unit is "" ? null : (string?)unit, person.DisplayName, ct)).OrThrow();
            if (changes.Count > 0)
            {
                var now = await directory.GetUserAsync(r.Id, ct);
                now.OrThrow();
                etag = now.ETag ?? "";
            }
        }
        if (changes.Count > 0) (await directory.PatchUserAsync(r.Id, etag, changes, new AuditInfo("user.update", "user", r.Id, null,
            new Dictionary<string, string> { ["fields"] = string.Join(',', changes.Keys) }), ct)).OrThrow();
        return await mediator.Send(new GetUser(r.Id), ct);
    }
}

// ---------- licenses ----------

public sealed record ChangeLicense(string UserId, string Sku, bool Assign, IReadOnlyList<string>? DisabledPlans = null) : IRequest<IReadOnlyList<LicenseAssignment>>;

public sealed class ChangeLicenseHandler(IBlueIdDirectory directory, IProductAdmin products) : IRequestHandler<ChangeLicense, IReadOnlyList<LicenseAssignment>>
{
    public async Task<IReadOnlyList<LicenseAssignment>> Handle(ChangeLicense r, CancellationToken ct)
    {
        if (r.Assign && !products.Products.SelectMany(p => p.Skus).Contains(r.Sku, StringComparer.Ordinal)) throw AppException.Invalid("license_sku_unknown", "sku");
        var result = r.Assign
            ? await directory.AssignLicenseAsync(r.UserId, r.Sku, null, ct, r.DisabledPlans)
            : await directory.RemoveLicenseAsync(r.UserId, r.Sku, null, ct);
        return result.OrThrow().Items;
    }
}

/// <summary>The apps a person's own license turns off (docs/11 M-084, contract 1.54); BlueID checks the ids.</summary>
public sealed record SetLicensePlans(string UserId, string Sku, IReadOnlyList<string> DisabledPlans) : IRequest<IReadOnlyList<LicenseAssignment>>;

public sealed class SetLicensePlansHandler(IBlueIdDirectory directory) : IRequestHandler<SetLicensePlans, IReadOnlyList<LicenseAssignment>>
{
    public async Task<IReadOnlyList<LicenseAssignment>> Handle(SetLicensePlans r, CancellationToken ct) =>
        (await directory.SetLicensePlansAsync(r.UserId, r.Sku, r.DisabledPlans ?? [], ct)).OrThrow().Items;
}

// ---------- delete, block ----------

public sealed record DeleteUser(string Id) : IRequest<Unit>;

public sealed class DeleteUserHandler(IBlueIdDirectory directory, ICurrentAdmin admin) : IRequestHandler<DeleteUser, Unit>
{
    public async Task<Unit> Handle(DeleteUser r, CancellationToken ct)
    {
        if (r.Id == admin.Sub) throw AppException.Invalid("cannot_delete_self");
        (await directory.DeleteUserAsync(r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>A person's picture (docs/11 M-075).</summary>
public sealed record GetUserPhoto(string Id) : IRequest<PhotoContent>;

public sealed class GetUserPhotoHandler(IBlueIdDirectory directory) : IRequestHandler<GetUserPhoto, PhotoContent>
{
    public async Task<PhotoContent> Handle(GetUserPhoto r, CancellationToken ct) => (await directory.GetPhotoAsync(r.Id, ct)).OrThrow();
}

/// <summary>Sets a person's picture: the browser crops, scales and redraws it, so no metadata of the original file is sent.</summary>
public sealed record SetUserPhoto(string Id, IReadOnlyDictionary<string, string>? Sizes) : IRequest<Unit>;

public sealed class SetUserPhotoHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<SetUserPhoto, Unit>
{
    private const int MaxBytes = 256 * 1024;
    private static readonly string[] Keys = ["48", "96", "240"];

    public async Task<Unit> Handle(SetUserPhoto r, CancellationToken ct)
    {
        // BlueID reads missing sizes as "remove the picture", so an incomplete request must stop here.
        if (r.Sizes is null || r.Sizes.Count != Keys.Length || !Keys.All(r.Sizes.ContainsKey)) throw AppException.Invalid("photo_sizes_required", "sizes");
        foreach (var key in Keys)
            if (!IsPicture(r.Sizes[key])) throw AppException.Invalid("photo_invalid", "sizes." + key);
        (await blueIdAdmin.SetPhotoAsync(r.Id, r.Sizes, ct)).OrThrow();
        return Unit.Value;
    }

    private static bool IsPicture(string? base64)
    {
        if (string.IsNullOrEmpty(base64)) return false;
        var bytes = new byte[base64.Length / 4 * 3 + 3];
        if (!Convert.TryFromBase64String(base64, bytes, out var length) || length > MaxBytes) return false;
        var data = bytes.AsSpan(0, length);
        return data is [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, ..] or [0xFF, 0xD8, 0xFF, ..];
    }
}

public sealed record RemoveUserPhoto(string Id) : IRequest<Unit>;

public sealed class RemoveUserPhotoHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RemoveUserPhoto, Unit>
{
    public async Task<Unit> Handle(RemoveUserPhoto r, CancellationToken ct)
    {
        (await blueIdAdmin.DeletePhotoAsync(r.Id, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record BlockUser(string Id) : IRequest<Unit>;

public sealed class BlockUserHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<BlockUser, Unit>
{
    public async Task<Unit> Handle(BlockUser r, CancellationToken ct)
    {
        if (r.Id == admin.Sub) throw AppException.Invalid("cannot_block_self");
        (await blueIdAdmin.DisableUserAsync(r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record UnblockUser(string Id) : IRequest<Unit>;

public sealed class UnblockUserHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<UnblockUser, Unit>
{
    public async Task<Unit> Handle(UnblockUser r, CancellationToken ct)
    {
        (await blueIdAdmin.EnableUserAsync(r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record RevokeUserSessions(string Id) : IRequest<RevokeSessionsResult>;

public sealed record RevokeSessionsResult(int Sessions);

public sealed class RevokeUserSessionsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<RevokeUserSessions, RevokeSessionsResult>
{
    public async Task<RevokeSessionsResult> Handle(RevokeUserSessions r, CancellationToken ct)
    {
        if (r.Id == admin.Sub) throw AppException.Invalid("cannot_act_on_self");
        return new RevokeSessionsResult((await blueIdAdmin.RevokeSessionsAsync(r.Id, null, ct)).OrThrow());
    }
}

/// <summary>Resetting MFA lets anyone with the password enrol a new factor: a sensitive action (spec 8, recent sign-in).</summary>
public sealed record ResetUserMfa(string Id) : IRequest<Unit>;

public sealed class ResetUserMfaHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<ResetUserMfa, Unit>
{
    public async Task<Unit> Handle(ResetUserMfa r, CancellationToken ct)
    {
        if (r.Id == admin.Sub) throw AppException.Invalid("cannot_act_on_self");
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        (await blueIdAdmin.ResetMfaAsync(r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>New user name (UPN) on a verified domain: POST /admin/v1/users/{id}/rename (contract 1.23, B-15).</summary>
public sealed record RenameUser(string Id, string UserNameLocalPart, string Domain) : IRequest<DirectoryUser>;

public sealed class RenameUserHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin) : IRequestHandler<RenameUser, DirectoryUser>
{
    public async Task<DirectoryUser> Handle(RenameUser r, CancellationToken ct)
    {
        if (!CreateUserHandler.ValidLocalPart(r.UserNameLocalPart)) throw AppException.Invalid("user_name_invalid", "userNameLocalPart");
        var domain = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(d => string.Equals(d.Name, r.Domain?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (domain is null || !domain.Verified) throw AppException.Invalid("domain_not_verified", "domain");
        var user = (await directory.GetUserAsync(r.Id, ct)).OrThrow();
        var upn = r.UserNameLocalPart.Trim() + "@" + domain.Name;
        if (string.Equals(upn, user.UserPrincipalName, StringComparison.OrdinalIgnoreCase)) return user;
        return (await blueIdAdmin.RenameUserAsync(r.Id, upn, user.UserPrincipalName, user.DisplayName, ct)).OrThrow();
    }
}

/// <summary>
/// One more address (alias) that reaches the same person or resource account, on a verified domain (docs/11 M-079, M-124; contract 8.7).
/// The primary address is the user name: <see cref="RenameUser"/> changes it.
/// </summary>
public sealed record AddUserAlias(string Id, string UserNameLocalPart, string Domain) : IRequest<Unit>;

public sealed class AddUserAliasHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin) : IRequestHandler<AddUserAlias, Unit>
{
    public async Task<Unit> Handle(AddUserAlias r, CancellationToken ct)
    {
        if (!CreateUserHandler.ValidLocalPart(r.UserNameLocalPart)) throw AppException.Invalid("user_name_invalid", "userNameLocalPart");
        var domain = (await directory.ListDomainsAsync(ct)).OrThrow().Items.FirstOrDefault(d => string.Equals(d.Name, r.Domain?.Trim(), StringComparison.OrdinalIgnoreCase));
        if (domain is null || !domain.Verified) throw AppException.Invalid("domain_not_verified", "domain");
        var user = (await directory.GetUserAsync(r.Id, ct)).OrThrow();
        (await blueIdAdmin.AddAliasAsync(r.Id, r.UserNameLocalPart.Trim() + "@" + domain.Name, user.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

public sealed record RemoveUserAlias(string Id, string Address) : IRequest<Unit>;

public sealed class RemoveUserAliasHandler(IBlueIdDirectory directory, IBlueIdAdmin blueIdAdmin) : IRequestHandler<RemoveUserAlias, Unit>
{
    public async Task<Unit> Handle(RemoveUserAlias r, CancellationToken ct)
    {
        var user = (await directory.GetUserAsync(r.Id, ct)).OrThrow();
        if (string.Equals(r.Address, user.UserPrincipalName, StringComparison.OrdinalIgnoreCase)) throw AppException.Invalid("primary_address_kept", "address");
        (await blueIdAdmin.RemoveAliasAsync(r.Id, r.Address, user.DisplayName, ct)).OrThrow();
        return Unit.Value;
    }
}

/// <summary>
/// Password reset (spec 6.2, contract 1.23 8.7): the admin types one or BlueID makes one. A generated password comes back once, is shown
/// once and kept nowhere — BlueID does not mail passwords (D56). Sensitive action: recent sign-in.
/// </summary>
public sealed record ResetUserPassword(string Id, string? Password, bool MustChange) : IRequest<ResetPasswordResult>;

public sealed record ResetPasswordResult(string? Password);

public sealed class ResetUserPasswordHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<ResetUserPassword, ResetPasswordResult>
{
    public async Task<ResetPasswordResult> Handle(ResetUserPassword r, CancellationToken ct)
    {
        if (r.Id == admin.Sub) throw AppException.Invalid("cannot_act_on_self");
        if (r.Password is { } p && (p.Length == 0 || p.Length > 256)) throw AppException.Invalid("password_invalid", "password");
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        return new ResetPasswordResult((await blueIdAdmin.ResetPasswordAsync(r.Id, r.Password, r.MustChange, null, ct)).OrThrow());
    }
}

/// <summary>
/// Reset the passwords of several people at once (admin center "Reset password" for a selection, inventory A-008). BlueID makes each
/// password; they are answered once, here, and kept nowhere — so this runs in the request, not as a background operation that would
/// have to store them. One audit row per person (in <see cref="IBlueIdAdmin.ResetPasswordAsync"/>).
/// </summary>
public sealed record ResetUserPasswords(IReadOnlyList<string> UserIds, bool MustChange) : IRequest<IReadOnlyList<PasswordResetItem>>
{
    public const int Max = 40;
}

public sealed record PasswordResetItem(string Id, string? DisplayName, string? Password, string? Code);

public sealed class ResetUserPasswordsHandler(IBlueIdAdmin blueIdAdmin, IBlueIdDirectory directory, ICurrentAdmin admin, IClock clock, IAppSettings settings)
    : IRequestHandler<ResetUserPasswords, IReadOnlyList<PasswordResetItem>>
{
    public async Task<IReadOnlyList<PasswordResetItem>> Handle(ResetUserPasswords r, CancellationToken ct)
    {
        var ids = (r.UserIds ?? []).Where(i => !string.IsNullOrWhiteSpace(i)).Distinct(StringComparer.Ordinal).ToList();
        if (ids.Count == 0) throw AppException.Invalid("no_users", "userIds");
        if (ids.Count > ResetUserPasswords.Max) throw AppException.Invalid("too_many_users", "userIds");
        if (!blueIdAdmin.AdminApiEnabled) throw new AppException(501, "awaiting_blueid", "B-02");
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        var results = new List<PasswordResetItem>(ids.Count);
        foreach (var id in ids)
        {
            var user = await directory.GetUserAsync(id, ct);
            var name = user.Value?.DisplayName;
            if (id == admin.Sub)
            {
                results.Add(new PasswordResetItem(id, name, null, "cannot_act_on_self"));
                continue;
            }
            var reset = await blueIdAdmin.ResetPasswordAsync(id, null, r.MustChange, name, ct);
            results.Add(reset.IsOk
                ? new PasswordResetItem(id, name, reset.Value, null)
                : new PasswordResetItem(id, name, null, reset.ErrorCode ?? (reset.State == SourceState.NotFound ? "user_not_found" : "source_unavailable")));
        }
        return results;
    }
}

// ---------- deleted users (spec 6.2.5, contract 1.23 8.7) ----------

public sealed record GetDeletedUsers : IRequest<SourceDto<IReadOnlyList<DirectoryUser>>>;

public sealed class GetDeletedUsersHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetDeletedUsers, SourceDto<IReadOnlyList<DirectoryUser>>>
{
    public async Task<SourceDto<IReadOnlyList<DirectoryUser>>> Handle(GetDeletedUsers r, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, (await blueIdAdmin.ListDeletedUsersAsync(ct)).Map<IReadOnlyList<DirectoryUser>>(l => l.OrderByDescending(u => u.DeletedAt).ToList()));
}

// ---------- guests (spec 6.2.6, contract 1.23) ----------

public sealed record GetGuests : IRequest<SourceDto<IReadOnlyList<Guest>>>;

public sealed class GetGuestsHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetGuests, SourceDto<IReadOnlyList<Guest>>>
{
    public async Task<SourceDto<IReadOnlyList<Guest>>> Handle(GetGuests r, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, (await blueIdAdmin.ListGuestsAsync(ct)).Map<IReadOnlyList<Guest>>(l => l.OrderBy(g => g.ExpiresAt ?? DateTimeOffset.MaxValue).ToList()));
}

/// <summary>Invite someone outside the organization; BlueID mails the invitation and the guest's access ends after <c>ExpiresInDays</c>.</summary>
public sealed record InviteGuest(string Email, string? DisplayName, int ExpiresInDays) : IRequest<Guest>;

public sealed class InviteGuestHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<InviteGuest, Guest>
{
    public async Task<Guest> Handle(InviteGuest r, CancellationToken ct)
    {
        var email = (r.Email ?? "").Trim();
        if (email.Length > 254 || !System.Net.Mail.MailAddress.TryCreate(email, out var parsed) || parsed.Address != email) throw AppException.Invalid("email_invalid", "email");
        if (r.DisplayName is { Length: > 256 }) throw AppException.Invalid("too_long", "displayName");
        if (r.ExpiresInDays is < 1 or > 365) throw AppException.Invalid("days_invalid", "expiresInDays");
        return (await blueIdAdmin.InviteGuestAsync(email, string.IsNullOrWhiteSpace(r.DisplayName) ? null : r.DisplayName.Trim(), r.ExpiresInDays, ct)).OrThrow();
    }
}

/// <summary>Access review: keep the guest for more days (removing one is deleting the user).</summary>
public sealed record ReviewGuest(string Id, int ExpiresInDays) : IRequest<Guest>;

public sealed class ReviewGuestHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<ReviewGuest, Guest>
{
    public async Task<Guest> Handle(ReviewGuest r, CancellationToken ct)
    {
        if (r.ExpiresInDays is < 1 or > 365) throw AppException.Invalid("days_invalid", "expiresInDays");
        return (await blueIdAdmin.ReviewGuestAsync(r.Id, r.ExpiresInDays, null, ct)).OrThrow();
    }
}

public sealed record RestoreUser(string Id) : IRequest<DirectoryUser>;

public sealed class RestoreUserHandler(IBlueIdAdmin blueIdAdmin) : IRequestHandler<RestoreUser, DirectoryUser>
{
    public async Task<DirectoryUser> Handle(RestoreUser r, CancellationToken ct) => (await blueIdAdmin.RestoreUserAsync(r.Id, null, ct)).OrThrow();
}

/// <summary>Deleting for good cannot be undone: a sensitive action (spec 8, recent sign-in).</summary>
public sealed record DeleteUserPermanently(string Id) : IRequest<Unit>;

public sealed class DeleteUserPermanentlyHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, IClock clock, IAppSettings settings) : IRequestHandler<DeleteUserPermanently, Unit>
{
    public async Task<Unit> Handle(DeleteUserPermanently r, CancellationToken ct)
    {
        ProductAccess.RequireRecentSignIn(admin, clock, settings);
        (await blueIdAdmin.DeleteUserPermanentlyAsync(r.Id, null, ct)).OrThrow();
        return Unit.Value;
    }
}

// ---------- provisioning (lesson 4: "sent" is not "done") ----------

public sealed record GetProvisioning(string Id) : IRequest<IReadOnlyList<ProductProvisioning>>;

public sealed class GetProvisioningHandler(IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<GetProvisioning, IReadOnlyList<ProductProvisioning>>
{
    public async Task<IReadOnlyList<ProductProvisioning>> Handle(GetProvisioning r, CancellationToken ct)
    {
        var tasks = products.OpenTo(admin).Select(async p => new ProductProvisioning(p.Key, p.Name,
            SourceDto.From(p.Key, await products.GetProvisioningAsync(p.Key, r.Id, ct), p.AdminCenterUrl))).ToList();
        return await Task.WhenAll(tasks);
    }
}

// ---------- license options ----------

public sealed record GetLicenseOptions : IRequest<LicenseOptionsDto>;

/// <summary>Licenses to offer, with BlueID's subscriptions (seats bought and used, contract 1.23 B-11) for "N available".</summary>
public sealed record LicenseOptionsDto(IReadOnlyList<LicenseOption> Options, SourceDto<IReadOnlyList<Subscription>> Seats);

public sealed class GetLicenseOptionsHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin) : IRequestHandler<GetLicenseOptions, LicenseOptionsDto>
{
    public async Task<LicenseOptionsDto> Handle(GetLicenseOptions request, CancellationToken ct) => new(
        products.Products.SelectMany(p => p.Skus.Select(s => new LicenseOption(s, p.Key, p.Name))).ToList(),
        SourceDto.From(Systems.BlueId, await blueIdAdmin.ListSubscriptionsAsync(ct)));
}

// ---------- domains for the user name ----------

/// <summary>Units an admin of some units may add people, or groups, to: theirs and those below, by name (docs/11 M-146, M-144).</summary>
public sealed record GetUserUnits(Permission Permission = Permission.UsersWrite) : IRequest<SourceDto<IReadOnlyList<OrgUnit>>>;

public sealed class GetUserUnitsHandler(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetUserUnits, SourceDto<IReadOnlyList<OrgUnit>>>
{
    /// <summary>BlueID answers with the organization's whole tree, or not at all to a role that may not read it (<see cref="UnitRules.ReadAsync"/>).</summary>
    public async Task<SourceDto<IReadOnlyList<OrgUnit>>> Handle(GetUserUnits request, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, (await UnitRules.ReadAsync(blueIdAdmin, admin, ct)).Map<IReadOnlyList<OrgUnit>>(units =>
            units.Where(u => UnitRules.MayCreateIn(admin, u.Id, request.Permission)).OrderBy(u => u.Name, StringComparer.CurrentCultureIgnoreCase).ToList()));
}

internal static class UnitRules
{
    public static bool MayCreateIn(ICurrentAdmin admin, string? unitId, Permission permission = Permission.UsersWrite) =>
        admin.Has(permission) || admin.UnitScope?.AllowsIn(permission, unitId) == true;

    /// <summary>The organization's units. An admin of some units whose role may not read the tree gets those units, by the names me/admin-access gives.</summary>
    public static async Task<SourceResult<IReadOnlyList<OrgUnit>>> ReadAsync(IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin, CancellationToken ct)
    {
        var units = await blueIdAdmin.ListOrgUnitsAsync(ct);
        return units.State == SourceState.Forbidden && admin.UnitScope is { } scope ? SourceResult<IReadOnlyList<OrgUnit>>.Ok(scope.Named) : units;
    }
}

public sealed record GetUserDomains : IRequest<SourceDto<IReadOnlyList<DirectoryDomain>>>;

public sealed class GetUserDomainsHandler(IBlueIdDirectory directory) : IRequestHandler<GetUserDomains, SourceDto<IReadOnlyList<DirectoryDomain>>>
{
    public async Task<SourceDto<IReadOnlyList<DirectoryDomain>>> Handle(GetUserDomains request, CancellationToken ct) =>
        SourceDto.From(Systems.BlueId, (await directory.ListDomainsAsync(ct)).Map<IReadOnlyList<DirectoryDomain>>(p => p.Items.Where(d => d.Verified).ToList()));
}
