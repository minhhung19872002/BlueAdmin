using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.OrgMessages;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Organizational messages (docs/11 M-273, M-274).</summary>
[ApiController]
[Route("api/reports/messages")]
public sealed class OrgMessagesController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.OrgMessagesRead)]
    public Task<OrgMessagesDto> List(CancellationToken ct) => mediator.Send(new GetOrgMessages(), ct);

    [HttpGet("activity")]
    [RequirePermission(Permission.OrgMessagesRead)]
    public Task<IReadOnlyList<OrgMessageTotals>> Totals([FromQuery] int days = 30, CancellationToken ct = default) => mediator.Send(new GetOrgMessagesActivity(days), ct);

    [HttpGet("export")]
    [RequirePermission(Permission.OrgMessagesRead)]
    public async Task<IActionResult> Export(CancellationToken ct) =>
        File(System.Text.Encoding.UTF8.GetBytes(await mediator.Send(new ExportOrgMessages(), ct)), "text/csv; charset=utf-8", $"messages-{DateTime.UtcNow:yyyyMMdd}.csv");

    [HttpGet("{id:guid}/activity")]
    [RequirePermission(Permission.OrgMessagesRead)]
    public Task<IReadOnlyList<OrgMessageDay>> Activity(Guid id, CancellationToken ct) => mediator.Send(new GetOrgMessageActivity(id), ct);

    public sealed record SavedDto(Guid Id);

    [HttpPost]
    [RequirePermission(Permission.OrgMessagesWrite)]
    public async Task<SavedDto> Create([FromBody] SaveOrgMessage body, CancellationToken ct) => new(await mediator.Send(body with { Id = null }, ct));

    [HttpPut("{id:guid}")]
    [RequirePermission(Permission.OrgMessagesWrite)]
    public async Task<SavedDto> Update(Guid id, [FromBody] SaveOrgMessage body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) => new(await mediator.Send(body with { Id = id, IfMatch = ifMatch }, ct));

    [HttpPost("{id:guid}/submit")]
    [RequirePermission(Permission.OrgMessagesWrite)]
    public Task<IActionResult> Submit(Guid id, CancellationToken ct) => Move(new MoveOrgMessage(id, OrgMessageStep.Submit), ct);

    public sealed record NoteBody(string? Note);

    [HttpPost("{id:guid}/approve")]
    [RequirePermission(Permission.OrgMessagesApprove)]
    public Task<IActionResult> Approve(Guid id, [FromBody] NoteBody body, CancellationToken ct) => Move(new MoveOrgMessage(id, OrgMessageStep.Approve, body.Note), ct);

    [HttpPost("{id:guid}/reject")]
    [RequirePermission(Permission.OrgMessagesApprove)]
    public Task<IActionResult> Reject(Guid id, [FromBody] NoteBody body, CancellationToken ct) => Move(new MoveOrgMessage(id, OrgMessageStep.Reject, body.Note), ct);

    [HttpPost("{id:guid}/cancel")]
    [RequirePermission(Permission.OrgMessagesWrite)]
    public Task<IActionResult> Cancel(Guid id, CancellationToken ct) => Move(new MoveOrgMessage(id, OrgMessageStep.Cancel), ct);

    [HttpDelete("{id:guid}")]
    [RequirePermission(Permission.OrgMessagesWrite)]
    public Task<IActionResult> Delete(Guid id, CancellationToken ct) => Move(new MoveOrgMessage(id, OrgMessageStep.Delete), ct);

    private async Task<IActionResult> Move(MoveOrgMessage step, CancellationToken ct)
    {
        await mediator.Send(step, ct);
        return NoContent();
    }
}
