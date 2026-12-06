using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace BlueAdmin.Api.Auth;

public static class SignInEndpoints
{
    /// <summary>Only local paths (no open redirect).</summary>
    public static string SafeReturn(string? returnUrl) =>
        !string.IsNullOrEmpty(returnUrl) && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//", StringComparison.Ordinal) && !returnUrl.StartsWith("/\\", StringComparison.Ordinal)
            ? returnUrl : "/";

    public static IEndpointRouteBuilder MapSignIn(this IEndpointRouteBuilder app)
    {
        app.MapGet("/signin", async (HttpContext ctx, ILoggerFactory logs, string? returnUrl, bool? reauth, string? claims) =>
        {
            var props = new AuthenticationProperties { RedirectUri = SafeReturn(returnUrl) };
            if (reauth == true) props.Items[AuthSetup.ReauthParameter] = "1";
            if (!string.IsNullOrEmpty(claims) && claims.Length < 2048) props.Items["claims"] = claims;
            try
            {
                await ctx.ChallengeAsync(AuthSetup.OidcScheme, props);
            }
            catch (Exception ex) when (ex is OpenIdConnectProtocolException or HttpRequestException or InvalidOperationException)
            {
                // BlueID refused the request (e.g. client not registered) or could not be reached: a page with a stable code, not a 500.
                logs.CreateLogger("BlueAdmin.SignIn").LogError(ex, "Sign-in could not start");
                var error = ex is OpenIdConnectProtocolException && ex.Data["error"] is string e && e.All(c => char.IsAsciiLetterLower(c) || c == '_') ? "blueid_" + e : "blueid_unreachable";
                ctx.Response.Redirect("/signin-error?code=" + error);
            }
        }).AllowAnonymous();

        // POST with CSRF (under /api): ends the BlueAdmin session and gives the BlueID end-session URL (contract 6, id_token_hint).
        app.MapPost("/api/session/signout", async (HttpContext ctx, IAdminSessionStore sessions, IOptions<BlueAdminOptions> options,
            ConfigurationManager<OpenIdConnectConfiguration> metadata) =>
        {
            var sessionId = ctx.User.FindFirst(BaClaims.SessionId)?.Value;
            var session = sessionId is null ? null : await sessions.GetAsync(sessionId, ctx.RequestAborted);
            if (sessionId is not null) await sessions.DeleteAsync(sessionId, ctx.RequestAborted);
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            string? url = null;
            try
            {
                var config = await metadata.GetConfigurationAsync(ctx.RequestAborted);
                if (config.EndSessionEndpoint is { Length: > 0 } end && session?.IdToken is { } hint)
                {
                    var back = options.Value.PublicUrl.TrimEnd('/') + "/signout-callback-oidc";
                    url = end + "?id_token_hint=" + Uri.EscapeDataString(hint) + "&post_logout_redirect_uri=" + Uri.EscapeDataString(back);
                }
            }
            catch (InvalidOperationException)
            {
                // BlueID metadata unreachable: the local session is ended anyway.
            }
            return Results.Ok(new { endSessionUrl = url });
        }).RequireAuthorization();

        app.MapGet("/signout-callback-oidc", () => Results.Redirect("/signed-out")).AllowAnonymous();
        return app;
    }
}
