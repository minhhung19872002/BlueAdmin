using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.Billing;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Infrastructure.Integrations.Downstream;
using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;
using static BlueAdmin.Infrastructure.Integrations.Downstream.DownstreamExtensions;

namespace BlueAdmin.Infrastructure.Integrations.Billing;

/// <summary>Billing gateway client (docs/07) through <see cref="IDownstream"/>.</summary>
public sealed class BillingProvider(IDownstream downstream, IOptions<BlueAdminOptions> options) : IBillingProvider
{
    private const string Base = "/billing/v1";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.Billing.BaseUrl);

    public string? PortalName => options.Value.Billing.PortalName;

    private async Task<SourceResult<T>> Get<T>(string path, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest { System = Systems.Billing, Method = HttpMethod.Get, Path = Base + path }, ct)).As<T>();

    public Task<SourceResult<BillingAccount>> GetAccountAsync(CancellationToken ct) => Get<BillingAccount>("/account", ct);

    public Task<SourceResult<Page<Invoice>>> ListInvoicesAsync(InvoiceQuery query, CancellationToken ct)
    {
        var qs = "?top=" + Math.Clamp(query.Top, 1, 100).ToString(CultureInfo.InvariantCulture);
        if (query.From is { } from) qs += "&from=" + Q(from.ToString("O", CultureInfo.InvariantCulture));
        if (query.To is { } to) qs += "&to=" + Q(to.ToString("O", CultureInfo.InvariantCulture));
        if (!string.IsNullOrEmpty(query.Status)) qs += "&status=" + Q(query.Status);
        if (!string.IsNullOrEmpty(query.Cursor)) qs += "&cursor=" + Q(query.Cursor);
        return Get<Page<Invoice>>("/invoices" + qs, ct);
    }

    public Task<SourceResult<BillingLink>> GetInvoiceDocumentAsync(string id, CancellationToken ct) => Get<BillingLink>("/invoices/" + Q(id) + "/document", ct);

    public async Task<SourceResult<BillingLink>> OpenPortalAsync(string flow, string returnUrl, CancellationToken ct) =>
        (await downstream.SendAsync(new DownstreamRequest
        {
            System = Systems.Billing, Method = HttpMethod.Post, Path = Base + "/portal-sessions", Body = new { flow, returnUrl },
            Audit = new AuditInfo("billing.portal.open", "billingAccount", flow),
        }, ct)).As<BillingLink>();

    private Task<SourceResult<DownstreamResponse>> Write(HttpMethod method, string path, object? body, AuditInfo audit, CancellationToken ct) =>
        downstream.SendAsync(new DownstreamRequest { System = Systems.Billing, Method = method, Path = Base + path, Body = body, Audit = audit }, ct);

    public async Task<SourceResult<BillingLink>> PayInvoiceAsync(string id, long? amount, string returnUrl, CancellationToken ct) =>
        (await Write(HttpMethod.Post, "/invoices/" + Q(id) + "/payment-sessions", new { amount, returnUrl },
            new AuditInfo("billing.invoice.pay", "invoice", id, null,
                amount is { } a ? new Dictionary<string, string> { ["amount"] = a.ToString(CultureInfo.InvariantCulture) } : null), ct)).As<BillingLink>();

    public Task<SourceResult<Page<PaymentMethod>>> ListPaymentMethodsAsync(CancellationToken ct) => Get<Page<PaymentMethod>>("/payment-methods", ct);

    public async Task<SourceResult<bool>> SetDefaultPaymentMethodAsync(string id, CancellationToken ct) =>
        (await Write(HttpMethod.Post, "/payment-methods/" + Q(id) + "/default", null, new AuditInfo("billing.paymentMethod.default", "paymentMethod", id), ct)).AsDone();

    public async Task<SourceResult<bool>> RemovePaymentMethodAsync(string id, CancellationToken ct) =>
        (await Write(HttpMethod.Delete, "/payment-methods/" + Q(id), null, new AuditInfo("billing.paymentMethod.remove", "paymentMethod", id), ct)).AsDone();

    public Task<SourceResult<Page<RecurringBilling>>> ListRecurringBillingAsync(CancellationToken ct) => Get<Page<RecurringBilling>>("/subscriptions", ct);

    public async Task<SourceResult<RecurringBilling>> UpdateRecurringBillingAsync(string sku, bool? autoRenew, string? billingFrequency, CancellationToken ct)
    {
        // Only what changes is sent and logged.
        var body = new Dictionary<string, object>();
        if (autoRenew is { } renew) body["autoRenew"] = renew;
        if (billingFrequency is not null) body["billingFrequency"] = billingFrequency;
        return (await Write(HttpMethod.Patch, "/subscriptions/" + Q(sku), body, new AuditInfo("billing.recurring.update", "subscription", sku, null,
            body.ToDictionary(e => e.Key, e => e.Value is bool on ? (on ? "true" : "false") : (string)e.Value)), ct)).As<RecurringBilling>();
    }

    public Task<SourceResult<Page<Price>>> ListPricesAsync(CancellationToken ct) => Get<Page<Price>>("/prices", ct);

    public async Task<SourceResult<BillingLink>> CheckoutAsync(string sku, int seats, string billingFrequency, string returnUrl, CancellationToken ct) =>
        (await Write(HttpMethod.Post, "/checkout-sessions", new { sku, seats, billingFrequency, returnUrl }, new AuditInfo("billing.checkout.open", "subscription", sku, null,
            new Dictionary<string, string> { ["seats"] = seats.ToString(CultureInfo.InvariantCulture), ["billingFrequency"] = billingFrequency }), ct)).As<BillingLink>();

    public Task<SourceResult<InvoiceDelivery>> GetInvoiceDeliveryAsync(CancellationToken ct) => Get<InvoiceDelivery>("/invoice-delivery", ct);

    public async Task<SourceResult<InvoiceDelivery>> SaveInvoiceDeliveryAsync(InvoiceDelivery delivery, CancellationToken ct) =>
        (await Write(HttpMethod.Put, "/invoice-delivery", delivery, new AuditInfo("billing.invoiceDelivery.update", "billingAccount", "invoice-delivery", null,
            new Dictionary<string, string>
            {
                ["enabled"] = delivery.Enabled ? "true" : "false", ["attachPdf"] = delivery.AttachPdf ? "true" : "false",
                ["recipients"] = delivery.Recipients.Count.ToString(CultureInfo.InvariantCulture),
            }), ct)).As<InvoiceDelivery>();
}
