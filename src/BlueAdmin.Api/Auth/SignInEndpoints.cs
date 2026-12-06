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
        app.MapGet("/signin", (string? returnUrl, bool? reauth, string? claims) =>
        {
            var props = new AuthenticationProperties { RedirectUri = SafeReturn(returnUrl) };
            if (reauth == true) props.Items[AuthSetup.ReauthParameter] = "1";
            if (!string.IsNullOrEmpty(claims) && claims.Length < 2048) props.Items["claims"] = claims;
            return Results.Challenge(props, [AuthSetup.OidcScheme]);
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
