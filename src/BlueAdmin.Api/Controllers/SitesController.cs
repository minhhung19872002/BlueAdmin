using System.Text.Json;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Sites;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>BlueDrive sites (P-DRIVE-12, inventory A-027).</summary>
[ApiController]
[Route("api/sites")]
public sealed class SitesController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.GroupsRead)]
    public Task<SiteListDto> List([FromQuery] string? search = null, [FromQuery] string? cursor = null, [FromQuery] int top = 50, CancellationToken ct = default) =>
        mediator.Send(new ListSites(search, cursor, top), ct);

    /// <summary>Deleted sites that can still be restored (docs/05, 12.1).</summary>
    [HttpGet("deleted")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<SiteListDto> Deleted([FromQuery] string? search = null, [FromQuery] string? cursor = null, [FromQuery] int top = 50, CancellationToken ct = default) =>
        mediator.Send(new ListSites(search, cursor, top, Deleted: true), ct);

    [HttpPost("{id}/restore")]
    [RequirePermission(Permission.SitesWrite)]
    public Task<SiteDto> Restore(string id, CancellationToken ct) => mediator.Send(new RestoreSite(id), ct);

    /// <summary>Deletes a deleted site for good (P-DRIVE-23).</summary>
    [HttpPost("{id}/purge")]
    [RequirePermission(Permission.SitesWrite)]
    public async Task<IActionResult> Purge(string id, CancellationToken ct)
    {
        await mediator.Send(new PurgeSite(id), ct);
        return NoContent();
    }

    [HttpGet("{id}")]
    [RequirePermission(Permission.GroupsRead)]
    public Task<SiteDto> Get(string id, CancellationToken ct) => mediator.Send(new GetSite(id), ct);

    public sealed record CreateBody(string? Name, IReadOnlyList<string>? Owners);

    [HttpPost]
    [RequirePermission(Permission.SitesWrite)]
    public Task<SiteDto> Create([FromBody] CreateBody body, CancellationToken ct) => mediator.Send(new CreateSite(body.Name, body.Owners), ct);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.SitesWrite)]
    public Task<SiteDto> Update(string id, [FromBody] Dictionary<string, JsonElement> body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateSite(id, ifMatch, body), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.SitesWrite)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteSite(id), ct);
        return NoContent();
    }
}
