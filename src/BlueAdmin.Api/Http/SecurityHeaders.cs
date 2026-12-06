using BlueAdmin.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Api.Http;

/// <summary>Strict CSP and friends (spec 8). Scripts only from BlueAdmin itself; no inline script.</summary>
public sealed class SecurityHeadersMiddleware(RequestDelegate next, IOptions<BlueAdminOptions> options)
{
    private readonly string _csp = string.Join("; ",
        "default-src 'self'",
        "script-src 'self'",
        // Ant Design injects component styles at run time.
        "style-src 'self' 'unsafe-inline'",
        "img-src 'self' data: https:",
        "font-src 'self'",
        "connect-src 'self'",
        "frame-ancestors 'none'",
        "base-uri 'none'",
        "object-src 'none'",
        "form-action 'self' " + Origin(options.Value.BlueId.Issuer));

    private static string Origin(string url) => Uri.TryCreate(url, UriKind.Absolute, out var u) ? u.GetLeftPart(UriPartial.Authority) : "";

    public Task InvokeAsync(HttpContext ctx)
    {
        var h = ctx.Response.Headers;
        h.ContentSecurityPolicy = _csp;
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h.XFrameOptions = "DENY";
        h["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        if (ctx.Request.Path.StartsWithSegments("/api")) h.CacheControl = "no-store";
        return next(ctx);
    }
}
