using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Support;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BlueAdmin.Application.Features.Billing;

/// <summary>One SKU of a product; <see cref="Seats"/> is BlueID's subscription, or no value when the tenant has not bought it.</summary>
public sealed record SkuDto(string Sku, SourceDto<Subscription?> Seats);

public sealed record BilledProductDto(string Key, string Name, string? AdminCenterUrl, IReadOnlyList<SkuDto> Skus);

public sealed record BillingDto(IReadOnlyList<BilledProductDto> Products, SourceDto<IReadOnlyList<Subscription>> Subscriptions, Capability GroupLicensing, Capability PurchaseRequest);

/// <summary>
/// "Your products" and "Licenses" (spec 6.5). Seats bought/used, renewal and trial come only from BlueID (lesson 5: the count and the
/// list from the same source) — <c>GET /admin/v1/subscriptions</c> (contract 1.23, request B-11); group licensing is <c>groups/{id}/licenses</c> (B-12).
/// </summary>
public sealed record GetBilling : IRequest<BillingDto>;

public sealed class GetBillingHandler(IProductAdmin products, IBlueIdAdmin blueIdAdmin, ICurrentAdmin admin) : IRequestHandler<GetBilling, BillingDto>
{
    public async Task<BillingDto> Handle(GetBilling request, CancellationToken ct)
    {
        var subs = await blueIdAdmin.ListSubscriptionsAsync(ct);
        return new BillingDto(
            products.Products.Select(p => new BilledProductDto(p.Key, p.Name, p.AdminCenterUrl,
                p.Skus.Select(s => new SkuDto(s, SkuSeats.Of(subs, s))).ToList())).ToList(),
            SourceDto.From(Systems.BlueId, subs),
            blueIdAdmin.AdminApiEnabled ? new Capability(admin.Has(Security.Permission.LicensesWrite), null) : new Capability(false, "B-02"),
            new Capability(admin.Has(Security.Permission.PurchaseRequest), null));
    }
}

public static class SkuSeats
{
    /// <summary>The subscription of one SKU from BlueID's list: no value when the tenant has not bought it; the list's state otherwise.</summary>
    public static SourceDto<Subscription?> Of(SourceResult<IReadOnlyList<Subscription>> subs, string sku) =>
        SourceDto.From(Systems.BlueId, subs.Map<Subscription?>(l => l.FirstOrDefault(x => string.Equals(x.Sku, sku, StringComparison.Ordinal))));
}

/// <summary>Buy more / renew (spec 6.5): becomes a commercial support request for the platform operator. No online payment (spec 10).</summary>
/// <param name="Kind">more, renew, trial_convert; (docs/11 M-156, M-159, M-161) fewer (remove seats), change (to <paramref name="TargetSku"/>),
/// cancel (the admin types the SKU again in <paramref name="Confirm"/>).</param>
public sealed record CreatePurchaseRequest(string Sku, int Seats, string Kind, string? Note, string ContactName, string ContactEmail, string? ContactPhone,
    string? TargetSku = null, string? Confirm = null)
    : IRequest<PurchaseRequestDto>;

public sealed record PurchaseRequestDto(Guid Id, string Number, DateTimeOffset ResponseDueAt);

public sealed class CreatePurchaseRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IProductAdmin products, IActionRecorder recorder, IClock clock, ICurrentSessionId session)
    : IRequestHandler<CreatePurchaseRequest, PurchaseRequestDto>
{
    public async Task<PurchaseRequestDto> Handle(CreatePurchaseRequest r, CancellationToken ct)
    {
        var product = products.Products.FirstOrDefault(p => p.Skus.Contains(r.Sku, StringComparer.Ordinal)) ?? throw AppException.Invalid("license_sku_unknown", "sku");
        // A cancellation is for the whole subscription: no seat count.
        if (r.Kind != "cancel" && r.Seats is < 1 or > 100_000) throw AppException.Invalid("seats_invalid", "seats");
        if (r.Kind is not ("more" or "renew" or "trial_convert" or "fewer" or "change" or "cancel")) throw AppException.Invalid("purchase_kind_invalid", "kind");
        if (r.Kind == "change")
        {
            if (string.IsNullOrEmpty(r.TargetSku) || r.TargetSku == r.Sku || !products.Products.Any(p => p.Skus.Contains(r.TargetSku, StringComparer.Ordinal)))
                throw AppException.Invalid("target_sku_invalid", "targetSku");
        }
        if (r.Kind == "cancel" && !string.Equals(r.Confirm?.Trim(), r.Sku, StringComparison.Ordinal)) throw AppException.Invalid("cancel_not_confirmed", "confirm");
        if (string.IsNullOrWhiteSpace(r.ContactName) || r.ContactName.Length > 200) throw AppException.Invalid("contact_name_invalid", "contactName");
        if (string.IsNullOrWhiteSpace(r.ContactEmail) || !r.ContactEmail.Contains('@', StringComparison.Ordinal) || r.ContactEmail.Length > 320) throw AppException.Invalid("contact_email_invalid", "contactEmail");
        if (r.Note is { Length: > 4000 }) throw AppException.Invalid("too_long", "note");

        // Sent twice (its answer was lost): one request.
        var id = session.NewRowId("purchase");
        if (await db.SupportRequests.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) is { } same) return new PurchaseRequestDto(same.Id, same.Number, same.ResponseDueAt!.Value);
        var number = await db.NextSupportNumberAsync(ct);
        var now = clock.UtcNow;
        var request = new SupportRequest
        {
            Id = id,
            TenantId = admin.TenantId,
            CreatedBy = admin.Sub,
            Number = "BA-" + number.ToString("D6", CultureInfo.InvariantCulture),
            Kind = SupportKind.Commercial,
            Severity = SupportSeverity.C,
            Service = product.Key,
            Title = r.Kind switch
            {
                "change" => $"change: {r.Sku} → {r.TargetSku} × {r.Seats}",
                "cancel" => $"cancel: {r.Sku}",
                _ => $"{r.Kind}: {r.Sku} × {r.Seats}",
            },
            Description = r.Note?.Trim() ?? "",
            Sku = r.Sku,
            Seats = r.Seats,
            Contact = new SupportContact { Name = r.ContactName.Trim(), Email = r.ContactEmail.Trim(), Phone = r.ContactPhone?.Trim(), PreferredLanguage = admin.Locale },
            ResponseDueAt = now + SupportRequest.ResponseTarget(SupportSeverity.C),
        };
        db.SupportRequests.Add(request);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("billing.purchase.request", "support", request.Number, request.Title, true,
            details: new Dictionary<string, string>
            {
                ["sku"] = r.Sku, ["seats"] = r.Seats.ToString(CultureInfo.InvariantCulture), ["kind"] = r.Kind, ["targetSku"] = r.Kind == "change" ? r.TargetSku! : "",
            }, ct: ct);
        return new PurchaseRequestDto(request.Id, request.Number, request.ResponseDueAt.Value);
    }
}

/// <summary>Licenses › Export (A-048): BlueID's subscriptions as CSV, with the product each SKU belongs to.</summary>
public sealed record ExportLicenses : IRequest<string>;

public sealed class ExportLicensesHandler(IBlueIdAdmin blueIdAdmin, IProductAdmin products, IActionRecorder recorder) : IRequestHandler<ExportLicenses, string>
{
    public async Task<string> Handle(ExportLicenses request, CancellationToken ct)
    {
        var subs = (await blueIdAdmin.ListSubscriptionsAsync(ct)).OrThrow();
        var sb = new System.Text.StringBuilder(Csv.Bom);
        sb.Append("product,sku,seats,used,available,validFrom,validTo,status,trial\r\n");
        foreach (var s in subs.OrderBy(s => s.Sku, StringComparer.Ordinal))
        {
            var product = products.Products.FirstOrDefault(p => p.Skus.Contains(s.Sku, StringComparer.Ordinal))?.Name ?? "";
            sb.AppendJoin(',', new[]
            {
                product, s.Sku, Num(s.Seats), Num(s.Used), Num(Math.Max(0, s.Seats - s.Used)),
                s.ValidFrom?.ToString("O", CultureInfo.InvariantCulture) ?? "", s.ValidTo?.ToString("O", CultureInfo.InvariantCulture) ?? "",
                s.Status ?? "", s.IsTrial ? "true" : "false",
            }.Select(Csv.Escape)).Append("\r\n");
        }
        await recorder.RecordAsync("license.export", "licenses", "all", null, true,
            details: new Dictionary<string, string> { ["rows"] = Num(subs.Count) }, ct: ct);
        return sb.ToString();
    }

    private static string Num(int n) => n.ToString(CultureInfo.InvariantCulture);
}
