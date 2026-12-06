using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace BlueAdmin.Api.Auth;

/// <summary>OIDC Back-Channel Logout 1.0 (BlueID contract 6): ends the BlueAdmin sessions of the BlueID session.</summary>
public static class BackchannelLogout
{
    public static IEndpointRouteBuilder MapBackchannelLogout(this IEndpointRouteBuilder app)
    {
        app.MapPost("/blueid/backchannel-logout", async (HttpContext ctx, IOptions<BlueAdminOptions> options,
            ConfigurationManager<OpenIdConnectConfiguration> metadata, IAdminSessionStore sessions) =>
        {
            var form = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var token = form["logout_token"].ToString();
            if (string.IsNullOrEmpty(token)) return Results.BadRequest();
            var config = await metadata.GetConfigurationAsync(ctx.RequestAborted);
            var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
            {
                ValidIssuer = options.Value.BlueId.Issuer,
                ValidAudience = options.Value.BlueId.ClientId,
                IssuerSigningKeys = config.SigningKeys,
                ValidTypes = ["logout+jwt"],
                ClockSkew = TimeSpan.FromSeconds(60),
            });
            if (!result.IsValid) return Results.BadRequest();
            var jwt = (JsonWebToken)result.SecurityToken;
            if (!jwt.TryGetPayloadValue<object>("events", out _) || jwt.TryGetPayloadValue<object>("nonce", out _)) return Results.BadRequest();
            if (jwt.TryGetPayloadValue<string>("sid", out var sid) && !string.IsNullOrEmpty(sid))
            {
                await sessions.DeleteByBlueIdSidAsync(sid, ctx.RequestAborted);
            }
            else if (jwt.TryGetPayloadValue<string>("sub", out var sub))
            {
                await sessions.DeleteBySubAsync(sub, ctx.RequestAborted);
            }
            ctx.Response.Headers.CacheControl = "no-store";
            return Results.Ok();
        }).AllowAnonymous().DisableAntiforgery();
        return app;
    }
}
