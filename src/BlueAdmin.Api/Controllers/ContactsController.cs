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
