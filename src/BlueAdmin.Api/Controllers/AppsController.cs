using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Apps;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Integrated apps (A-066): BlueID's enterprise apps (contract 4.5).</summary>
[ApiController]
[Route("api/apps")]
public sealed class AppsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.AppsRead)]
    public Task<IntegratedAppsDto> List(CancellationToken ct) => mediator.Send(new GetIntegratedApps(), ct);

    [HttpPost("saml")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<SamlApp> CreateSaml([FromBody] SamlAppChange body, CancellationToken ct) => mediator.Send(new SaveSamlApp(null, body), ct);

    [HttpPut("saml/{id}")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<SamlApp> UpdateSaml(string id, [FromBody] SamlAppChange body, CancellationToken ct) => mediator.Send(new SaveSamlApp(id, body), ct);

    [HttpDelete("saml/{id}")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> DeleteSaml(string id, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new DeleteSamlApp(id, name), ct);
        return NoContent();
    }

    public sealed record RequiredBody(bool Required, string? Name);

    [HttpPut("oidc/{id}/assignment-required")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> SetRequired(string id, [FromBody] RequiredBody body, CancellationToken ct)
    {
        await mediator.Send(new SetOidcAssignmentRequired(id, body.Required, body.Name), ct);
        return NoContent();
    }

    [HttpGet("{appId}/assignments")]
    [RequirePermission(Permission.AppsRead)]
    public Task<SourceDto<IReadOnlyList<AppAssignment>>> Assignments(string appId, CancellationToken ct) => mediator.Send(new ListAppAssignments(appId), ct);

    public sealed record AssignBody(string? UserId, string? GroupId, string? Name);

    [HttpPost("{appId}/assignments")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<AppAssignment> Assign(string appId, [FromBody] AssignBody body, CancellationToken ct) =>
        mediator.Send(new AssignApp(appId, body.UserId, body.GroupId, body.Name), ct);

    [HttpGet("permissions")]
    [RequirePermission(Permission.AppsRead)]
    public Task<AppPermissionsDto> Permissions(CancellationToken ct) => mediator.Send(new GetAppPermissions(), ct);

    public sealed record ConsentBody(string? ApplicationId, IReadOnlyList<string>? Scopes, string? Name);

    /// <summary>Organization-wide consent: every person's data the scopes reach, so a recent sign-in.</summary>
    [HttpPost("consents")]
    [RequirePermission(Permission.AppsWrite)]
    [RequireRecentSignIn]
    public Task<AppConsent> GrantConsent([FromBody] ConsentBody body, CancellationToken ct) => mediator.Send(new GrantAppConsent(body.ApplicationId, body.Scopes, body.Name), ct);

    [HttpDelete("consents/{id}")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> RevokeConsent(string id, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new RevokeAppConsent(id, name), ct);
        return NoContent();
    }

    /// <summary>Get apps (B-30): other publishers' apps a platform operator approved; add one with <c>POST external</c>.</summary>
    [HttpGet("catalog")]
    [RequirePermission(Permission.AppsRead)]
    public Task<AppCatalogDto> Catalog([FromQuery] string? search, [FromQuery] string? category, [FromQuery] string? cursor, CancellationToken ct) =>
        mediator.Send(new ListAppCatalog(search, category, cursor), ct);

    /// <summary>Catalog listing of one of the organization's own multi-tenant apps (B-30).</summary>
    [HttpGet("{appId}/listing")]
    [RequirePermission(Permission.AppsRead)]
    public Task<SourceDto<AppListing>> Listing(string appId, CancellationToken ct) => mediator.Send(new GetAppListing(appId), ct);

    public sealed record ListingBody(bool Listed, string? Description, string? Category, string? HomepageUrl, string? PrivacyUrl, string? TermsUrl, string? Name);

    [HttpPut("{appId}/listing")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<AppListing> SaveListing(string appId, [FromBody] ListingBody body, CancellationToken ct) =>
        mediator.Send(new SaveAppListing(appId, new AppListingChange(body.Listed, body.Description, body.Category, body.HomepageUrl, body.PrivacyUrl, body.TermsUrl), body.Name), ct);

    /// <summary>Blocked apps (B-29): nobody in the organization signs in to them.</summary>
    [HttpGet("blocked")]
    [RequirePermission(Permission.AppsRead)]
    public Task<BlockedAppsDto> BlockedApps(CancellationToken ct) => mediator.Send(new ListBlockedApps(), ct);

    public sealed record BlockBody(string? ApplicationId, string? Reason, string? Name);

    [HttpPost("blocked")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<BlockedApp> Block([FromBody] BlockBody body, CancellationToken ct) =>
        (await mediator.Send(new SetAppBlocked(body.ApplicationId, true, body.Reason, body.Name), ct))!;

    [HttpDelete("blocked/{applicationId}")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> Unblock(string applicationId, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new SetAppBlocked(applicationId, false, null, name), ct);
        return NoContent();
    }

    /// <summary>Requested apps (B-28): what people asked for when they may not consent themselves.</summary>
    [HttpGet("consent-requests")]
    [RequirePermission(Permission.AppsRead)]
    public Task<ConsentRequestsDto> ConsentRequests([FromQuery] string? status, CancellationToken ct) => mediator.Send(new ListConsentRequests(status), ct);

    public sealed record DecisionBody(string? Reason, string? Application);

    /// <summary>Approving is an organization-wide consent, like <c>POST consents</c>: a recent sign-in.</summary>
    [HttpPost("consent-requests/{id}/approve")]
    [RequirePermission(Permission.AppsWrite)]
    [RequireRecentSignIn]
    public Task<ConsentRequest> ApproveConsentRequest(string id, [FromBody] DecisionBody body, CancellationToken ct) =>
        mediator.Send(new DecideConsentRequest(id, true, null, body.Application), ct);

    [HttpPost("consent-requests/{id}/deny")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<ConsentRequest> DenyConsentRequest(string id, [FromBody] DecisionBody body, CancellationToken ct) =>
        mediator.Send(new DecideConsentRequest(id, false, body.Reason, body.Application), ct);

    public sealed record ExternalBody(string? ClientId);

    [HttpPost("external")]
    [RequirePermission(Permission.AppsWrite)]
    public Task<ExternalApp> AddExternal([FromBody] ExternalBody body, CancellationToken ct) => mediator.Send(new AddExternalApp(body.ClientId), ct);

    [HttpDelete("external/{id}")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> RemoveExternal(string id, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new RemoveExternalApp(id, name), ct);
        return NoContent();
    }

    public sealed record ProvisioningBody(string? TargetUrl, string? Token, bool Enabled, string? Name);

    [HttpPut("{appId}/provisioning")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> SetProvisioning(string appId, [FromBody] ProvisioningBody body, CancellationToken ct)
    {
        await mediator.Send(new SetAppProvisioning(appId, body.TargetUrl, body.Token, body.Enabled, body.Name), ct);
        return NoContent();
    }

    [HttpDelete("{appId}/provisioning")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> RemoveProvisioning(string appId, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new RemoveAppProvisioning(appId, name), ct);
        return NoContent();
    }

    /// <summary>Sensitive: every SAML app must trust the new certificate within 30 days.</summary>
    [HttpPost("saml-certificate/rotate")]
    [RequirePermission(Permission.AppsWrite)]
    [RequireRecentSignIn]
    public async Task<IActionResult> RotateCertificate(CancellationToken ct)
    {
        await mediator.Send(new RotateSamlCertificate(), ct);
        return NoContent();
    }

    [HttpDelete("assignments/{id}")]
    [RequirePermission(Permission.AppsWrite)]
    public async Task<IActionResult> Unassign(string id, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new UnassignApp(id, name), ct);
        return NoContent();
    }
}
