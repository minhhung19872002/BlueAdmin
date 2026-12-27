using System.Text;
using System.Text.Json;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Users (spec 6.2). Data stays at BlueID; every write goes through IDownstream and is audited.</summary>
[ApiController]
[Route("api/users")]
public sealed class UsersController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public Task<UserListDto> List([FromQuery] string view = UserViews.Active, [FromQuery] string? search = null, [FromQuery] string? orderBy = null,
        [FromQuery] int top = 50, [FromQuery] string? cursor = null, [FromQuery] bool count = false, [FromQuery] string? domain = null,
        [FromQuery] string? location = null, [FromQuery] string? role = null, [FromQuery] string? department = null, [FromQuery] string? jobTitle = null,
        [FromQuery] string? source = null, [FromQuery] string? office = null, [FromQuery] string? signIn = null, [FromQuery] string? sku = null, CancellationToken ct = default) =>
        mediator.Send(new ListUsers(view, search, orderBy, top, cursor, count, domain, location, role, department, jobTitle, source, office, signIn, sku), ct);

    [HttpGet("export")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public async Task<IActionResult> Export([FromQuery] string view = UserViews.Active, [FromQuery] string? search = null, [FromQuery] string? columns = null,
        [FromQuery] string? domain = null, [FromQuery] string? location = null, [FromQuery] string? department = null, [FromQuery] string? jobTitle = null,
        [FromQuery] string? source = null, [FromQuery] string? sku = null, [FromQuery] string? office = null, [FromQuery] string? signIn = null, [FromQuery] string? role = null,
        CancellationToken ct = default)
    {
        var csv = await mediator.Send(new ExportUsers(view, search, (columns ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries), domain, location,
            department, jobTitle, source, sku, office, signIn, role), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"users-{sku ?? view}-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("guests")]
    [RequirePermission(Permission.UsersRead)]
    public Task<SourceDto<IReadOnlyList<Guest>>> Guests(CancellationToken ct) => mediator.Send(new GetGuests(), ct);

    [HttpPost("guests/invitations")]
    [RequirePermission(Permission.GuestsWrite)]
    public Task<Guest> Invite([FromBody] InviteGuest body, CancellationToken ct) => mediator.Send(body, ct);

    public sealed record ReviewBody(int ExpiresInDays);

    [HttpPost("guests/{id}/review")]
    [RequirePermission(Permission.GuestsWrite)]
    public Task<Guest> Review(string id, [FromBody] ReviewBody body, CancellationToken ct) => mediator.Send(new ReviewGuest(id, body.ExpiresInDays), ct);

    [HttpGet("deleted")]
    [RequirePermission(Permission.UsersDelete)]
    public Task<SourceDto<IReadOnlyList<DirectoryUser>>> Deleted(CancellationToken ct) => mediator.Send(new GetDeletedUsers(), ct);

    [HttpGet("deleted/export")]
    [RequirePermission(Permission.UsersDelete)]
    public async Task<IActionResult> ExportDeleted(CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportDeletedUsers(), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"deleted-users-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpPost("{id}/restore")]
    [RequirePermission(Permission.UsersDelete)]
    public Task<DirectoryUser> Restore(string id, CancellationToken ct) => mediator.Send(new RestoreUser(id), ct);

    [HttpDelete("{id}/permanent")]
    [RequirePermission(Permission.UsersDelete)]
    public async Task<IActionResult> DeletePermanently(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteUserPermanently(id), ct);
        return NoContent();
    }

    [HttpGet("capabilities")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public Task<UserCapabilities> Capabilities(CancellationToken ct) => mediator.Send(new GetUserCapabilities(), ct);

    [HttpGet("templates")]
    [RequirePermission(Permission.UsersRead)]
    public Task<IReadOnlyList<UserTemplateDto>> Templates(CancellationToken ct) => mediator.Send(new GetUserTemplates(), ct);

    [HttpPost("templates")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<UserTemplateDto> CreateTemplate([FromBody] UserTemplateInput body, CancellationToken ct) => mediator.Send(new SaveUserTemplate(null, body), ct);

    [HttpPut("templates/{id:guid}")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<UserTemplateDto> UpdateTemplate(Guid id, [FromBody] UserTemplateInput body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) => mediator.Send(new SaveUserTemplate(id, body, ifMatch), ct);

    [HttpDelete("templates/{id:guid}")]
    [RequirePermission(Permission.UsersWrite)]
    public async Task<IActionResult> DeleteTemplate(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteUserTemplate(id), ct);
        return NoContent();
    }

    /// <summary>Priority accounts (docs/11 M-074): who is marked, and marking people.</summary>
    [HttpGet("priority")]
    [RequirePermission(Permission.UsersRead)]
    public Task<PriorityAccountsDto> Priority(CancellationToken ct) => mediator.Send(new GetPriorityAccounts(), ct);

    [HttpPost("priority")]
    [RequirePermission(Permission.GroupsWrite)]
    public Task<PriorityAccountsDto> ChangePriority([FromBody] ChangePriorityAccounts body, CancellationToken ct) => mediator.Send(body, ct);

    /// <summary>Saved filters of Active users, shared by the organization's admins (docs/11 M-055, M-057).</summary>
    [HttpGet("filters")]
    [RequirePermission(Permission.UsersRead)]
    public Task<IReadOnlyList<UserFilterDto>> Filters(CancellationToken ct) => mediator.Send(new GetUserFilters(), ct);

    [HttpPost("filters")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<UserFilterDto> CreateFilter([FromBody] UserFilterInput body, CancellationToken ct) => mediator.Send(new SaveUserFilter(null, body), ct);

    [HttpPut("filters/{id:guid}")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<UserFilterDto> UpdateFilter(Guid id, [FromBody] UserFilterInput body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) => mediator.Send(new SaveUserFilter(id, body, ifMatch), ct);

    [HttpDelete("filters/{id:guid}")]
    [RequirePermission(Permission.UsersWrite)]
    public async Task<IActionResult> DeleteFilter(Guid id, CancellationToken ct)
    {
        await mediator.Send(new DeleteUserFilter(id), ct);
        return NoContent();
    }

    [HttpGet("license-options")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public Task<LicenseOptionsDto> LicenseOptions(CancellationToken ct) => mediator.Send(new GetLicenseOptions(), ct);

    [HttpGet("units")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public Task<SourceDto<IReadOnlyList<OrgUnit>>> Units(CancellationToken ct) => mediator.Send(new GetUserUnits(), ct);

    [HttpGet("domains")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public Task<SourceDto<IReadOnlyList<DirectoryDomain>>> Domains(CancellationToken ct) => mediator.Send(new GetUserDomains(), ct);

    /// <summary>One person's usage across the products (docs/11 M-268): their row of each product's per-person reports.</summary>
    [HttpGet("{id}/usage")]
    [RequirePermission(Permission.ReportsRead)]
    public Task<BlueAdmin.Application.Features.Reports.UserUsageDto> Usage(string id, [FromQuery] string period = "D30", CancellationToken ct = default) =>
        mediator.Send(new BlueAdmin.Application.Features.Reports.GetUserUsage(id, period), ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public Task<UserDetailDto> Get(string id, CancellationToken ct) => mediator.Send(new GetUser(id), ct);

    [HttpGet("{id}/provisioning")]
    [RequirePermission(Permission.UsersRead)]
    public Task<IReadOnlyList<ProductProvisioning>> Provisioning(string id, CancellationToken ct) => mediator.Send(new GetProvisioning(id), ct);

    [HttpPost]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> Create([FromBody] CreateUser body, CancellationToken ct)
    {
        var result = await mediator.Send(body, ct);
        return Created($"/api/users/{result.User.Id}", result);
    }

    [HttpPatch("{id}")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public Task<UserDetailDto> Update(string id, [FromBody] Dictionary<string, JsonElement> changes, CancellationToken ct) =>
        mediator.Send(new UpdateUser(id, Request.Headers.IfMatch.ToString(), changes), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteUser(id), ct);
        return NoContent();
    }

    /// <summary>The picture; the address carries its etag, so a browser may keep it for a while (as BlueID allows, contract 8.4).</summary>
    [HttpGet("{id}/photo")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public async Task<IActionResult> Photo(string id, CancellationToken ct)
    {
        var photo = await mediator.Send(new GetUserPhoto(id), ct);
        Response.Headers.CacheControl = "private, max-age=3600";
        return File(photo.Bytes, photo.MediaType);
    }

    /// <summary>Three pictures of at most 256 KB each, as base64.</summary>
    [HttpPut("{id}/photo")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    [RequestSizeLimit(1_100_000)]
    public async Task<IActionResult> SetPhoto(string id, [FromBody] UserPhotoBody body, CancellationToken ct)
    {
        await mediator.Send(new SetUserPhoto(id, body.Sizes), ct);
        return NoContent();
    }

    public sealed record UserPhotoBody(Dictionary<string, string>? Sizes);

    [HttpDelete("{id}/photo")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> RemovePhoto(string id, CancellationToken ct)
    {
        await mediator.Send(new RemoveUserPhoto(id), ct);
        return NoContent();
    }

    [HttpPost("{id}/block")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> Block(string id, CancellationToken ct)
    {
        await mediator.Send(new BlockUser(id), ct);
        return NoContent();
    }

    [HttpPost("{id}/unblock")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> Unblock(string id, CancellationToken ct)
    {
        await mediator.Send(new UnblockUser(id), ct);
        return NoContent();
    }

    [HttpPost("{id}/revoke-sessions")]
    [RequirePermission(Permission.UsersResetPassword, UnitScoped = true)]
    public Task<RevokeSessionsResult> RevokeSessions(string id, CancellationToken ct) => mediator.Send(new RevokeUserSessions(id), ct);

    [HttpPost("{id}/reset-mfa")]
    [RequirePermission(Permission.UsersResetPassword, UnitScoped = true)]
    public async Task<IActionResult> ResetMfa(string id, CancellationToken ct)
    {
        await mediator.Send(new ResetUserMfa(id), ct);
        return NoContent();
    }

    public sealed record ResetPasswordBody(string? Password, bool MustChange = true);

    /// <summary>The generated password is in this answer only (no-store); BlueAdmin keeps it nowhere.</summary>
    public sealed record RenameBody(string UserNameLocalPart, string Domain);

    [HttpPost("{id}/rename")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public Task<DirectoryUser> Rename(string id, [FromBody] RenameBody body, CancellationToken ct) => mediator.Send(new RenameUser(id, body.UserNameLocalPart, body.Domain), ct);

    [HttpPost("{id}/aliases")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> AddAlias(string id, [FromBody] RenameBody body, CancellationToken ct)
    {
        await mediator.Send(new AddUserAlias(id, body.UserNameLocalPart, body.Domain), ct);
        return NoContent();
    }

    [HttpDelete("{id}/aliases/{address}")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> RemoveAlias(string id, string address, CancellationToken ct)
    {
        await mediator.Send(new RemoveUserAlias(id, address), ct);
        return NoContent();
    }

    public sealed record ResetPasswordsBody(IReadOnlyList<string> UserIds, bool MustChange = true);

    [HttpPost("reset-passwords")]
    [RequirePermission(Permission.UsersResetPassword, UnitScoped = true)]
    public async Task<IReadOnlyList<PasswordResetItem>> ResetPasswords([FromBody] ResetPasswordsBody body, CancellationToken ct)
    {
        // The generated passwords are in this answer only.
        Response.Headers.CacheControl = "no-store";
        return await mediator.Send(new ResetUserPasswords(body.UserIds, body.MustChange), ct);
    }

    [HttpPost("{id}/reset-password")]
    [RequirePermission(Permission.UsersResetPassword, UnitScoped = true)]
    public async Task<ResetPasswordResult> ResetPassword(string id, [FromBody] ResetPasswordBody body, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return await mediator.Send(new ResetUserPassword(id, string.IsNullOrEmpty(body.Password) ? null : body.Password, body.MustChange), ct);
    }

    public sealed record SignInInfoBody(IReadOnlyList<string>? Emails);

    /// <summary>Emails the user name and the sign-in address, never a password (docs/11 M-063).</summary>
    [HttpPost("{id}/sign-in-info")]
    [RequirePermission(Permission.UsersWrite, UnitScoped = true)]
    public async Task<IActionResult> SendSignInInfo(string id, [FromBody] SignInInfoBody body, CancellationToken ct)
    {
        await mediator.Send(new SendSignInInfo(id, body.Emails), ct);
        return NoContent();
    }

    public sealed record LicenseBody(string Sku, IReadOnlyList<string>? DisabledPlans = null);

    public sealed record LicensePlansBody(IReadOnlyList<string> DisabledPlans);

    [HttpPost("{id}/licenses")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<LicenseAssignment>> AssignLicense(string id, [FromBody] LicenseBody body, CancellationToken ct) =>
        mediator.Send(new ChangeLicense(id, body.Sku, true, body.DisabledPlans), ct);

    /// <summary>Turn apps of the license on or off: the whole list of those that are off (contract 1.54).</summary>
    [HttpPut("{id}/licenses/{sku}")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<LicenseAssignment>> SetPlans(string id, string sku, [FromBody] LicensePlansBody body, CancellationToken ct) =>
        mediator.Send(new SetLicensePlans(id, sku, body.DisabledPlans), ct);

    [HttpDelete("{id}/licenses/{sku}")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<IReadOnlyList<LicenseAssignment>> RemoveLicense(string id, string sku, CancellationToken ct) =>
        mediator.Send(new ChangeLicense(id, sku, false), ct);

    /// <summary>Bulk action on selected users; runs in the background (each user one audited call).</summary>
    [HttpPost("bulk")]
    [RequirePermission(Permission.UsersRead, UnitScoped = true)]
    public async Task<IActionResult> Bulk([FromBody] BulkUserAction body, CancellationToken ct)
    {
        var op = await mediator.Send(body, ct);
        return Accepted($"/api/operations/{op.Id}", op);
    }

    [HttpGet("import/template")]
    [RequirePermission(Permission.UsersWrite)]
    public IActionResult ImportTemplateCsv() => File(Encoding.UTF8.GetBytes(ImportTemplate.Csv()), "text/csv; charset=utf-8", "users-template.csv");

    [HttpPost("import/validate")]
    [RequirePermission(Permission.UsersWrite)]
    [RequestSizeLimit(2_000_000)]
    public Task<ImportValidation> ValidateImport([FromBody] ValidateImport body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPost("import")]
    [RequirePermission(Permission.UsersWrite)]
    [RequestSizeLimit(2_000_000)]
    public async Task<IActionResult> Import([FromBody] RunImport body, CancellationToken ct)
    {
        var op = await mediator.Send(body, ct);
        return Accepted($"/api/operations/{op.Id}", op);
    }
}

[ApiController]
[Route("api/operations")]
public sealed class OperationsController(ISender mediator) : ControllerBase
{
    [HttpGet("{id:guid}")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public Task<OperationDto> Get(Guid id, CancellationToken ct) => mediator.Send(new GetOperation(id), ct);

    [HttpGet("{id:guid}/results.csv")]
    [RequirePermission(Permission.AdminCenter, UnitScoped = true)]
    public async Task<IActionResult> Results(Guid id, CancellationToken ct) =>
        File(Encoding.UTF8.GetBytes(await mediator.Send(new GetOperationResultsCsv(id), ct)), "text/csv; charset=utf-8", $"operation-{id}.csv");
}
