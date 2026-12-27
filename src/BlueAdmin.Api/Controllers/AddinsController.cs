using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Apps;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Add-ins of BlueOffice deployed to the organization (P-OFFICE-15).</summary>
[ApiController]
[Route("api/addins")]
public sealed class AddinsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.ProductOffice)]
    public Task<SourceDto<AddinList>> List(CancellationToken ct) => mediator.Send(new GetAddins(), ct);

    [HttpPost]
    [RequirePermission(Permission.ProductOffice)]
    [RequestSizeLimit(1_000_000)]
    public Task<OfficeAddin> Deploy([FromBody] AddinChange body, CancellationToken ct) => mediator.Send(new DeployAddin(body), ct);

    [HttpPost("manifest")]
    [RequirePermission(Permission.ProductOffice)]
    public Task<AddinManifest> Manifest([FromBody] ReadAddinManifest body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.ProductOffice)]
    [RequestSizeLimit(1_000_000)]
    public Task<OfficeAddin> Update(string id, [FromBody] AddinChange body, [FromHeader(Name = "If-Match")] string? etag, [FromQuery] string? name, CancellationToken ct) =>
        mediator.Send(new UpdateAddin(id, etag, name, body), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.ProductOffice)]
    public async Task<IActionResult> Remove(string id, [FromQuery] string? name, CancellationToken ct)
    {
        await mediator.Send(new RemoveAddin(id, name), ct);
        return NoContent();
    }
}
