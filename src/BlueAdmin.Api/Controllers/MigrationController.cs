using System.Text;
using System.Text.Json;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Migration;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Data migration into BlueMail (P-MAIL-13). Mail admins and global admins.</summary>
[ApiController]
[Route("api/migration")]
public sealed class MigrationController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.ProductMail)]
    public Task<MigrationOverviewDto> Overview([FromQuery] string? cursor = null, CancellationToken ct = default) => mediator.Send(new GetMigration(cursor), ct);

    [HttpGet("connections/{id}")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> Connection(string id, CancellationToken ct) => mediator.Send(new GetMigrationConnection(id), ct);

    [HttpPost("connections")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> CreateConnection([FromBody] Dictionary<string, JsonElement> body, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        return mediator.Send(new CreateMigrationConnection(body), ct);
    }

    [HttpPatch("connections/{id}")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> UpdateConnection(string id, [FromBody] Dictionary<string, JsonElement> body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateMigrationConnection(id, ifMatch, body), ct);

    [HttpDelete("connections/{id}")]
    [RequirePermission(Permission.ProductMail)]
    public async Task<IActionResult> DeleteConnection(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteMigrationConnection(id), ct);
        return NoContent();
    }

    [HttpDelete("connections/{id}/secret")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> ForgetSecret(string id, CancellationToken ct) => mediator.Send(new ForgetMigrationSecret(id), ct);

    public sealed record CheckBody(string? TestAddress);

    [HttpPost("connections/{id}/check")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> Check(string id, [FromBody] CheckBody body, CancellationToken ct) => mediator.Send(new CheckMigrationConnection(id, body.TestAddress), ct);

    [HttpGet("batches/{id}")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> Batch(string id, CancellationToken ct) => mediator.Send(new GetMigrationBatch(id), ct);

    [HttpPost("batches")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> CreateBatch([FromBody] Dictionary<string, JsonElement> body, CancellationToken ct) => mediator.Send(new CreateMigrationBatch(body), ct);

    [HttpPost("batches/{id}/run")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> Run(string id, CancellationToken ct) => mediator.Send(new RunMigrationBatch(id, false), ct);

    [HttpPost("batches/{id}/cancel")]
    [RequirePermission(Permission.ProductMail)]
    public Task<JsonElement> Cancel(string id, CancellationToken ct) => mediator.Send(new RunMigrationBatch(id, true), ct);

    [HttpDelete("batches/{id}")]
    [RequirePermission(Permission.ProductMail)]
    public async Task<IActionResult> DeleteBatch(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteMigrationBatch(id), ct);
        return NoContent();
    }

    [HttpGet("batches/{id}/jobs/{jobId}/errors.csv")]
    [RequirePermission(Permission.ProductMail)]
    public async Task<IActionResult> Errors(string id, string jobId, CancellationToken ct)
    {
        var csv = await mediator.Send(new GetMigrationErrors(id, jobId), ct);
        return File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"migration-errors-{jobId}.csv");
    }
}
