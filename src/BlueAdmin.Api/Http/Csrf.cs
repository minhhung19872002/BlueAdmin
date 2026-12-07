using System.Security.Cryptography;

namespace BlueAdmin.Api.Http;

/// <summary>
/// Double-submit CSRF (D2): writes to /api need header <c>X-BA-CSRF</c> equal to cookie <c>__Host-ba-csrf</c>, and a same-origin
/// <c>Origin</c> when the browser sends one. Requests with a bearer token (scripts) authenticate without the cookie and need neither.
/// </summary>
public sealed class CsrfMiddleware(RequestDelegate next)
{
    public const string CookieName = "__Host-ba-csrf";
    public const string HeaderName = "X-BA-CSRF";

    public async Task InvokeAsync(HttpContext ctx)
    {
        var path = ctx.Request.Path;
        if (path.StartsWithSegments("/api"))
        {
            var token = ctx.Request.Cookies[CookieName];
            if (string.IsNullOrEmpty(token))
            {
                token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                ctx.Response.Cookies.Append(CookieName, token, new CookieOptions
                {
                    HttpOnly = false, Secure = true, SameSite = SameSiteMode.Strict, Path = "/", IsEssential = true,
                });
            }

            // A script's bearer token (A-009) is not sent by the browser on its own, and with one the cookie is not read at all.
            if (BlueAdmin.Api.Auth.AuthSetup.BearerOf(ctx.Request) is null && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !HttpMethods.IsOptions(ctx.Request.Method))
            {
                var header = ctx.Request.Headers[HeaderName].ToString();
                var origin = ctx.Request.Headers.Origin.ToString();
                var sameOrigin = string.IsNullOrEmpty(origin) || Uri.TryCreate(origin, UriKind.Absolute, out var o) && string.Equals(o.Authority, ctx.Request.Host.Value, StringComparison.OrdinalIgnoreCase);
                var cookie = ctx.Request.Cookies[CookieName];
                if (!sameOrigin || string.IsNullOrEmpty(cookie) || !CryptographicOperations.FixedTimeEquals(System.Text.Encoding.ASCII.GetBytes(header), System.Text.Encoding.ASCII.GetBytes(cookie)))
                {
                    ctx.Response.StatusCode = 403;
                    await ctx.Response.WriteAsJsonAsync(new { code = "csrf_failed" });
                    return;
                }
            }
        }
        await next(ctx);
    }
}
