using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Integrations.BlueId;

namespace BlueAdmin.Application.Integrations.Billing;

public sealed record BillingAddress(string? Line1, string? Line2, string? City, string? PostalCode, string? Country);

/// <summary>What the provider allows to be shown of the payment method; never a card number (D17).</summary>
public sealed record PaymentMethodSummary(string Type, string? Brand, string? Last4, int? ExpMonth, int? ExpYear);

public sealed record BillingAccount(string? Name, string? Email, BillingAddress? Address, string? TaxId, string Currency, PaymentMethodSummary? PaymentMethod,
    long Balance, DateTimeOffset? NextInvoiceAt);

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
}
