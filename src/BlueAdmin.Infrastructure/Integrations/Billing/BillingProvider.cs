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
}
