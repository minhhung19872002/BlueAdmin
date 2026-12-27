using BlueAdmin.Application.Abstractions;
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
        app.MapGet("/signin", async (HttpContext ctx, ILoggerFactory logs, string? returnUrl, bool? reauth, string? claims, bool? mfa, ICurrentAdmin admin) =>
        {
            var props = new AuthenticationProperties { RedirectUri = SafeReturn(returnUrl) };
            if (reauth == true)
            {
                props.Items[AuthSetup.ReauthParameter] = "1";
                // The change waits in this organization; a sign-in to another one must not carry it over.
                if (admin.IsAuthenticated) props.Items[AuthSetup.TenantParameter] = admin.TenantId;
                if (admin.Partner is not null) props.Items[AuthSetup.PartnerParameter] = "1";
            }
            if (mfa == true) props.Items[AuthSetup.MfaParameter] = "1";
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

        // Into a customer's organization (contract 1.87): BlueID asks for the partner's own sign-in and MFA, opens the session there and comes back
        // to /signin, whose new session takes the place of this one.
        app.MapGet("/partner/{id:guid}", (Guid id, IOptions<BlueAdminOptions> options) =>
            Results.Redirect($"{options.Value.BlueId.Issuer.TrimEnd('/')}/partner/{id}/start?returnUrl={Uri.EscapeDataString(options.Value.PublicUrl.TrimEnd('/') + "/signin")}")).AllowAnonymous();

        // Back to the partner's own organization: this session ends first.
        app.MapPost("/api/session/leave-partner", async (HttpContext ctx, ICurrentAdmin admin, IAdminSessionStore sessions, IOptions<BlueAdminOptions> options) =>
        {
            if (admin.Partner is not { } partner) return Results.NotFound();
            if (ctx.User.FindFirst(BaClaims.SessionId)?.Value is { } sessionId) await sessions.DeleteAsync(sessionId, ctx.RequestAborted);
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.Ok(new
            {
                url = $"{options.Value.BlueId.Issuer.TrimEnd('/')}/switch?tenant={Uri.EscapeDataString(partner.TenantId)}&ReturnUrl={Uri.EscapeDataString(options.Value.PublicUrl.TrimEnd('/') + "/signin")}",
            });
        }).RequireAuthorization();

        app.MapGet("/signout-callback-oidc", () => Results.Redirect("/signed-out")).AllowAnonymous();
        return app;
    }
}
