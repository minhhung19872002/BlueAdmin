using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>
/// Test-only billing gateway (contract docs/07 <c>/billing/v1</c>, D17): account, invoices, invoice documents and provider pages.
/// It checks the admin's token like a product (audience, scope, <c>bid_admin_roles</c>).
/// </summary>
public sealed class FakeBillingGateway(FakeBlueId blueId) : IAsyncDisposable
{
    public const string ResourceId = "https://api.billing.blue.test";
    public const string ScopeName = "billing.admin";

    private WebApplication? _app;
    public string BaseUrl { get; private set; } = "";

    public sealed record FakeInvoice(string Id, string TenantId, string Number, DateTimeOffset IssuedAt, string Status, long Total);

    public ConcurrentDictionary<string, FakeInvoice> Invoices { get; } = new();

    /// <summary>Portal sessions opened: (tenant, flow, returnUrl).</summary>
    public ConcurrentQueue<(string Tid, string Flow, string ReturnUrl)> PortalSessions { get; } = new();

    public sealed record FakeMethod(string Id, string TenantId, string Brand, string Last4, bool IsDefault = false);

    public ConcurrentDictionary<string, FakeMethod> Methods { get; } = new();

    public sealed record FakeRecurring(string TenantId, string Sku, bool AutoRenew = true, string Frequency = "MONTHLY");

    /// <summary>By tenant and SKU.</summary>
    public ConcurrentDictionary<(string Tid, string Sku), FakeRecurring> Recurring { get; } = new();

    /// <summary>What each tenant can buy online: (SKU, frequency, price of a seat).</summary>
    public ConcurrentDictionary<string, (string Sku, string Frequency, long Amount)[]> Prices { get; } = new();

    /// <summary>Checkouts opened: (tenant, SKU, seats, frequency, returnUrl).</summary>
    public ConcurrentQueue<(string Tid, string Sku, int Seats, string Frequency, string ReturnUrl)> Checkouts { get; } = new();

    public sealed record FakeDelivery(bool Enabled, string[] Recipients, bool AttachPdf);

    public ConcurrentDictionary<string, FakeDelivery> Delivery { get; } = new();

    /// <summary>Payment pages opened: (invoice, amount or all that is due, returnUrl).</summary>
    public ConcurrentQueue<(string Invoice, long? Amount, string ReturnUrl)> PaymentSessions { get; } = new();

    /// <summary>Tenants with no account at the provider.</summary>
    public HashSet<string> NoAccount { get; } = [];

    public async Task StartAsync()
    {
        blueId.ProductResources[ResourceId] = ScopeName;
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        Map(_app);
        await _app.StartAsync();
        BaseUrl = _app.Urls.First();
    }

    private static IResult Ok(object data) => Results.Json(new { success = true, data, message = (string?)null, errors = Array.Empty<object>() });

    private static IResult Fail(int status, string code, string? field = null) =>
        Results.Json(new { success = false, data = (object?)null, message = code, errors = new[] { new { code, field } } }, statusCode: status);

    private async Task<(string? Tid, bool CanManage, IResult? Error)> AuthAsync(HttpContext ctx)
    {
        var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, ResourceId);
        if (jwt is null) return (null, false, Fail(401, "unauthorized"));
        if (!jwt.GetClaim("scp").Value.Split(' ').Contains(ScopeName)) return (null, false, Fail(403, "insufficient_scope"));
        var roles = FakeBlueId.Values(jwt, "bid_admin_roles");
        var manage = roles.Contains("GLOBAL_ADMIN") || roles.Contains("BILLING_ADMIN");
        if (!manage && !roles.Contains("GLOBAL_READER")) return (null, false, Fail(403, "forbidden"));
        return (jwt.GetClaim("tid").Value, manage, null);
    }

    private static object Dto(FakeInvoice i) => new
    {
        id = i.Id, number = i.Number, issuedAt = i.IssuedAt, dueAt = i.IssuedAt.AddDays(14), periodStart = i.IssuedAt.AddMonths(-1).ToString("yyyy-MM-dd"),
        periodEnd = i.IssuedAt.AddDays(-1).ToString("yyyy-MM-dd"), status = i.Status, currency = "VND", subtotal = i.Total * 10 / 11, tax = i.Total - i.Total * 10 / 11,
        total = i.Total, amountDue = i.Status == "OPEN" ? i.Total : 0,
        lines = new[] { new { description = "mail.standard", sku = "mail.standard", quantity = 10, amount = i.Total * 10 / 11 } },
    };

    private void Map(WebApplication app)
    {
        var g = app.MapGroup("/billing/v1");

        g.MapGet("/account", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (NoAccount.Contains(tid!)) return Fail(404, "billing_account_not_found");
            return Ok(new
            {
                name = "Test organisation", email = "billing@acme.test", address = new { line1 = "1 Test street", line2 = (string?)null, city = "Hanoi", postalCode = "100000", country = "VN" },
                taxId = "0100000000", currency = "VND", paymentMethod = new { type = "card", brand = "visa", last4 = "4242", expMonth = 12, expYear = 2030 },
                balance = 0, nextInvoiceAt = DateTimeOffset.UtcNow.AddDays(20),
            });
        });

        g.MapGet("/invoices", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            var q = ctx.Request.Query;
            var status = q["status"].ToString();
            var from = DateTimeOffset.TryParse(q["from"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var f) ? f : (DateTimeOffset?)null;
            var to = DateTimeOffset.TryParse(q["to"], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t) ? t : (DateTimeOffset?)null;
            var top = int.TryParse(q["top"], out var n) ? n : 50;
            var skip = int.TryParse(q["cursor"], out var c) ? c : 0;
            var all = Invoices.Values.Where(i => i.TenantId == tid && (status == "" || i.Status == status) && (from is null || i.IssuedAt >= from) && (to is null || i.IssuedAt <= to))
                .OrderByDescending(i => i.IssuedAt).ToList();
            var page = all.Skip(skip).Take(top).Select(Dto).ToList();
            return Ok(new { items = page, nextCursor = skip + top < all.Count ? (skip + top).ToString(System.Globalization.CultureInfo.InvariantCulture) : null });
        });

        g.MapGet("/invoices/{id}/document", async (HttpContext ctx, string id) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            return Invoices.TryGetValue(id, out var i) && i.TenantId == tid
                ? Ok(new { url = BaseUrl + "/files/" + id + ".pdf", expiresAt = DateTimeOffset.UtcNow.AddMinutes(5) })
                : Fail(404, "invoice_not_found");
        });

        g.MapPost("/portal-sessions", async (HttpContext ctx) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            var body = await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var flow = body.TryGetProperty("flow", out var fl) ? fl.GetString() ?? "" : "";
            if (flow is not ("PAYMENT_METHODS" or "ACCOUNT")) return Fail(400, "validation_failed", "flow");
            var back = body.GetProperty("returnUrl").GetString()!;
            PortalSessions.Enqueue((tid!, flow, back));
            return Ok(new { url = BaseUrl + "/portal/" + flow.ToLowerInvariant() + "?return=" + Uri.EscapeDataString(back) });
        });

        g.MapPost("/invoices/{id}/payment-sessions", async (HttpContext ctx, string id) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            if (!Invoices.TryGetValue(id, out var i) || i.TenantId != tid) return Fail(404, "invoice_not_found");
            if (i.Status != "OPEN") return Fail(409, "invoice_not_payable");
            var body = await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var amount = body.TryGetProperty("amount", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.Number ? a.GetInt64() : (long?)null;
            if (amount > i.Total) return Fail(400, "validation_failed", "amount");
            PaymentSessions.Enqueue((id, amount, body.GetProperty("returnUrl").GetString()!));
            return Ok(new { url = BaseUrl + "/portal/pay" });
        });

        g.MapGet("/payment-methods", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            var items = Methods.Values.Where(m => m.TenantId == tid).OrderByDescending(m => m.IsDefault).ThenBy(m => m.Id, StringComparer.Ordinal)
                .Select(m => new { id = m.Id, type = "card", brand = m.Brand, last4 = m.Last4, expMonth = 12, expYear = 2030, isDefault = m.IsDefault });
            return Ok(new { items, nextCursor = (string?)null });
        });

        g.MapPost("/payment-methods/{id}/default", async (HttpContext ctx, string id) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            if (!Methods.TryGetValue(id, out var m) || m.TenantId != tid) return Fail(404, "payment_method_not_found");
            foreach (var other in Methods.Values.Where(x => x.TenantId == tid).ToList()) Methods[other.Id] = other with { IsDefault = other.Id == id };
            return Results.NoContent();
        });

        g.MapDelete("/payment-methods/{id}", async (HttpContext ctx, string id) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            if (!Methods.TryGetValue(id, out var m) || m.TenantId != tid) return Fail(404, "payment_method_not_found");
            if (m.IsDefault) return Fail(409, "payment_method_in_use");
            Methods.TryRemove(id, out _);
            return Results.NoContent();
        });

        static object RecurringDto(FakeRecurring r) => new
        {
            sku = r.Sku, autoRenew = r.AutoRenew, billingFrequency = r.Frequency, frequencies = new[] { "MONTHLY", "ANNUAL" },
            nextChargeAt = r.AutoRenew ? DateTimeOffset.UtcNow.AddDays(20) : (DateTimeOffset?)null, nextAmount = r.AutoRenew ? 1_000_000 : (long?)null, currency = "VND",
        };

        g.MapGet("/subscriptions", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            return Ok(new { items = Recurring.Values.Where(r => r.TenantId == tid).OrderBy(r => r.Sku, StringComparer.Ordinal).Select(RecurringDto), nextCursor = (string?)null });
        });

        g.MapPatch("/subscriptions/{sku}", async (HttpContext ctx, string sku) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            if (!Recurring.TryGetValue((tid!, sku), out var r)) return Fail(404, "billing_subscription_not_found");
            var body = await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            if (body.TryGetProperty("autoRenew", out var on)) r = r with { AutoRenew = on.GetBoolean() };
            if (body.TryGetProperty("billingFrequency", out var every)) r = r with { Frequency = every.GetString()! };
            Recurring[(tid!, sku)] = r;
            return Ok(RecurringDto(r));
        });

        g.MapGet("/prices", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            var items = Prices.GetValueOrDefault(tid!, []).Select(p => new { sku = p.Sku, billingFrequency = p.Frequency, unitAmount = p.Amount, currency = "VND" });
            return Ok(new { items, nextCursor = (string?)null });
        });

        g.MapPost("/checkout-sessions", async (HttpContext ctx) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            var body = await ctx.Request.ReadFromJsonAsync<System.Text.Json.JsonElement>();
            var (sku, every) = (body.GetProperty("sku").GetString()!, body.GetProperty("billingFrequency").GetString()!);
            if (!Prices.GetValueOrDefault(tid!, []).Any(p => p.Sku == sku && p.Frequency == every)) return Fail(404, "price_not_found");
            Checkouts.Enqueue((tid!, sku, body.GetProperty("seats").GetInt32(), every, body.GetProperty("returnUrl").GetString()!));
            return Ok(new { url = BaseUrl + "/portal/checkout" });
        });

        g.MapGet("/invoice-delivery", async (HttpContext ctx) =>
        {
            var (tid, _, error) = await AuthAsync(ctx);
            return error ?? Ok(Delivery.GetValueOrDefault(tid!, new FakeDelivery(false, [], true)));
        });

        g.MapPut("/invoice-delivery", async (HttpContext ctx) =>
        {
            var (tid, manage, error) = await AuthAsync(ctx);
            if (error is not null) return error;
            if (!manage) return Fail(403, "forbidden");
            return Ok(Delivery[tid!] = (await ctx.Request.ReadFromJsonAsync<FakeDelivery>())!);
        });

        // The provider's own pages (a real provider's checkout/portal); only so the browser lands somewhere in E2E.
        app.MapGet("/portal/{flow}", () => Results.Content("<!doctype html><html lang=\"en\"><title>Provider</title><h1>Provider portal</h1></html>", "text/html"));
        app.MapGet("/files/{name}", () => Results.Bytes("%PDF-1.4"u8.ToArray(), "application/pdf"));
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}
