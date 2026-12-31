using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.Billing;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>
/// Paying, payment methods and recurring billing as in the Microsoft 365 admin center (docs/11 M-158, M-160, M-174, M-175; contract
/// docs/07 1.1). Cards are typed in and kept at the provider only (D17): BlueAdmin gets a link to its page, or an id and the last digits.
/// </summary>
public static class PaymentRules
{
    public static readonly string[] Frequencies = ["MONTHLY", "ANNUAL"];

    public static void Id(string? id, string field = "id")
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 200) throw AppException.Invalid("field_invalid", field);
    }
}

/// <summary>The provider's page for one invoice. <c>Amount</c> in the currency's smallest unit pays a part; the provider refuses more than is due.</summary>
public sealed record PayInvoice(string Id, long? Amount) : IRequest<BillingLink>;

public sealed class PayInvoiceHandler(IBillingProvider billing, IPublicUrl publicUrl) : IRequestHandler<PayInvoice, BillingLink>
{
    public async Task<BillingLink> Handle(PayInvoice r, CancellationToken ct)
    {
        PaymentRules.Id(r.Id);
        if (r.Amount is <= 0) throw AppException.Invalid("field_invalid", "amount");
        return (await billing.PayInvoiceAsync(r.Id, r.Amount, publicUrl.Value.TrimEnd('/') + "/billing/bills", ct)).OrThrow();
    }
}

public sealed record PaymentMethodsDto(SourceDto<IReadOnlyList<PaymentMethod>> Methods, string? PortalName, Capability Manage);

public sealed record ListPaymentMethods : IRequest<PaymentMethodsDto>;

public sealed class ListPaymentMethodsHandler(IBillingProvider billing, ICurrentAdmin admin) : IRequestHandler<ListPaymentMethods, PaymentMethodsDto>
{
    public async Task<PaymentMethodsDto> Handle(ListPaymentMethods request, CancellationToken ct) =>
        new(SourceDto.From(Systems.Billing, (await billing.ListPaymentMethodsAsync(ct)).Map<IReadOnlyList<PaymentMethod>>(p => p.Items)), billing.PortalName,
            new Capability(billing.IsConfigured && admin.Has(Permission.BillingManage), null));
}

public sealed record SetDefaultPaymentMethod(string Id) : IRequest;

public sealed class SetDefaultPaymentMethodHandler(IBillingProvider billing) : IRequestHandler<SetDefaultPaymentMethod>
{
    public async Task Handle(SetDefaultPaymentMethod r, CancellationToken ct)
    {
        PaymentRules.Id(r.Id);
        (await billing.SetDefaultPaymentMethodAsync(r.Id, ct)).OrThrow();
    }
}

public sealed record RemovePaymentMethod(string Id) : IRequest;

public sealed class RemovePaymentMethodHandler(IBillingProvider billing) : IRequestHandler<RemovePaymentMethod>
{
    public async Task Handle(RemovePaymentMethod r, CancellationToken ct)
    {
        PaymentRules.Id(r.Id);
        (await billing.RemovePaymentMethodAsync(r.Id, ct)).OrThrow();
    }
}

public sealed record RecurringBillingDto(SourceDto<IReadOnlyList<RecurringBilling>> Subscriptions, Capability Manage);

public sealed record ListRecurringBilling : IRequest<RecurringBillingDto>;

public sealed class ListRecurringBillingHandler(IBillingProvider billing, ICurrentAdmin admin) : IRequestHandler<ListRecurringBilling, RecurringBillingDto>
{
    public async Task<RecurringBillingDto> Handle(ListRecurringBilling request, CancellationToken ct) =>
        new(SourceDto.From(Systems.Billing, (await billing.ListRecurringBillingAsync(ct)).Map<IReadOnlyList<RecurringBilling>>(p => p.Items)),
            new Capability(billing.IsConfigured && admin.Has(Permission.BillingManage), null));
}

public sealed record UpdateRecurringBilling(string Sku, bool? AutoRenew, string? BillingFrequency) : IRequest<RecurringBilling>;

public sealed class UpdateRecurringBillingHandler(IBillingProvider billing) : IRequestHandler<UpdateRecurringBilling, RecurringBilling>
{
    public async Task<RecurringBilling> Handle(UpdateRecurringBilling r, CancellationToken ct)
    {
        PaymentRules.Id(r.Sku, "sku");
        if (r.AutoRenew is null && r.BillingFrequency is null) throw AppException.Invalid("field_invalid", "autoRenew");
        if (r.BillingFrequency is not null && !PaymentRules.Frequencies.Contains(r.BillingFrequency, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "billingFrequency");
        return (await billing.UpdateRecurringBillingAsync(r.Sku, r.AutoRenew, r.BillingFrequency, ct)).OrThrow();
    }
}

public sealed record PricesDto(SourceDto<IReadOnlyList<Price>> Prices, string? PortalName);

/// <summary>What can be bought online (docs/11 M-151); anything else stays a request to the operator (A-042).</summary>
public sealed record ListPrices : IRequest<PricesDto>;

public sealed class ListPricesHandler(IBillingProvider billing) : IRequestHandler<ListPrices, PricesDto>
{
    public async Task<PricesDto> Handle(ListPrices request, CancellationToken ct) =>
        new(SourceDto.From(Systems.Billing, (await billing.ListPricesAsync(ct)).Map<IReadOnlyList<Price>>(p => p.Items)), billing.PortalName);
}

public sealed record OpenCheckout(string Sku, int Seats, string BillingFrequency) : IRequest<BillingLink>;

public sealed class OpenCheckoutHandler(IBillingProvider billing, IPublicUrl publicUrl) : IRequestHandler<OpenCheckout, BillingLink>
{
    public async Task<BillingLink> Handle(OpenCheckout r, CancellationToken ct)
    {
        PaymentRules.Id(r.Sku, "sku");
        if (r.Seats is < 1 or > 100_000) throw AppException.Invalid("field_invalid", "seats");
        if (!PaymentRules.Frequencies.Contains(r.BillingFrequency, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "billingFrequency");
        return (await billing.CheckoutAsync(r.Sku, r.Seats, r.BillingFrequency, publicUrl.Value.TrimEnd('/') + "/billing", ct)).OrThrow();
    }
}

public sealed record InvoiceDeliveryDto(SourceDto<InvoiceDelivery> Delivery, Capability Manage);

/// <summary>New invoices by email (docs/11 M-181): the provider sends them, with the PDF, to the addresses kept there.</summary>
public sealed record GetInvoiceDelivery : IRequest<InvoiceDeliveryDto>;

public sealed class GetInvoiceDeliveryHandler(IBillingProvider billing, ICurrentAdmin admin) : IRequestHandler<GetInvoiceDelivery, InvoiceDeliveryDto>
{
    public async Task<InvoiceDeliveryDto> Handle(GetInvoiceDelivery request, CancellationToken ct) =>
        new(SourceDto.From(Systems.Billing, await billing.GetInvoiceDeliveryAsync(ct)), new Capability(billing.IsConfigured && admin.Has(Permission.BillingManage), null));
}

public sealed record SaveInvoiceDelivery(bool Enabled, IReadOnlyList<string>? Recipients, bool AttachPdf) : IRequest<InvoiceDelivery>;

public sealed class SaveInvoiceDeliveryHandler(IBillingProvider billing) : IRequestHandler<SaveInvoiceDelivery, InvoiceDelivery>
{
    public async Task<InvoiceDelivery> Handle(SaveInvoiceDelivery r, CancellationToken ct)
    {
        var to = (r.Recipients ?? []).Select(e => e.Trim()).Where(e => e.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (to.Count > BillingNotificationRules.MaxRecipients || to.Any(e => !EmailRules.IsValid(e)) || (r.Enabled && to.Count == 0)) throw AppException.Invalid("emails_invalid", "recipients");
        return (await billing.SaveInvoiceDeliveryAsync(new InvoiceDelivery(r.Enabled, to, r.AttachPdf), ct)).OrThrow();
    }
}
