using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Integrations.Billing;

public sealed record BillingAddress(string? Line1, string? Line2, string? City, string? PostalCode, string? Country);

/// <summary>What the provider allows to be shown of the payment method; never a card number (D17).</summary>
public sealed record PaymentMethodSummary(string Type, string? Brand, string? Last4, int? ExpMonth, int? ExpYear);

public sealed record BillingAccount(string? Name, string? Email, BillingAddress? Address, string? TaxId, string Currency, PaymentMethodSummary? PaymentMethod,
    long Balance, DateTimeOffset? NextInvoiceAt);

/// <summary>One saved way to pay (contract docs/07 1.1): the provider's summary and id, never a card number.</summary>
public sealed record PaymentMethod(string Id, string Type, string? Brand, string? Last4, int? ExpMonth, int? ExpYear, bool IsDefault);

/// <summary>How the provider charges for one subscription (contract docs/07 1.1). Seats and dates stay with BlueID.</summary>
public sealed record RecurringBilling(string Sku, bool AutoRenew, string BillingFrequency, IReadOnlyList<string>? Frequencies, DateTimeOffset? NextChargeAt, long? NextAmount, string Currency);

/// <summary>What one seat costs per billing period; the list holds only what can be bought online.</summary>
public sealed record Price(string Sku, string BillingFrequency, long UnitAmount, string Currency);

/// <summary>Who the provider emails new invoices to, with the PDF attached or a link only.</summary>
public sealed record InvoiceDelivery(bool Enabled, IReadOnlyList<string> Recipients, bool AttachPdf);

public sealed record InvoiceLine(string Description, string? Sku, int? Quantity, long Amount);

public sealed record Invoice(string Id, string Number, DateTimeOffset IssuedAt, DateTimeOffset? DueAt, string? PeriodStart, string? PeriodEnd, string Status,
    string Currency, long Subtotal, long Tax, long Total, long AmountDue, IReadOnlyList<InvoiceLine>? Lines);

public sealed record InvoiceQuery(DateTimeOffset? From, DateTimeOffset? To, string? Status, string? Cursor, int Top);

public sealed record BillingLink(string Url, DateTimeOffset? ExpiresAt = null);

/// <summary>
/// The billing gateway in front of the external payment provider (D17, contract docs/07 <c>/billing/v1</c>). The provider owns
/// invoices, cards and taxes; BlueAdmin reads and sends admins to the provider's own pages.
/// </summary>
public interface IBillingProvider
{
    bool IsConfigured { get; }
    string? PortalName { get; }
    Task<SourceResult<BillingAccount>> GetAccountAsync(CancellationToken ct);
    Task<SourceResult<Page<Invoice>>> ListInvoicesAsync(InvoiceQuery query, CancellationToken ct);
    Task<SourceResult<BillingLink>> GetInvoiceDocumentAsync(string id, CancellationToken ct);
    Task<SourceResult<BillingLink>> OpenPortalAsync(string flow, string returnUrl, CancellationToken ct);

    /// <summary>The provider's page where this invoice is paid; no amount: all that is due.</summary>
    Task<SourceResult<BillingLink>> PayInvoiceAsync(string id, long? amount, string returnUrl, CancellationToken ct);
    Task<SourceResult<Page<PaymentMethod>>> ListPaymentMethodsAsync(CancellationToken ct);
    Task<SourceResult<bool>> SetDefaultPaymentMethodAsync(string id, CancellationToken ct);
    Task<SourceResult<bool>> RemovePaymentMethodAsync(string id, CancellationToken ct);
    Task<SourceResult<Page<RecurringBilling>>> ListRecurringBillingAsync(CancellationToken ct);
    Task<SourceResult<RecurringBilling>> UpdateRecurringBillingAsync(string sku, bool? autoRenew, string? billingFrequency, CancellationToken ct);
    Task<SourceResult<Page<Price>>> ListPricesAsync(CancellationToken ct);

    /// <summary>The provider's page where seats are bought. The gateway raises the subscription at BlueID once the money is in.</summary>
    Task<SourceResult<BillingLink>> CheckoutAsync(string sku, int seats, string billingFrequency, string returnUrl, CancellationToken ct);
    Task<SourceResult<InvoiceDelivery>> GetInvoiceDeliveryAsync(CancellationToken ct);
    Task<SourceResult<InvoiceDelivery>> SaveInvoiceDeliveryAsync(InvoiceDelivery delivery, CancellationToken ct);
}
