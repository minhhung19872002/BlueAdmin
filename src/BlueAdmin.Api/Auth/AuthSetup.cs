using System.Security.Claims;
using BlueAdmin.Infrastructure;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using BlueID.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace BlueAdmin.Api.Auth;

/// <summary>BFF sign-in with BlueID (D1; BlueID docs/11 section 4).</summary>
public static class AuthSetup
{
    public const string CookieName = "__Host-ba";
    public const string OidcScheme = "blueid-oidc";
    public const string ReauthParameter = "reauth";
    public const string MfaParameter = "ba_mfa";
    private const string MfaAcr = "urn:blueid:acr:mfa";
    public const string TenantParameter = "ba_tid";
    public const string PartnerParameter = "ba_partner";

    /// <summary>Picks the cookie (the web) or BlueID's bearer scheme (scripts, A-009) per request.</summary>
    public const string AutoScheme = "ba-auto";

    /// <summary>The bearer token of an /api request, or null. Only /api takes one: pages and sign-in stay cookie-only.</summary>
    public static string? BearerOf(HttpRequest? request)
    {
        if (request is null || !request.Path.StartsWithSegments("/api")) return null;
        var header = request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.Ordinal) && header.Length > 7 ? header[7..].Trim() : null;
    }

    public static IServiceCollection AddBlueAdminAuth(this IServiceCollection services, BlueAdminOptions options)
    {
        var bid = options.BlueId;
        // No scheme for challenges: a call to /api without a session gets 401; only /signin sends the browser to BlueID.
        services.AddAuthentication(AutoScheme)
            .AddPolicyScheme(AutoScheme, "Cookie or BlueID bearer", o =>
                o.ForwardDefaultSelector = ctx => BearerOf(ctx.Request) is null ? CookieAuthenticationDefaults.AuthenticationScheme : BlueIdDefaults.Scheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = CookieName;
                o.Cookie.HttpOnly = true;
                o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.Path = "/";
                o.ExpireTimeSpan = ValkeyAdminSessionStore.Absolute;
                o.SlidingExpiration = false;
                o.Events.OnRedirectToLogin = ctx => ApiAware(ctx, 401, "unauthenticated");
                o.Events.OnRedirectToAccessDenied = ctx => ApiAware(ctx, 403, "forbidden");
                o.Events.OnValidatePrincipal = ValidatePrincipalAsync;
            })
            .AddOpenIdConnect(OidcScheme, o =>
            {
                o.Authority = bid.Issuer;
                o.ClientId = bid.ClientId;
                o.RequireHttpsMetadata = bid.RequireHttpsMetadata;
                o.ResponseType = OpenIdConnectResponseType.Code;
                o.ResponseMode = OpenIdConnectResponseMode.Query;
                o.UsePkce = true;
                o.MapInboundClaims = false;
                o.SaveTokens = false;
                o.GetClaimsFromUserInfoEndpoint = false;
                o.CallbackPath = "/signin-oidc";
                o.SignedOutCallbackPath = "/signout-callback-oidc";
                o.BackchannelHttpHandler = DependencyInjection.CreateHandler(bid.CaFile);
                o.TokenValidationParameters.NameClaimType = BaClaims.Name;
                o.ClaimActions.Remove("iat");
                o.ClaimActions.Remove("acr");
                o.Scope.Clear();
                foreach (var s in ("openid profile email offline_access " + bid.DirectoryScopes + " " + (bid.AdminScope ?? "")).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct())
                {
                    o.Scope.Add(s);
                }
                o.Events.OnRedirectToIdentityProvider = ctx =>
                {
                    // Contract 3.2: resource on authorize and token; the first token is the directory's (delegated, D4).
                    ctx.ProtocolMessage.SetParameter("resource", bid.DirectoryResource);
                    if (ctx.Properties.Items.ContainsKey(ReauthParameter))
                    {
                        // Sensitive action: force a fresh sign-in (OIDC max_age, request B-08); auth_time is checked on return.
                        ctx.ProtocolMessage.MaxAge = "0";
                        ctx.ProtocolMessage.Prompt = "login";
                    }
                    // Accepting a partner needs a session with MFA (contract 1.87).
                    if (ctx.Properties.Items.ContainsKey(MfaParameter)) ctx.ProtocolMessage.AcrValues = MfaAcr;
                    if (ctx.Properties.Items.ContainsKey(PartnerParameter) && ctx.Properties.Items.TryGetValue(TenantParameter, out var customer))
                    {
                        // A partner signs in at home and BlueID brings them back to the customer (contract 1.87).
                        ctx.ProtocolMessage.SetParameter("bid_tenant", customer);
                        ctx.ProtocolMessage.AcrValues = MfaAcr;
                    }
                    if (ctx.Properties.Items.TryGetValue("claims", out var claims) && claims is not null)
                    {
                        ctx.ProtocolMessage.SetParameter("claims", claims);
                    }
                    return Task.CompletedTask;
                };
                o.Events.OnPushAuthorization = ctx =>
                {
                    // BlueID advertises PAR (RFC 9126) and authenticates the client there as at the token endpoint (private_key_jwt).
                    var blueId = ctx.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<BlueIdOptions>>().Value;
                    ctx.ProtocolMessage.ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                    ctx.ProtocolMessage.ClientAssertion = BlueIdTokenClient.CreateAssertion(blueId, bid.Issuer);
                    ctx.HandleClientAuthentication();
                    return Task.CompletedTask;
                };
                o.Events.OnAuthorizationCodeReceived = ctx =>
                {
                    var blueId = ctx.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Options.IOptions<BlueIdOptions>>().Value;
                    ctx.TokenEndpointRequest!.ClientAssertionType = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer";
                    ctx.TokenEndpointRequest.ClientAssertion = BlueIdTokenClient.CreateAssertion(blueId, bid.Issuer);
                    ctx.TokenEndpointRequest.SetParameter("resource", bid.DirectoryResource);
                    return Task.CompletedTask;
                };
                o.Events.OnTokenValidated = OnTokenValidatedAsync;
                o.Events.OnRemoteFailure = ctx =>
                {
                    ctx.HandleResponse();
                    var error = ctx.Failure?.Message ?? "signin_failed";
                    ctx.Response.Redirect("/signin-error?code=" + Uri.EscapeDataString(error.Length > 120 ? error[..120] : error));
                    return Task.CompletedTask;
                };
            });
        return services;
    }

    private static Task ApiAware(RedirectContext<CookieAuthenticationOptions> ctx, int status, string code)
    {
        if (ctx.Request.Path.StartsWithSegments("/api"))
        {
            ctx.Response.StatusCode = status;
            return ctx.Response.WriteAsJsonAsync(new { code });
        }
        ctx.Response.Redirect(ctx.RedirectUri);
        return Task.CompletedTask;
    }

    private static async Task OnTokenValidatedAsync(TokenValidatedContext ctx)
    {
        var principal = ctx.Principal!;
        var services = ctx.HttpContext.RequestServices;
        var store = services.GetRequiredService<IAdminSessionStore>();
        var sub = principal.FindFirst(BaClaims.Sub)?.Value;
        var tid = principal.FindFirst(BaClaims.Tid)?.Value;
        if (sub is null || tid is null)
        {
            ctx.Fail("id_token_without_sub_or_tid");
            return;
        }

        if (ctx.Properties!.Items.ContainsKey(ReauthParameter))
        {
            // Re-authentication must be real: auth_time within the window (spec 8; we check, not only ask).
            var authTime = long.TryParse(principal.FindFirst(BaClaims.AuthTime)?.Value, out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : DateTimeOffset.MinValue;
            if (DateTimeOffset.UtcNow - authTime > TimeSpan.FromMinutes(5))
            {
                ctx.Fail("reauth_not_performed");
                return;
            }
            if (ctx.Properties.Items.TryGetValue(TenantParameter, out var before) && before != tid)
            {
                ctx.Fail("reauth_other_organization");
                return;
            }
        }

        var tokens = ctx.TokenEndpointResponse!;
        var session = new AdminSession
        {
            Id = Guid.NewGuid().ToString("N"),
            Sub = sub,
            TenantId = tid,
            BlueIdSid = principal.FindFirst(BaClaims.Sid)?.Value,
            RefreshToken = tokens.RefreshToken,
            IdToken = tokens.IdToken,
            AuthTime = long.TryParse(principal.FindFirst(BaClaims.AuthTime)?.Value, out var at) ? DateTimeOffset.FromUnixTimeSeconds(at) : DateTimeOffset.UtcNow,
            IssuedAt = long.TryParse(principal.FindFirst("iat")?.Value, out var iat) ? DateTimeOffset.FromUnixTimeSeconds(iat) : DateTimeOffset.UtcNow,
            CreatedAt = DateTimeOffset.UtcNow,
            LastSeenAt = DateTimeOffset.UtcNow,
        };
        var bid = services.GetRequiredService<Microsoft.Extensions.Options.IOptions<BlueAdminOptions>>().Value.BlueId;
        if (tokens.AccessToken is not null)
        {
            var expires = int.TryParse(tokens.ExpiresIn, out var e) ? e : 300;
            var scopes = string.Join(' ', (bid.DirectoryScopes + " " + (bid.AdminScope ?? "")).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct());
            session.Tokens[bid.DirectoryResource + " " + bid.DirectoryScopes] = new CachedToken { AccessToken = tokens.AccessToken, ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expires) };
            if (scopes != bid.DirectoryScopes) session.Tokens[bid.DirectoryResource + " " + scopes] = session.Tokens[bid.DirectoryResource + " " + bid.DirectoryScopes];
            if (!string.IsNullOrWhiteSpace(bid.AdminScope)) session.Tokens[bid.DirectoryResource + " " + bid.AdminScope] = session.Tokens[bid.DirectoryResource + " " + bid.DirectoryScopes];
        }
        await store.SaveAsync(session, ctx.HttpContext.RequestAborted);

        var identity = (ClaimsIdentity)principal.Identity!;
        identity.AddClaim(new Claim(BaClaims.SessionId, session.Id));
        // Array claims (bid_admin_roles, amr) arrive as one claim per element with MapInboundClaims = false; act stays raw JSON.
        await services.GetRequiredService<AdminRoleChanges>().NotifyByRolesAsync(tid, sub, [.. CurrentAdmin.ReadRoles(principal)], ctx.HttpContext.RequestAborted);
    }

    /// <summary>Every request: the server session exists and BlueID has not revoked the person or session (contract 7.5).</summary>
    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext ctx)
    {
        // The app's page is the same for everyone and shows nothing of the session; the /api calls it makes are checked here.
        if (ctx.HttpContext.GetEndpoint()?.Metadata.GetMetadata<StaticShell>() is not null) return;
        var services = ctx.HttpContext.RequestServices;
        var sessionId = ctx.Principal?.FindFirst(BaClaims.SessionId)?.Value;
        var store = services.GetRequiredService<IAdminSessionStore>();
        var session = sessionId is null ? null : await store.GetAsync(sessionId, ctx.HttpContext.RequestAborted);
        var revoked = session is null ? null : await services.GetRequiredService<IBlueIdRevocations>().CheckAsync(ctx.Principal!, ctx.HttpContext.RequestAborted);
        if (session is null || revoked is not null)
        {
            if (session is not null) await store.DeleteAsync(session.Id, CancellationToken.None);
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        // The organization's idle limit (A-063): a session left longer than that is over, as one past the platform's 60 minutes is.
        var idle = await services.GetRequiredService<BlueAdmin.Application.Features.Settings.IIdleTimeouts>().ForTenantAsync(session.TenantId, ctx.HttpContext.RequestAborted);
        if (DateTimeOffset.UtcNow - session.LastSeenAt > idle)
        {
            await store.DeleteAsync(session.Id, CancellationToken.None);
            ctx.RejectPrincipal();
            await ctx.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return;
        }
        if (DateTimeOffset.UtcNow - session.LastSeenAt > TimeSpan.FromMinutes(1))
        {
            // Read again under the lock: a refresh going on has a new refresh token, which this must not write over. When it holds the
            // lock, the next request marks the time.
            await using var held = await store.LockAsync(session.Id, TimeSpan.FromMilliseconds(40), CancellationToken.None);
            if (held is not null && await store.GetAsync(session.Id, CancellationToken.None) is { } now)
            {
                now.LastSeenAt = DateTimeOffset.UtcNow;
                await store.SaveAsync(now, CancellationToken.None);
                session = now;
            }
        }
        // Roles given or taken away since the sign-in (contract 1.85).
        if (await services.GetRequiredService<AdminRoleChanges>().SinceAsync(session) is { } roles)
        {
            var identity = ((ClaimsIdentity)ctx.Principal!.Identity!).Clone();
            foreach (var old in identity.FindAll(BaClaims.AdminRoles).ToList()) identity.RemoveClaim(old);
            identity.AddClaims(roles.Select(r => new Claim(BaClaims.AdminRoles, r)));
            ctx.ReplacePrincipal(new ClaimsPrincipal(identity));
        }
    }
}

/// <summary>Marks the endpoints that send the web app's static page: they never read who is asking, so the session store is not needed.</summary>
public sealed class StaticShell
{
    public static readonly StaticShell Instance = new();
}
