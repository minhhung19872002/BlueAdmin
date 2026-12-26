using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Addins;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Add-ins of the organisation, owned by BlueOffice (P-OFFICE-15, docs/11 M-203, M-204). BlueOffice lets only its own admins read them.</summary>
[ApiController]
[Route("api/addins")]
[RequestSizeLimit(400_000)]
public sealed class AddinsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.ProductOffice)]
    public Task<AddinListDto> List([FromQuery] string? search = null, [FromQuery] string? cursor = null, [FromQuery] int top = 100, CancellationToken ct = default) =>
        mediator.Send(new ListAddins(search, cursor, top), ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.ProductOffice)]
    public Task<OfficeAddin> Get(string id, CancellationToken ct) => mediator.Send(new GetAddin(id), ct);

    /// <summary>Reads a manifest and says what the add-in is and asks for, before anything is deployed.</summary>
    [HttpPost("check")]
    [RequirePermission(Permission.ProductOffice)]
    public Task<OfficeAddin> Check([FromBody] CheckAddin body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPost]
    [RequirePermission(Permission.ProductOffice)]
    public Task<OfficeAddin> Deploy([FromBody] DeployAddin body, CancellationToken ct) => mediator.Send(body, ct);

    public sealed record UpdateBody(System.Text.Json.JsonElement? Manifest, string? ManifestUrl, bool? Enabled, bool? Trusted, AssignmentInput? Assignment);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.ProductOffice)]
    public Task<OfficeAddin> Update(string id, [FromBody] UpdateBody b, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateAddin(id, ifMatch, b.Manifest, b.ManifestUrl, b.Enabled, b.Trusted, b.Assignment), ct);

    /// <summary>Reads a new version of an add-in, so its permissions are seen before people get it.</summary>
    [HttpPost("{id}/check")]
    [RequirePermission(Permission.ProductOffice)]
    public Task<OfficeAddin> CheckUpdate(string id, [FromBody] CheckAddin body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateAddin(id, ifMatch, body.Manifest, body.ManifestUrl, null, null, null, CheckOnly: true), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.ProductOffice)]
    public async Task<IActionResult> Remove(string id, CancellationToken ct)
    {
        await mediator.Send(new RemoveAddin(id), ct);
        return NoContent();
    }
}
