using System.Text.Json;
using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Contacts;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Organisation mail contacts, owned by BlueMail (P-MAIL-12, inventory A-019).</summary>
[ApiController]
[Route("api/contacts")]
public sealed class ContactsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.UsersRead)]
    public Task<ContactListDto> List([FromQuery] string? search = null, [FromQuery] string? cursor = null, [FromQuery] int top = 100, CancellationToken ct = default) =>
        mediator.Send(new ListContacts(search, cursor, top), ct);

    [HttpGet("export")]
    [RequirePermission(Permission.UsersRead)]
    public async Task<IActionResult> Export([FromQuery] string? search, CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportContacts(search), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"contacts-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("import/template")]
    [RequirePermission(Permission.ContactsWrite)]
    public IActionResult ImportTemplate() =>
        File(System.Text.Encoding.UTF8.GetBytes(Application.Features.Users.Csv.Bom + ExportContacts.Header + "\r\n"), "text/csv; charset=utf-8", "contacts-template.csv");

    [HttpPost("import")]
    [RequirePermission(Permission.ContactsWrite)]
    [RequestSizeLimit(1_000_000)]
    public Task<ContactImportResult> Import([FromBody] ImportContacts body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpGet("{id}")]
    [RequirePermission(Permission.UsersRead)]
    public Task<MailContact> Get(string id, CancellationToken ct) => mediator.Send(new GetContact(id), ct);

    [HttpPost]
    [RequirePermission(Permission.ContactsWrite)]
    public Task<MailContact> Create([FromBody] Dictionary<string, JsonElement> body, CancellationToken ct) => mediator.Send(new CreateContact(body), ct);

    [HttpPatch("{id}")]
    [RequirePermission(Permission.ContactsWrite)]
    public Task<MailContact> Update(string id, [FromBody] Dictionary<string, JsonElement> body, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct) =>
        mediator.Send(new UpdateContact(id, ifMatch, body), ct);

    [HttpDelete("{id}")]
    [RequirePermission(Permission.ContactsWrite)]
    public async Task<IActionResult> Delete(string id, CancellationToken ct)
    {
        await mediator.Send(new DeleteContact(id), ct);
        return NoContent();
    }
}
