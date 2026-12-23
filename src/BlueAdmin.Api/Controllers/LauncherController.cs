using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.OrgMessages;
using BlueAdmin.Application.Features.Settings;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BlueAdmin.Api.Controllers;

/// <summary>
/// The organisation's custom tiles (A-062/A-068) and messages (docs/11 M-273) for every Blue product. Called by a product's server with the token it
/// got by exchanging its member's token for BlueAdmin's <c>launcher.read</c> (BlueID contract 1.38, 3.5). No admin session: the
/// token opens only these endpoints, and <see cref="CurrentAdmin"/> never takes it for an admin.
/// </summary>
[ApiController]
[Route("api/launcher")]
[AllowAnonymous]
public sealed class LauncherController(ISender mediator) : ControllerBase
{
    [HttpGet("tiles")]
    [RequireLauncherToken]
    public async Task<LauncherTilesDto> Tiles(CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, max-age=3600";
        return await mediator.Send(new GetLauncherTiles(User.FindFirst(BaClaims.Tid)!.Value), ct);
    }

    /// <summary>The organization's messages for this member in one product (docs/05, 2.6; docs/11 M-273).</summary>
    [HttpGet("messages")]
    [RequireLauncherToken]
    public async Task<OrgMessageFeedDto> Messages([FromQuery] string? product, [FromQuery] string? locale, CancellationToken ct)
    {
        Response.Headers.CacheControl = "private, max-age=300";
        return await mediator.Send(new GetOrgMessageFeed(User.FindFirst(BaClaims.Tid)!.Value, User.FindFirst(BaClaims.Sub)!.Value, product, locale), ct);
    }

    public sealed record EventBody(string? Product, string? Event);

    [HttpPost("messages/{id:guid}/events")]
    [RequireLauncherToken]
    public async Task<IActionResult> MessageEvent(Guid id, [FromBody] EventBody body, CancellationToken ct)
    {
        await mediator.Send(new RecordOrgMessageEvent(User.FindFirst(BaClaims.Tid)!.Value, User.FindFirst(BaClaims.Sub)!.Value, id, body.Product, body.Event), ct);
        return NoContent();
    }
}

/// <summary>401 without a valid BlueID bearer token for BlueAdmin; 403 unless it carries <c>launcher.read</c> for a member (not a guest).</summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class RequireLauncherTokenAttribute : Attribute, IAsyncAuthorizationFilter
{
    public const string Scope = "launcher.read";

    public Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var user = http.User;
        if (AuthSetup.BearerOf(http.Request) is null || user.Identity?.IsAuthenticated != true)
        {
            context.Result = new ObjectResult(new { code = "unauthenticated" }) { StatusCode = 401 };
        }
        else if (!(user.FindFirst("scp")?.Value ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(Scope, StringComparer.Ordinal)
                 || user.FindFirst("acct")?.Value == "guest"
                 || string.IsNullOrEmpty(user.FindFirst(BaClaims.Tid)?.Value) || string.IsNullOrEmpty(user.FindFirst(BaClaims.Sub)?.Value))
        {
            context.Result = new ObjectResult(new { code = "forbidden", scope = Scope }) { StatusCode = 403 };
        }
        return Task.CompletedTask;
    }
}
