using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Messages;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.Billing;
using BlueAdmin.Application.Security;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>
/// Bills & payments and billing accounts (A-044, A-045, A-046; D17): the external payment provider owns invoices, cards and
/// taxes. BlueAdmin reads them through the billing gateway (docs/07) and sends admins to the provider's page for any change.
/// </summary>
public static class InvoiceRules
{
    public static readonly string[] Statuses = ["DRAFT", "OPEN", "PAID", "VOID", "UNCOLLECTIBLE"];
    public static readonly string[] PortalFlows = ["PAYMENT_METHODS", "ACCOUNT"];

    /// <summary>The most invoices one CSV export reads (10 pages of 100).</summary>
    public const int ExportLimit = 1000;

    public static void Check(DateTimeOffset? from, DateTimeOffset? to, string? status)
    {
        if (status is not null && !Statuses.Contains(status, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "status");
        if (from is not null && to is not null && from > to) throw AppException.Invalid("field_invalid", "from");
    }
}

public sealed record BillingAccountDto(SourceDto<BillingAccount> Account, string? PortalName, Capability Manage);

public sealed record GetBillingAccount : IRequest<BillingAccountDto>;

public sealed class GetBillingAccountHandler(IBillingProvider billing, ICurrentAdmin admin) : IRequestHandler<GetBillingAccount, BillingAccountDto>
{
    public async Task<BillingAccountDto> Handle(GetBillingAccount request, CancellationToken ct) =>
        new(SourceDto.From(Systems.Billing, await billing.GetAccountAsync(ct)), billing.PortalName,
            new Capability(billing.IsConfigured && admin.Has(Permission.BillingManage), null));
}

public sealed record InvoiceListDto(SourceDto<IReadOnlyList<Invoice>> Invoices, string? NextCursor);

public sealed record ListInvoices(DateTimeOffset? From, DateTimeOffset? To, string? Status, string? Cursor) : IRequest<InvoiceListDto>;

public sealed class ListInvoicesHandler(IBillingProvider billing) : IRequestHandler<ListInvoices, InvoiceListDto>
{
    public async Task<InvoiceListDto> Handle(ListInvoices r, CancellationToken ct)
    {
        InvoiceRules.Check(r.From, r.To, r.Status);
        var page = await billing.ListInvoicesAsync(new InvoiceQuery(r.From, r.To, r.Status, r.Cursor, 50), ct);
        return new InvoiceListDto(SourceDto.From(Systems.Billing, page.Map<IReadOnlyList<Invoice>>(p => p.Items)), page.IsOk ? page.Value!.NextCursor : null);
    }
}

/// <summary>A short-lived link to the invoice PDF at the provider; BlueAdmin neither downloads nor keeps the file.</summary>
public sealed record GetInvoiceDocument(string Id) : IRequest<BillingLink>;

public sealed class GetInvoiceDocumentHandler(IBillingProvider billing) : IRequestHandler<GetInvoiceDocument, BillingLink>
{
    public async Task<BillingLink> Handle(GetInvoiceDocument r, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(r.Id) || r.Id.Length > 200) throw AppException.Invalid("field_invalid", "id");
        return (await billing.GetInvoiceDocumentAsync(r.Id, ct)).OrThrow();
    }
}

/// <summary>Invoices of the filter as CSV (amounts in the currency's smallest unit, as the provider gives them).</summary>
public sealed record ExportInvoices(DateTimeOffset? From, DateTimeOffset? To, string? Status) : IRequest<string>;

public sealed class ExportInvoicesHandler(IBillingProvider billing, IActionRecorder recorder) : IRequestHandler<ExportInvoices, string>
{
    public async Task<string> Handle(ExportInvoices r, CancellationToken ct)
    {
        InvoiceRules.Check(r.From, r.To, r.Status);
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append("number,issuedAt,dueAt,periodStart,periodEnd,status,currency,subtotal,tax,total,amountDue\r\n");
        var rows = 0;
        string? cursor = null;
        do
        {
            var page = (await billing.ListInvoicesAsync(new InvoiceQuery(r.From, r.To, r.Status, cursor, 100), ct)).OrThrow();
            foreach (var i in page.Items)
            {
                if (rows >= InvoiceRules.ExportLimit) throw AppException.Invalid("export_too_many_rows");
                sb.AppendJoin(',', new[]
                {
                    i.Number, Iso(i.IssuedAt), Iso(i.DueAt), i.PeriodStart ?? "", i.PeriodEnd ?? "", i.Status, i.Currency,
                    Num(i.Subtotal), Num(i.Tax), Num(i.Total), Num(i.AmountDue),
                }.Select(Csv.Escape)).Append("\r\n");
                rows++;
            }
            cursor = page.NextCursor;
        }
        while (cursor is not null);
        await recorder.RecordAsync("invoice.export", "invoices", "all", null, true,
            details: new Dictionary<string, string> { ["rows"] = Num(rows) }, ct: ct);
        return sb.ToString();
    }

    private static string Iso(DateTimeOffset? d) => d?.ToString("O", CultureInfo.InvariantCulture) ?? "";

    private static string Num(long n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Opens the provider's own page (payment methods or account details) and returns to the bills page (D17: no card data here).</summary>
public sealed record OpenBillingPortal(string Flow) : IRequest<BillingLink>;

public sealed class OpenBillingPortalHandler(IBillingProvider billing, IPublicUrl publicUrl) : IRequestHandler<OpenBillingPortal, BillingLink>
{
    public async Task<BillingLink> Handle(OpenBillingPortal r, CancellationToken ct)
    {
        if (!InvoiceRules.PortalFlows.Contains(r.Flow, StringComparer.Ordinal)) throw AppException.Invalid("field_invalid", "flow");
        var back = publicUrl.Value.TrimEnd('/') + (r.Flow == "ACCOUNT" ? "/billing/accounts" : "/billing/bills");
        return (await billing.OpenPortalAsync(r.Flow, back, ct)).OrThrow();
    }
}
