using BlueAdmin.Api.Auth;
using BlueAdmin.Application.Features.Billing;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Domains;
using BlueAdmin.Application.Integrations.Billing;
using BlueAdmin.Application.Integrations.BlueId;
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

    /// <summary>License auto-claim policy (A-048, BlueID 1.29).</summary>
    [HttpGet("auto-claim")]
    [RequirePermission(Permission.BillingRead)]
    public Task<AutoClaimDto> AutoClaim(CancellationToken ct) => mediator.Send(new GetAutoClaim(), ct);

    [HttpPut("auto-claim")]
    [RequirePermission(Permission.AutoClaimWrite)]
    public Task<AutoClaimDto> SaveAutoClaim([FromBody] SaveAutoClaim body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpGet("licenses/export")]
    [RequirePermission(Permission.BillingRead)]
    public async Task<IActionResult> ExportLicenses(CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportLicenses(), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"licenses-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("license-errors")]
    [RequirePermission(Permission.BillingRead)]
    public Task<SourceDto<Page<LicenseError>>> LicenseErrors([FromQuery] string? cursor, CancellationToken ct) => mediator.Send(new GetLicenseErrors(cursor), ct);

    [HttpGet("license-requests")]
    [RequirePermission(Permission.BillingRead)]
    public Task<SourceDto<IReadOnlyList<LicenseRequest>>> LicenseRequests([FromQuery] string? status, CancellationToken ct) => mediator.Send(new GetLicenseRequests(status), ct);

    /// <summary>The organization's own request process (docs/11 M-170, BlueID 1.57).</summary>
    [HttpGet("license-request-process")]
    [RequirePermission(Permission.BillingRead)]
    public Task<LicenseRequestProcessDto> LicenseRequestProcess(CancellationToken ct) => mediator.Send(new GetLicenseRequestProcess(), ct);

    [HttpPut("license-request-process")]
    [RequirePermission(Permission.AutoClaimWrite)]
    public Task<LicenseRequestProcessDto> SaveLicenseRequestProcess([FromBody] SaveLicenseRequestProcess body, CancellationToken ct) => mediator.Send(body, ct);

    public sealed record DecisionBody(string? Message);

    public sealed record ApprovalBody(string? Message, IReadOnlyList<string>? DisabledPlans = null);

    [HttpPost("license-requests/{id}/approve")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<LicenseDecision> ApproveLicenseRequest(string id, [FromBody] ApprovalBody body, CancellationToken ct) =>
        mediator.Send(new DecideLicenseRequest(id, true, body.Message, body.DisabledPlans), ct);

    [HttpPost("license-requests/{id}/deny")]
    [RequirePermission(Permission.LicensesWrite)]
    public Task<LicenseDecision> DenyLicenseRequest(string id, [FromBody] DecisionBody body, CancellationToken ct) => mediator.Send(new DecideLicenseRequest(id, false, body.Message), ct);

    public sealed record ShareRequestBody(IReadOnlyList<string>? Emails, string? Note);

    [HttpPost("license-requests/{id}/share")]
    [RequirePermission(Permission.LicensesWrite)]
    public async Task<IActionResult> ShareLicenseRequest(string id, [FromBody] ShareRequestBody body, CancellationToken ct)
    {
        await mediator.Send(new ShareLicenseRequest(id, body.Emails, body.Note), ct);
        return NoContent();
    }

    [HttpPost("purchase-requests")]
    [RequirePermission(Permission.PurchaseRequest)]
    public async Task<IActionResult> Purchase([FromBody] CreatePurchaseRequest body, CancellationToken ct)
    {
        var created = await mediator.Send(body, ct);
        return Created($"/api/support/requests/{created.Id}", created);
    }
}

/// <summary>Bills & payments and billing accounts from the billing gateway (A-044…A-046, D17, docs/07).</summary>
[ApiController]
[Route("api/billing")]
public sealed class InvoicesController(ISender mediator) : ControllerBase
{
    [HttpGet("account")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<BillingAccountDto> Account(CancellationToken ct) => mediator.Send(new GetBillingAccount(), ct);

    [HttpGet("invoices")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<InvoiceListDto> Invoices([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? status, [FromQuery] string? cursor, CancellationToken ct) =>
        mediator.Send(new ListInvoices(from, to, status, cursor), ct);

    [HttpGet("invoices/export")]
    [RequirePermission(Permission.InvoicesRead)]
    public async Task<IActionResult> Export([FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, [FromQuery] string? status, CancellationToken ct)
    {
        var csv = await mediator.Send(new ExportInvoices(from, to, status), ct);
        return File(System.Text.Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", $"invoices-{DateTime.UtcNow:yyyyMMdd}.csv");
    }

    [HttpGet("invoices/{id}/document")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<BillingLink> Document(string id, CancellationToken ct) => mediator.Send(new GetInvoiceDocument(id), ct);

    [HttpGet("notifications")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<BillingNotificationsDto> Notifications(CancellationToken ct) => mediator.Send(new GetBillingNotifications(), ct);

    [HttpPut("notifications")]
    [RequirePermission(Permission.BillingManage)]
    public Task<BillingNotificationsDto> SaveNotifications([FromBody] SaveBillingNotifications body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpPost("portal")]
    [RequirePermission(Permission.BillingManage)]
    public Task<BillingLink> Portal([FromBody] OpenBillingPortal body, CancellationToken ct) => mediator.Send(body, ct);

    public sealed record PayBody(long? Amount);

    [HttpPost("invoices/{id}/pay")]
    [RequirePermission(Permission.BillingManage)]
    public Task<BillingLink> Pay(string id, [FromBody] PayBody body, CancellationToken ct) => mediator.Send(new PayInvoice(id, body.Amount), ct);

    [HttpGet("payment-methods")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<PaymentMethodsDto> PaymentMethods(CancellationToken ct) => mediator.Send(new ListPaymentMethods(), ct);

    [HttpPost("payment-methods/{id}/default")]
    [RequirePermission(Permission.BillingManage)]
    public async Task<IActionResult> SetDefaultMethod(string id, CancellationToken ct)
    {
        await mediator.Send(new SetDefaultPaymentMethod(id), ct);
        return NoContent();
    }

    [HttpDelete("payment-methods/{id}")]
    [RequirePermission(Permission.BillingManage)]
    public async Task<IActionResult> RemoveMethod(string id, CancellationToken ct)
    {
        await mediator.Send(new RemovePaymentMethod(id), ct);
        return NoContent();
    }

    [HttpGet("recurring")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<RecurringBillingDto> Recurring(CancellationToken ct) => mediator.Send(new ListRecurringBilling(), ct);

    public sealed record RecurringBody(bool? AutoRenew, string? BillingFrequency);

    [HttpPatch("recurring/{sku}")]
    [RequirePermission(Permission.BillingManage)]
    public Task<RecurringBilling> UpdateRecurring(string sku, [FromBody] RecurringBody body, CancellationToken ct) =>
        mediator.Send(new UpdateRecurringBilling(sku, body.AutoRenew, body.BillingFrequency), ct);

    [HttpGet("prices")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<PricesDto> Prices(CancellationToken ct) => mediator.Send(new ListPrices(), ct);

    [HttpPost("checkout")]
    [RequirePermission(Permission.BillingManage)]
    public Task<BillingLink> Checkout([FromBody] OpenCheckout body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpGet("invoice-delivery")]
    [RequirePermission(Permission.InvoicesRead)]
    public Task<InvoiceDeliveryDto> InvoiceDelivery(CancellationToken ct) => mediator.Send(new GetInvoiceDelivery(), ct);

    [HttpPut("invoice-delivery")]
    [RequirePermission(Permission.BillingManage)]
    public Task<InvoiceDelivery> SaveInvoiceDelivery([FromBody] SaveInvoiceDelivery body, CancellationToken ct) => mediator.Send(body, ct);
}

/// <summary>Domains with merged DNS records, setup guide (spec 6.6).</summary>
[ApiController]
[Route("api/domains")]
public sealed class DomainsController(ISender mediator) : ControllerBase
{
    [HttpGet]
    [RequirePermission(Permission.DomainsRead)]
    public Task<DomainsDto> List(CancellationToken ct) => mediator.Send(new ListDomains(), ct);

    public sealed record AddBody(string Domain, IReadOnlyList<string>? SupportedServices, bool ConfirmMixedScript = false);

    [HttpPost]
    [RequirePermission(Permission.DomainsWrite)]
    public Task<AdminDomain> Add([FromBody] AddBody body, CancellationToken ct) => mediator.Send(new AddDomain(body.Domain, body.SupportedServices, body.ConfirmMixedScript), ct);

    [HttpPost("{domain}/verify")]
    [RequirePermission(Permission.DomainsWrite)]
    public async Task<AdminDomain> Verify(string domain, CancellationToken ct) => (await mediator.Send(new ChangeDomain(domain, "verify", null), ct))!;

    public sealed record ServicesBody(IReadOnlyList<string> SupportedServices);

    [HttpPatch("{domain}")]
    [RequirePermission(Permission.DomainsWrite)]
    public async Task<AdminDomain> SetServices(string domain, [FromBody] ServicesBody body, CancellationToken ct) =>
        (await mediator.Send(new ChangeDomain(domain, "services", body.SupportedServices), ct))!;

    [HttpPost("{domain}/default")]
    [RequirePermission(Permission.DomainsWrite)]
    public async Task<AdminDomain> SetDefault(string domain, CancellationToken ct) => (await mediator.Send(new ChangeDomain(domain, "default", null), ct))!;

    [HttpPost("{domain}/fallback")]
    [RequirePermission(Permission.DomainsWrite)]
    public async Task<AdminDomain> SetFallback(string domain, CancellationToken ct) => (await mediator.Send(new ChangeDomain(domain, "fallback", null), ct))!;

    [HttpPost("platform")]
    [RequirePermission(Permission.DomainsWrite)]
    public Task<AdminDomain> AddPlatform([FromBody] AddPlatformDomain body, CancellationToken ct) => mediator.Send(body, ct);

    [HttpGet("{domain}/usage")]
    [RequirePermission(Permission.DomainsRead)]
    public Task<DomainUsage> Usage(string domain, CancellationToken ct) => mediator.Send(new GetDomainUsage(domain), ct);

    [HttpDelete("{domain}")]
    [RequirePermission(Permission.DomainsWrite)]
    public async Task<IActionResult> Remove(string domain, [FromQuery] bool useFallback, CancellationToken ct)
    {
        await mediator.Send(new ChangeDomain(domain, "remove", null, useFallback), ct);
        return NoContent();
    }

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
