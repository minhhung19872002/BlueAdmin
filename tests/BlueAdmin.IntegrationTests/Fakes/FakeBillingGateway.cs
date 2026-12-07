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

        // The provider's own pages (a real provider's checkout/portal); only so the browser lands somewhere in E2E.
        app.MapGet("/portal/{flow}", () => Results.Content("<!doctype html><html lang=\"en\"><title>Provider</title><h1>Provider portal</h1></html>", "text/html"));
        app.MapGet("/files/{name}", () => Results.Bytes("%PDF-1.4"u8.ToArray(), "application/pdf"));
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
    }
}
