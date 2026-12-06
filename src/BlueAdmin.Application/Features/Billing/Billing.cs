using System.Globalization;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Common;
using BlueAdmin.Application.Features.Users;
using BlueAdmin.Application.Integrations.Products;
using BlueAdmin.Domain.Support;
using MediatR;

namespace BlueAdmin.Application.Features.Billing;

public sealed record SkuDto(string Sku, SourceDto<object> Seats);

public sealed record BilledProductDto(string Key, string Name, string? AdminCenterUrl, IReadOnlyList<SkuDto> Skus);

public sealed record BillingDto(IReadOnlyList<BilledProductDto> Products, SourceDto<object> Subscriptions, Capability GroupLicensing, Capability PurchaseRequest);

/// <summary>
/// "Your products" and "Licenses" (spec 6.5). Seats bought/used, renewal and trial come only from BlueID (lesson 5: the count and the
/// list from the same source) — request B-11; group licensing is B-12.
/// </summary>
public sealed record GetBilling : IRequest<BillingDto>;

public sealed class GetBillingHandler(IProductAdmin products, ICurrentAdmin admin) : IRequestHandler<GetBilling, BillingDto>
{
    public Task<BillingDto> Handle(GetBilling request, CancellationToken ct) => Task.FromResult(new BillingDto(
        products.Products.Select(p => new BilledProductDto(p.Key, p.Name, p.AdminCenterUrl,
            p.Skus.Select(s => new SkuDto(s, SourceDto.Awaiting<object>(Systems.BlueId, "B-11"))).ToList())).ToList(),
        SourceDto.Awaiting<object>(Systems.BlueId, "B-11"),
        new Capability(false, "B-12"),
        new Capability(admin.Has(Security.Permission.PurchaseRequest), null)));
}

/// <summary>Buy more / renew (spec 6.5): becomes a commercial support request for the platform operator. No online payment (spec 10).</summary>
public sealed record CreatePurchaseRequest(string Sku, int Seats, string Kind, string? Note, string ContactName, string ContactEmail, string? ContactPhone)
    : IRequest<PurchaseRequestDto>;

public sealed record PurchaseRequestDto(Guid Id, string Number, DateTimeOffset ResponseDueAt);

public sealed class CreatePurchaseRequestHandler(IBlueAdminDb db, ICurrentAdmin admin, IProductAdmin products, IActionRecorder recorder, IClock clock)
    : IRequestHandler<CreatePurchaseRequest, PurchaseRequestDto>
{
    public async Task<PurchaseRequestDto> Handle(CreatePurchaseRequest r, CancellationToken ct)
    {
        var product = products.Products.FirstOrDefault(p => p.Skus.Contains(r.Sku, StringComparer.Ordinal)) ?? throw AppException.Invalid("license_sku_unknown", "sku");
        if (r.Seats is < 1 or > 100_000) throw AppException.Invalid("seats_invalid", "seats");
        if (r.Kind is not ("more" or "renew" or "trial_convert")) throw AppException.Invalid("purchase_kind_invalid", "kind");
        if (string.IsNullOrWhiteSpace(r.ContactName) || r.ContactName.Length > 200) throw AppException.Invalid("contact_name_invalid", "contactName");
        if (string.IsNullOrWhiteSpace(r.ContactEmail) || !r.ContactEmail.Contains('@', StringComparison.Ordinal) || r.ContactEmail.Length > 320) throw AppException.Invalid("contact_email_invalid", "contactEmail");
        if (r.Note is { Length: > 4000 }) throw AppException.Invalid("too_long", "note");

        var number = await db.NextSupportNumberAsync(ct);
        var now = clock.UtcNow;
        var request = new SupportRequest
        {
            TenantId = admin.TenantId,
            CreatedBy = admin.Sub,
            Number = "BA-" + number.ToString("D6", CultureInfo.InvariantCulture),
            Kind = SupportKind.Commercial,
            Severity = SupportSeverity.C,
            Service = product.Key,
            Title = $"{r.Kind}: {r.Sku} × {r.Seats}",
            Description = r.Note?.Trim() ?? "",
            Sku = r.Sku,
            Seats = r.Seats,
            Contact = new SupportContact { Name = r.ContactName.Trim(), Email = r.ContactEmail.Trim(), Phone = r.ContactPhone?.Trim(), PreferredLanguage = admin.Locale },
            ResponseDueAt = now + SupportRequest.ResponseTarget(SupportSeverity.C),
        };
        db.SupportRequests.Add(request);
        await db.SaveChangesAsync(ct);
        await recorder.RecordAsync("billing.purchase.request", "support", request.Number, request.Title, true,
            details: new Dictionary<string, string> { ["sku"] = r.Sku, ["seats"] = r.Seats.ToString(CultureInfo.InvariantCulture), ["kind"] = r.Kind }, ct: ct);
        return new PurchaseRequestDto(request.Id, request.Number, request.ResponseDueAt.Value);
    }
}
