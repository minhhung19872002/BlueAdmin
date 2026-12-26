using System.Text.Json;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Products;
using BlueAdmin.Application.Features.Settings;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

public sealed record ValuesBody(Dictionary<string, JsonElement>? Values);

/// <summary>Product cards in the user panel and the offboarding wizard (spec 6.2.4, 6.2.7). Products decide per field what the caller may edit.</summary>
[ApiController]
[Route("api/users/{id}")]
public sealed class UserProductsController(ISender mediator) : ControllerBase
{
    [HttpGet("cards/{product}")]
    [RequirePermission(Permission.UsersRead)]
    public Task<ProductCardDto> Card(string id, string product, CancellationToken ct) => mediator.Send(new GetUserCard(id, product), ct);

    /// <summary>UsersRead is the floor; the handler also requires UsersWrite or the product's admin role.</summary>
    [HttpPatch("cards/{product}")]
    [RequirePermission(Permission.UsersRead)]
    public Task<JsonElement> PatchCard(string id, string product, [FromBody] ValuesBody body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new PatchUserCard(id, product, ifMatch, body.Values), ct);

    [HttpGet("offboarding")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<OffboardingPlanDto> Plan(string id, CancellationToken ct) => mediator.Send(new GetOffboardingPlan(id), ct);

    [HttpPost("offboarding/preview")]
    [RequirePermission(Permission.UsersWrite)]
    public Task<IReadOnlyList<PreviewItem>> Preview(string id, [FromBody] OffboardingInput body, CancellationToken ct) => mediator.Send(new PreviewOffboarding(id, body), ct);

    [HttpPost("offboarding")]
    [RequirePermission(Permission.UsersWrite)]
    public async Task<IActionResult> Run(string id, [FromBody] OffboardingInput body, CancellationToken ct)
    {
        OperationDto op = await mediator.Send(new RunOffboarding(id, body), ct);
        return Accepted($"/api/operations/{op.Id}", op);
    }
}

/// <summary>Settings: services, security and privacy, organization profile (spec 6.7).</summary>
[ApiController]
[Route("api/settings")]
public sealed class SettingsController(ISender mediator) : ControllerBase
{
    [HttpGet("cross-tenant")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<CrossTenantDto> CrossTenant(CancellationToken ct) => mediator.Send(new GetCrossTenant(), ct);

    [HttpPut("cross-tenant")]
    [RequirePermission(Permission.SecuritySettingsWrite)]
    public Task<CrossTenantDto> SaveCrossTenant([FromBody] BlueAdmin.Application.Integrations.BlueId.CrossTenantChange body, CancellationToken ct) =>
        mediator.Send(new SaveCrossTenant(body), ct);

    [HttpDelete("cross-tenant/partners/{partnerTenantId}")]
    [RequirePermission(Permission.SecuritySettingsWrite)]
    public Task<CrossTenantDto> DeleteCrossTenantPartner(string partnerTenantId, [FromQuery] string? name, CancellationToken ct) =>
        mediator.Send(new DeleteCrossTenantPartner(partnerTenantId, name), ct);

    [HttpGet("notification-sender")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<NotificationSenderDto> NotificationSender(CancellationToken ct) => mediator.Send(new GetNotificationSender(), ct);

    [HttpPut("notification-sender")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<NotificationSenderDto> SetNotificationSender([FromBody] SetNotificationSender body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPost("notification-sender/test")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<NotificationSenderDto> TestNotificationSender(CancellationToken ct) => mediator.Send(new SendTestNotification(), ct);

    [HttpGet("idle-timeout")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<IdleTimeoutDto> IdleTimeout(CancellationToken ct) => mediator.Send(new GetIdleTimeout(), ct);

    [HttpPut("idle-timeout")]
    [RequirePermission(Permission.SecuritySettingsWrite)]
    public Task<IdleTimeoutDto> SetIdleTimeout([FromBody] SetIdleTimeout body, CancellationToken ct) => mediator.Send(body, ct);

    /// <summary>Support access (docs/11 M-231): does the organization approve the platform's support sessions, and those that ask.</summary>
    [HttpGet("support-access")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<SupportAccessDto> SupportAccess(CancellationToken ct) => mediator.Send(new GetSupportAccess(), ct);

    [HttpPut("support-access")]
    [RequirePermission(Permission.SupportAccessWrite)]
    [RequireRecentSignIn]
    public Task<SupportAccessDto> SetSupportAccess([FromBody] SetSupportAccess body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPost("support-access/requests/{id}/approve")]
    [RequirePermission(Permission.SupportAccessWrite)]
    [RequireRecentSignIn]
    public Task<BlueAdmin.Application.Integrations.BlueId.SupportAccessRequest> ApproveSupportAccess(string id, CancellationToken ct) => mediator.Send(new DecideSupportAccess(id, true), ct);

    [HttpPost("support-access/requests/{id}/deny")]
    [RequirePermission(Permission.SupportAccessWrite)]
    public Task<BlueAdmin.Application.Integrations.BlueId.SupportAccessRequest> DenySupportAccess(string id, CancellationToken ct) => mediator.Send(new DecideSupportAccess(id, false), ct);

    [HttpGet("services")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<IReadOnlyList<ServiceEntry>> Services(CancellationToken ct) => mediator.Send(new ListServices(), ct);

    [HttpGet("services/{product}")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<ProductSettingsDto> Get(string product, CancellationToken ct) => mediator.Send(new GetProductSettings(product), ct);

    /// <summary>SettingsRead is the floor; the handler requires SettingsWrite, the product's admin role, or SecuritySettingsWrite for security-tagged fields.</summary>
    [HttpPatch("services/{product}")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<JsonElement> Patch(string product, [FromBody] ValuesBody body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new PatchProductSettings(product, ifMatch, body.Values), ct);

    [HttpGet("security")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<SecuritySettingsDto> Security(CancellationToken ct) => mediator.Send(new GetSecuritySettings(), ct);

    /// <summary>BlueID password, MFA and token policies (contract 1.23, B-03).</summary>
    [HttpPut("security/blueid/{kind}")]
    [RequirePermission(Permission.SecuritySettingsWrite)]
    public Task<JsonElement> SetPolicy(string kind, [FromBody] ValuesBody body, CancellationToken ct) => mediator.Send(new SetBlueIdPolicy(kind, body.Values), ct);

    [HttpGet("profile")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<OrgProfileDto> Profile(CancellationToken ct) => mediator.Send(new GetOrgProfile(), ct);

    [HttpPatch("profile/organization")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<OrgProfileDto> UpdateOrganization([FromBody] UpdateOrgSettings body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPut("profile/branding")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<OrgProfileDto> UpdateBranding([FromBody] UpdateBranding body, CancellationToken ct) => mediator.Send(body, ct);

    public sealed record ImageBody(string Image);

    [HttpPut("profile/branding/{kind}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<OrgProfileDto> SetImage(string kind, [FromBody] ImageBody body, CancellationToken ct) => mediator.Send(new SetBrandingImage(kind, string.IsNullOrEmpty(body.Image) ? throw Application.Abstractions.AppException.Invalid("image_invalid", "image") : body.Image), ct);

    [HttpDelete("profile/branding/{kind}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<OrgProfileDto> RemoveImage(string kind, CancellationToken ct) => mediator.Send(new SetBrandingImage(kind, null), ct);

    /// <summary>Custom themes for groups (docs/11 M-237).</summary>
    [HttpGet("profile/themes")]
    [RequirePermission(Permission.SettingsRead)]
    public Task<BlueAdmin.Application.Features.Common.SourceDto<IReadOnlyList<BlueAdmin.Application.Integrations.BlueId.BrandingTheme>>> Themes(CancellationToken ct) => mediator.Send(new GetOrgThemes(), ct);

    public sealed record ThemeBody(string? Name, string? AccentColor, IReadOnlyList<string>? GroupIds);

    [HttpPost("profile/themes")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<BlueAdmin.Application.Integrations.BlueId.BrandingTheme> AddTheme([FromBody] ThemeBody b, CancellationToken ct) => mediator.Send(new SaveOrgTheme(null, b.Name, b.AccentColor, b.GroupIds), ct);

    [HttpPut("profile/themes/{id}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<BlueAdmin.Application.Integrations.BlueId.BrandingTheme> UpdateTheme(string id, [FromBody] ThemeBody b, CancellationToken ct) => mediator.Send(new SaveOrgTheme(id, b.Name, b.AccentColor, b.GroupIds), ct);

    [HttpDelete("profile/themes/{id}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public async Task<IActionResult> DeleteTheme(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteOrgTheme(id), ct);
        return NoContent();
    }

    public sealed record ThemeOrderBody(IReadOnlyList<string>? Ids);

    [HttpPut("profile/themes/order")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public async Task<IActionResult> OrderThemes([FromBody] ThemeOrderBody b, CancellationToken ct)
    {
        await mediator.Send(new OrderOrgThemes(b.Ids), ct);
        return NoContent();
    }

    [HttpPut("profile/themes/{id}/{kind}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public async Task<IActionResult> SetThemeLogo(string id, string kind, [FromBody] ImageBody body, CancellationToken ct)
    {
        await mediator.Send(new SetOrgThemeLogo(id, kind, string.IsNullOrEmpty(body.Image) ? throw Application.Abstractions.AppException.Invalid("image_invalid", "image") : body.Image), ct);
        return NoContent();
    }

    [HttpDelete("profile/themes/{id}/{kind}")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public async Task<IActionResult> RemoveThemeLogo(string id, string kind, CancellationToken ct)
    {
        await mediator.Send(new SetOrgThemeLogo(id, kind, null), ct);
        return NoContent();
    }

    [HttpPut("profile/prefs")]
    [RequirePermission(Permission.OrgProfileWrite)]
    public Task<OrgProfileDto> UpdatePrefs([FromBody] UpdateOrgPrefs body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) => mediator.Send(body with { IfMatch = ifMatch }, ct);
}
