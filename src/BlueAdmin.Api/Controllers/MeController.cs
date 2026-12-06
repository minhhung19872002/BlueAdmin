using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Audit;
using BlueAdmin.Application.Features.Me;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Audit;
using BlueAdmin.Application.Abstractions;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

[ApiController]
[Route("api/me")]
public sealed class MeController(ISender mediator) : ControllerBase
{
    /// <summary>Who is signed in, roles, permissions, navigation (computed on the server), preferences.</summary>
    [HttpGet]
    [RequirePermission(Permission.SignedIn)]
    public Task<MeDto> Get(CancellationToken ct) => mediator.Send(new GetMe(), ct);

    [HttpPut("prefs")]
    [RequirePermission(Permission.SignedIn)]
    public Task<PrefsDto> SavePrefs([FromBody] SavePrefs body, CancellationToken ct) => mediator.Send(body, ct);
}

[ApiController]
[Route("api/audit")]
public sealed class AdminActionsController(ISender mediator, IAdminActionLog log, ICurrentAdmin admin) : ControllerBase
{
    /// <summary>BlueAdmin's own action log of the tenant (spec principle 3).</summary>
    [HttpGet("actions")]
    [RequirePermission(Permission.AuditRead)]
    public Task<AdminActionPage> List([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? actor,
        [FromQuery] string? action, [FromQuery] string? q, [FromQuery] int top = 50, [FromQuery] string? cursor = null, CancellationToken ct = default) =>
        mediator.Send(new ListAdminActions(from, to, actor, action, q, top, cursor), ct);

    /// <summary>Re-computes the tenant's hash chain (D7).</summary>
    [HttpGet("verify")]
    [RequirePermission(Permission.AuditRead)]
    public async Task<object> Verify(CancellationToken ct)
    {
        var broken = await log.VerifyAsync(admin.TenantId, ct);
        return new { intact = broken is null, brokenAt = broken };
    }
}
