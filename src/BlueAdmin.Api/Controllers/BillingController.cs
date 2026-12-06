using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Billing;
using BlueAdmin.Application.Features.Domains;
using BlueAdmin.Application.Security;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace BlueAdmin.Api.Controllers;

/// <summary>Your products, licenses, purchase requests (spec 6.5).</summary>
[ApiController]
[Route("api/billing")]
public sealed class BillingController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.BillingRead)]
    public Task<BillingDto> Get(CancellationToken ct) => mediator.Send(new GetBilling(), ct);

    [HttpPost("purchase-requests")]
    [RequirePermission(Permission.PurchaseRequest)]
    public async Task<IActionResult> Purchase([FromBody] CreatePurchaseRequest body, CancellationToken ct)
    {
        var created = await mediator.Send(body, ct);
        return Created($"/api/support/requests/{created.Id}", created);
    }
}

/// <summary>Domains with merged DNS records, setup guide (spec 6.6).</summary>
[ApiController]
[Route("api/domains")]
public sealed class DomainsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.DomainsRead)]
    public Task<DomainsDto> List(CancellationToken ct) => mediator.Send(new ListDomains(), ct);

    [HttpGet("{domain}/records")]
    [RequirePermission(Permission.DomainsRead)]
    public Task<DnsRecordsDto> Records(string domain, [FromQuery] bool check = false, CancellationToken ct = default) => mediator.Send(new GetDnsRecords(domain, check), ct);

    [HttpGet("{domain}/records.txt")]
    [RequirePermission(Permission.DomainsRead)]
    public async Task<IActionResult> ZoneFile(string domain, CancellationToken ct)
    {
        var dns = await mediator.Send(new GetDnsRecords(domain, false), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(ZoneText.Build(dns)), "text/plain; charset=utf-8", dns.Domain + ".zone.txt");
    }
}

[ApiController]
[Route("api/setup")]
public sealed class SetupController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.DomainsRead)]
    public Task<SetupGuideDto> Get(CancellationToken ct) => mediator.Send(new GetSetupGuide(), ct);
}
