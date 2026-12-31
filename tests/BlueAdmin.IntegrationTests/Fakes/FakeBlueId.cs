using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>
/// Test-only BlueID following contract 1.21 where BlueAdmin uses it: discovery, JWKS, authorize (code + PKCE S256, resource),
/// token (authorization_code, refresh_token with rotation and reuse detection, private_key_jwt with typ client-authentication+jwt),
/// /directory/v1 (users, licenses, groups, domains, tenant, orgUnits) with tenant isolation and admin checks. Behaviour of the
/// pending requests is switchable: B-04 (product resources for blueadmin), B-05 (claim bid_admin_roles).
/// </summary>
public sealed class FakeBlueId : IAsyncDisposable
{
    public const string ClientId = "blueadmin";

    public FakePartners Partners { get; } = new();

    /// <summary>Groups whose owners were read at /admin/v1.</summary>
    public ConcurrentQueue<string> OwnerReads { get; } = new();

    /// <summary>A BlueID before contract 1.90: hasOwner, withoutLicense, and office, phone and country of a new person, are ignored without a word.</summary>
    public bool Before190 { get; set; }

    /// <summary>People given out by GET /directory/v1/users.</summary>
    public int UsersHandedOut { get; set; }

    /// <summary>A BlueID before contract 1.88: /admin/v1 does not tell who manages whom.</summary>
    public bool NoManagersInAdminApi { get; set; }

    /// <summary>A BlueID before contract 1.86: admin roles go to people only.</summary>
    public bool NoRoleGroups { get; set; }

    /// <summary>As a BlueID before contract 1.84: the kind COLLABORATION is unknown.</summary>
    public bool NoCollaborationGroups { get; set; }

    private WebApplication? _app;
    private readonly ECDsa _signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    // Security events are signed with RSA, as BlueID does (contract 7.1).
    private readonly RSA _eventKey = RSA.Create(2048);
    private readonly ConcurrentDictionary<string, long> _eventSeqs = new();
    private readonly ConcurrentDictionary<string, CodeGrant> _codes = new();
    private readonly ConcurrentDictionary<string, Dictionary<string, Microsoft.Extensions.Primitives.StringValues>> _pushed = new();
    private readonly ConcurrentDictionary<string, RefreshGrant> _refresh = new();
    private readonly ConcurrentDictionary<string, bool> _assertionJtis = new();
    private readonly ConcurrentDictionary<string, bool> _revokedSessions = new();

    public FakeDirectoryData Data { get; } = new();
    public string Issuer { get; private set; } = "";
    public string DirectoryResource => Issuer.TrimEnd('/') + "/directory";

    /// <summary>BlueAdmin client's public key (the private key is given to BlueAdmin).</summary>
    public ECDsa ClientKey { get; } = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string ClientKeyPem => ClientKey.ExportPkcs8PrivateKeyPem();

    /// <summary>The person the authorize endpoint signs in (no login UI in the fake).</summary>
    public string? NextUserUpn { get; set; }

    /// <summary>Request B-04: may blueadmin obtain tokens for product resources?</summary>
    public bool ProductTokensAllowed { get; set; } = true;

    /// <summary>OAuth error for a refresh asking for a product resource, as BlueID dev answers <c>blueadmin</c> today (seen on the wire: invalid_grant).</summary>
    public string? ProductTokenRefusal { get; set; }

    /// <summary>Answer a product refresh with a token of the directory, as BlueID dev 1.23 does when the refresh has no scope (seen on the wire).</summary>
    public bool ProductRefreshGivesDirectoryToken { get; set; }

    /// <summary>Request B-05: emit bid_admin_roles in tokens?</summary>
    public bool EmitAdminRoles { get; set; } = true;

    /// <summary>Request B-06 (contract 1.23, 3.5): client-credentials tokens of blueadmin for products' resources; off = contract 1.21.</summary>
    public bool AppTokensForProducts { get; set; } = true;

    /// <summary>Request B-09 (contract 1.23, section 2): what <c>GET /health/status</c> answers.</summary>
    public string HealthStatus { get; set; } = "healthy";

    /// <summary>The tenant of blueadmin's own client: an app token without <c>tenant</c> is of this tenant and has no roles (seen on BlueID dev 1.23).</summary>
    public const string PlatformTenantId = "00000000-0000-0000-0000-0000000000f0";

    public List<string> AppTokenRequests { get; } = [];

    /// <summary>Reads of <c>/internal/v1/tenants</c> (incremented with <see cref="Interlocked"/>).</summary>
#pragma warning disable CA1051 // a counter the fake API increments atomically
    public int TenantListReads;
#pragma warning restore CA1051

    /// <summary>BlueID stopped behind its proxy: every request gets the proxy's 502 page (HTML, not JSON), as Caddy answers.</summary>
    public bool Down { get; set; }

    /// <summary>Age of <c>auth_time</c> in issued sign-ins, to test sensitive actions (tests set it, then reset to zero).</summary>
    public TimeSpan AuthAge { get; set; } = TimeSpan.Zero;

    /// <summary>Product resources with their delegated admin scope (request B-04).</summary>
    public Dictionary<string, string> ProductResources { get; } = [];

    /// <summary>Called after a license change (stands for the BlueID event user.license_changed to products).</summary>
    public event Action<FakeUser, string, bool>? LicenseChanged;

    public List<string> AuthorizeRequests { get; } = [];

    private int _unavailableDomainReads;

    /// <summary>How long a user action (disable, enable, …) takes to answer after BlueID has made the change.</summary>
    public TimeSpan UserActionDelay { get; set; }

    /// <summary>GET /admin/v1/me/admin-access calls answered.</summary>
    public int AdminAccessCalls { get; set; }

    /// <summary>How long a product token takes to come back after the presented refresh token was already used up (rotated).</summary>
    public TimeSpan ProductTokenDelay { get; set; }

    /// <summary>How long <c>GET /directory/v1/domains</c> takes, as a BlueID that has just started (first requests are slow).</summary>
    public TimeSpan DomainReadDelay { get; set; }

    /// <summary>Answer the next <paramref name="count"/> <c>GET /directory/v1/domains</c> with 503, as a BlueID that is still starting up.</summary>
    public void FailNextDomainReads(int count) => Interlocked.Exchange(ref _unavailableDomainReads, count);

    internal bool TakeDomainReadFailure()
    {
        if (Interlocked.Decrement(ref _unavailableDomainReads) >= 0) return true;
        Interlocked.Exchange(ref _unavailableDomainReads, 0);
        return false;
    }
    private int _tokenRequests;

    public int TokenRequests => _tokenRequests;

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        _app = builder.Build();
        Map(_app);
        await _app.StartAsync();
        var address = _app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        Issuer = address.TrimEnd('/') + "/";
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null) await _app.DisposeAsync();
        _signingKey.Dispose();
        _eventKey.Dispose();
        ClientKey.Dispose();
    }

    /// <summary>
    /// A security event token as BlueID sends one (contract 7.1): <c>secevent+jwt</c>, RS256, one event, no <c>exp</c>. The sequence number
    /// grows by subject unless one is given; <paramref name="key"/> signs with somebody else's key under BlueID's key id.
    /// </summary>
    public string SecurityEvent(string type, string subjectType, string subjectId, string tenantId, object payload, string audience,
        DateTimeOffset? toe = null, long? seq = null, string? jti = null, RSA? key = null, string? issuer = null, string tokenType = "secevent+jwt")
    {
        var number = seq ?? _eventSeqs.AddOrUpdate(subjectType + ":" + subjectId, 1, (_, n) => n + 1);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer ?? Issuer,
            Audience = audience,
            IssuedAt = DateTime.UtcNow,
            TokenType = tokenType,
            SigningCredentials = new SigningCredentials(new RsaSecurityKey(key ?? _eventKey) { KeyId = "fake-rsa-1", CryptoProviderFactory = new CryptoProviderFactory { CacheSignatureProviders = false } }, SecurityAlgorithms.RsaSha256),
            Claims = new Dictionary<string, object>
            {
                ["jti"] = jti ?? Guid.NewGuid().ToString("D"),
                ["toe"] = (toe ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds(),
                ["txn"] = Guid.NewGuid().ToString("N"),
                ["sub_id"] = new Dictionary<string, object> { ["format"] = "opaque", ["id"] = subjectId },
                ["tid"] = tenantId,
                ["bid_subject_type"] = subjectType,
                ["bid_seq"] = number,
                ["events"] = new Dictionary<string, object> { ["urn:blueid:event:" + type + ":v1"] = JsonSerializer.SerializeToElement(payload) },
            },
        };
        return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(descriptor);
    }

    private sealed record CodeGrant(string UserId, string RedirectUri, string Challenge, string Resource, string Scope, string? Nonce, string Sid, long AuthTime, DateTimeOffset Expires);

    private sealed record RefreshGrant(string UserId, string Sid, string Scope, long AuthTime, string Chain);

    private ECDsaSecurityKey Key => new(_signingKey) { KeyId = "fake-1" };

    private void Map(WebApplication app)
    {
        app.Use(async (ctx, next) =>
        {
            if (!Down)
            {
                await next(ctx);
                return;
            }
            ctx.Response.StatusCode = 502;
            ctx.Response.ContentType = "text/html";
            await ctx.Response.WriteAsync("<html><body>502 Bad Gateway</body></html>");
        });
        app.MapGet("/.well-known/openid-configuration", () => Results.Json(new
        {
            issuer = Issuer,
            authorization_endpoint = Issuer + "connect/authorize",
            token_endpoint = Issuer + "connect/token",
            // As BlueID: pushed authorization requests (RFC 9126), with client authentication like the token endpoint.
            pushed_authorization_request_endpoint = Issuer + "connect/par",
            end_session_endpoint = Issuer + "connect/logout",
            jwks_uri = Issuer + ".well-known/jwks.json",
            response_types_supported = new[] { "code" },
            subject_types_supported = new[] { "public" },
            id_token_signing_alg_values_supported = new[] { "ES256", "RS256" },
            code_challenge_methods_supported = new[] { "S256" },
            token_endpoint_auth_methods_supported = new[] { "private_key_jwt" },
            acr_values_supported = new[] { "urn:blueid:acr:1fa", "urn:blueid:acr:mfa", "urn:blueid:acr:phr" },
        }));
        app.MapGet("/.well-known/jwks.json", () =>
        {
            var jwk = JsonWebKeyConverter.ConvertFromECDsaSecurityKey(Key);
            var rsa = _eventKey.ExportParameters(false);
            return Results.Json(new
            {
                keys = new object[]
                {
                    new { kty = jwk.Kty, crv = jwk.Crv, x = jwk.X, y = jwk.Y, kid = jwk.Kid, use = "sig", alg = "ES256" },
                    new { kty = "RSA", n = Base64UrlEncoder.Encode(rsa.Modulus), e = Base64UrlEncoder.Encode(rsa.Exponent), kid = "fake-rsa-1", use = "sig", alg = "RS256" },
                },
            });
        });
        app.MapGet("/health/status", () => Results.Json(
            new { status = HealthStatus, components = new[] { new { name = "sign-in", status = HealthStatus }, new { name = "database", status = "healthy" } } },
            statusCode: HealthStatus == "unhealthy" ? 503 : 200));
        app.MapGet("/connect/authorize", Authorize);
        app.MapPost("/connect/token", (Delegate)TokenAsync);
        app.MapPost("/connect/par", (Delegate)PushAsync);
        app.MapGet("/connect/logout", () => Results.Ok());
        FakeDirectoryApi.Map(app, this);
        FakeAdminApi.Map(app, this);
    }

    private async Task<IResult> PushAsync(HttpContext ctx)
    {
        var form = await ctx.Request.ReadFormAsync();
        if (form["client_id"] != ClientId) return TokenError("invalid_client", 401);
        if (!await ValidAssertionAsync(form["client_assertion"].ToString(), form["client_assertion_type"].ToString())) return TokenError("invalid_client", 401);
        var parameters = form.Where(f => f.Key is not ("client_assertion" or "client_assertion_type"))
            .ToDictionary(f => f.Key, f => f.Value);
        var uri = "urn:ietf:params:oauth:request_uri:" + Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _pushed[uri] = parameters;
        return Results.Json(new { request_uri = uri, expires_in = 60 }, statusCode: 201);
    }

    private IResult Authorize(HttpContext ctx)
    {
        var q = ctx.Request.Query;
        if (q["request_uri"].ToString() is { Length: > 0 } requestUri)
        {
            if (!_pushed.TryRemove(requestUri, out var pushed) || q["client_id"] != ClientId) return Results.BadRequest("invalid_request_uri");
            q = new QueryCollection(pushed);
        }
        AuthorizeRequests.Add(QueryString.Create(q.SelectMany(p => p.Value.Select(v => new KeyValuePair<string, string?>(p.Key, v)))).Value ?? "");
        if (q["client_id"] != ClientId) return Results.BadRequest("unknown client");
        var redirect = q["redirect_uri"].ToString();
        if (q["code_challenge_method"] != "S256" || string.IsNullOrEmpty(q["code_challenge"])) return Error(redirect, q["state"], "invalid_request");
        var resource = q["resource"].ToString();
        if (string.IsNullOrEmpty(resource)) return Error(redirect, q["state"], "invalid_target");
        var user = NextUserUpn is null ? null : Data.Users.Values.FirstOrDefault(u => string.Equals(u.Upn, NextUserUpn, StringComparison.OrdinalIgnoreCase));
        if (user is null || !user.AccountEnabled || user.DeletedAt is not null) return Error(redirect, q["state"], "access_denied");
        var code = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        var sid = Guid.NewGuid().ToString("D");
        _codes[code] = new CodeGrant(user.Id, redirect, q["code_challenge"]!, resource, q["scope"].ToString(), q["nonce"], sid,
            (DateTimeOffset.UtcNow - AuthAge).ToUnixTimeSeconds(), DateTimeOffset.UtcNow.AddSeconds(60));
        user.LastSignInAt = DateTimeOffset.UtcNow;
        return Results.Redirect(redirect + "?code=" + code + "&state=" + Uri.EscapeDataString(q["state"].ToString()) + "&iss=" + Uri.EscapeDataString(Issuer));
    }

    private static IResult Error(string redirect, string? state, string error) =>
        Results.Redirect(redirect + "?error=" + error + "&state=" + Uri.EscapeDataString(state ?? ""));

    private static IResult TokenError(string error, int status = 400) => Results.Json(new { error }, statusCode: status);

    private async Task<IResult> TokenAsync(HttpContext ctx)
    {
        Interlocked.Increment(ref _tokenRequests);
        var form = await ctx.Request.ReadFormAsync();
        if (!await ValidAssertionAsync(form["client_assertion"].ToString(), form["client_assertion_type"].ToString())) return TokenError("invalid_client", 401);
        var grant = form["grant_type"].ToString();
        var resource = form["resource"].ToString();
        if (grant == "authorization_code")
        {
            if (!_codes.TryRemove(form["code"].ToString(), out var code) || code.Expires < DateTimeOffset.UtcNow) return TokenError("invalid_grant");
            var verifier = form["code_verifier"].ToString();
            var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
            if (challenge != code.Challenge || form["redirect_uri"] != code.RedirectUri) return TokenError("invalid_grant");
            if (!string.IsNullOrEmpty(resource) && resource != code.Resource) return TokenError("invalid_target");
            var user = Data.Users[code.UserId];
            var chain = Guid.NewGuid().ToString("N");
            var refresh = NewRefresh(new RefreshGrant(user.Id, code.Sid, code.Scope, code.AuthTime, chain));
            return Results.Json(new
            {
                access_token = AccessToken(user, code.Resource, ResourceScopes(code.Scope, code.Resource), code.Sid, code.AuthTime),
                token_type = "Bearer",
                expires_in = 900,
                refresh_token = refresh,
                id_token = IdToken(user, code.Nonce, code.Sid, code.AuthTime),
            });
        }
        if (grant == "refresh_token")
        {
            var presented = form["refresh_token"].ToString();
            if (!_refresh.TryRemove(presented, out var old))
            {
                // Reuse of a rotated refresh token revokes the whole chain (contract 4).
                foreach (var kv in _refresh.Where(kv => kv.Value.Chain == ChainOf(presented)).ToList()) _refresh.TryRemove(kv.Key, out _);
                return TokenError("invalid_grant");
            }
            _used[presented] = old.Chain;
            if (_revokedSessions.ContainsKey(old.Sid)) return TokenError("invalid_grant");
            var user = Data.Users[old.UserId];
            if (!user.AccountEnabled || user.DeletedAt is not null) return TokenError("invalid_grant");
            var scope = form["scope"].ToString();
            if (resource != DirectoryResource && ProductTokenRefusal is { } refusal)
            {
                _refresh[presented] = old; // refused, not consumed: the session's refresh token still works
                _used.TryRemove(presented, out _);
                return TokenError(refusal);
            }
            if (resource != DirectoryResource && ProductRefreshGivesDirectoryToken)
            {
                resource = DirectoryResource;
                scope = "directory.read directory.readwrite";
            }
            else if (resource != DirectoryResource)
            {
                if (!ProductTokensAllowed || !ProductResources.TryGetValue(resource, out var productScope)) return TokenError("invalid_target");
                if (!string.IsNullOrEmpty(scope) && scope.Split(' ').Any(s => s != productScope)) return TokenError("invalid_scope");
                scope = productScope;
            }
            else
            {
                var allowed = new[] { "directory.read", "directory.readwrite", "admin.read", "admin.readwrite" };
                if (!string.IsNullOrEmpty(scope) && scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(s => !allowed.Contains(s))) return TokenError("invalid_scope");
                if (string.IsNullOrEmpty(scope)) scope = "directory.read directory.readwrite";
            }
            var refresh = NewRefresh(old);
            if (resource != DirectoryResource && ProductTokenDelay > TimeSpan.Zero) await Task.Delay(ProductTokenDelay);
            return Results.Json(new
            {
                access_token = AccessToken(user, resource, scope, old.Sid, old.AuthTime),
                token_type = "Bearer",
                expires_in = 900,
                refresh_token = refresh,
            });
        }
        if (grant == "urn:ietf:params:oauth:grant-type:token-exchange")
        {
            // Contract 1.31, 3.5 and 9: BlueAdmin's built-in exchange of a token of its own first-party apps, reserved scopes only.
            Interlocked.Increment(ref _exchanges);
            var subject = await ValidateAccessTokenAsync("Bearer " + form["subject_token"], AdminResource);
            if (subject is null || form["subject_token_type"] != "urn:ietf:params:oauth:token-type:access_token") return TokenError("invalid_grant");
            var subjectClient = subject.TryGetClaim("client_id", out var sc) ? sc.Value : "";
            if (subjectClient != CliClientId && subjectClient != ClientId) return TokenError("invalid_grant");
            var user = Data.Users[subject.Subject];
            if (!user.AccountEnabled || user.DeletedAt is not null) return TokenError("invalid_grant");
            var scope = form["scope"].ToString();
            var asked = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (resource == DirectoryResource)
            {
                var allowed = ExchangeDirectoryScopes ? new[] { "admin.read", "admin.readwrite", "directory.read", "directory.readwrite" } : new[] { "admin.read", "admin.readwrite" };
                if (asked.Length == 0 || asked.Any(x => !allowed.Contains(x))) return TokenError("invalid_scope");
            }
            else
            {
                if (!ProductResources.TryGetValue(resource, out var productScope)) return TokenError("invalid_target");
                if (asked.Any(x => x != productScope)) return TokenError("invalid_scope");
                scope = productScope;
            }
            var authTime = subject.TryGetClaim("auth_time", out var at) ? long.Parse(at.Value, System.Globalization.CultureInfo.InvariantCulture) : 0;
            return Results.Json(new
            {
                access_token = AccessToken(user, resource, scope, subject.TryGetClaim("sid", out var sid) ? sid.Value : "", authTime),
                token_type = "Bearer",
                expires_in = 900,
            });
        }
        if (grant == "client_credentials")
        {
            var scope = form["scope"].ToString();
            var tenant = form["tenant"].ToString();
            lock (AppTokenRequests) AppTokenRequests.Add($"{resource}|{scope}|{tenant}");
            var claims = new Dictionary<string, object> { ["sub"] = ClientId, ["idtyp"] = "app", ["client_id"] = ClientId, ["ver"] = "1.0", ["tid"] = PlatformTenantId };
            if (!string.IsNullOrEmpty(tenant))
            {
                if (!Data.Tenants.ContainsKey(tenant)) return TokenError("unauthorized_client");
                claims["tid"] = tenant;
            }
            if (resource == DirectoryResource)
            {
                // Contract 3.3/3.5: directory.read.all / directory.delta with a tenant, internal.tenants.read without.
                var allowed = string.IsNullOrEmpty(tenant) ? new[] { "internal.tenants.read" } : Data.OwnerClaimsSupported ? new[] { "directory.read.all", "directory.delta", "directory.groups.owner_claims" } : ["directory.read.all", "directory.delta"];
                var asked = scope.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (asked.Length == 0 || asked.Any(s => !allowed.Contains(s))) return TokenError(string.IsNullOrEmpty(tenant) ? "invalid_scope" : "invalid_request");
                claims["scp"] = scope;
            }
            else if (AppTokensForProducts && ProductResources.ContainsKey(resource))
            {
                // Contract 3.5: no scope at all; the role comes only with a tenant.
                if (!string.IsNullOrEmpty(scope)) return TokenError("invalid_request");
                if (!string.IsNullOrEmpty(tenant)) claims["roles"] = new[] { "AdminCenter.Read" };
            }
            else
            {
                return TokenError("invalid_target");
            }
            return Results.Json(new { access_token = Sign(claims, resource, "at+jwt"), token_type = "Bearer", expires_in = 900 });
        }
        return TokenError("unsupported_grant_type");
    }

    private readonly ConcurrentDictionary<string, string> _used = new();

    private string? ChainOf(string token) => _used.TryGetValue(token, out var chain) ? chain : null;

    private string NewRefresh(RefreshGrant grant)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _refresh[token] = grant;
        return token;
    }

    /// <summary>Ends a BlueID session (refresh tokens of it stop working).</summary>
    public void RevokeSession(string sid) => _revokedSessions[sid] = true;

    /// <summary>Ends every session of a person (POST /admin/v1/users/{id}/revoke-sessions); the number of sessions ended.</summary>
    public int RevokeUserSessions(string userId)
    {
        var sids = _refresh.Values.Where(g => g.UserId == userId).Select(g => g.Sid).Distinct().ToList();
        foreach (var sid in sids) RevokeSession(sid);
        return sids.Count;
    }

    /// <summary>Token policy of each tenant (GET|PUT /admin/v1/policies/tokens).</summary>
    public ConcurrentDictionary<string, (int? Access, int? Refresh)> TokenPolicies { get; } = new();

    /// <summary>Password and MFA policies per tenant (/admin/v1/policies/password|mfa, contract 1.23): "tid/kind" → JSON object.</summary>
    public ConcurrentDictionary<string, System.Text.Json.Nodes.JsonObject> Policies { get; } = new();

    /// <summary>Version of each tenant's group policy (contract 1.28 ETag).</summary>
    public ConcurrentDictionary<string, int> GroupPolicyVersions { get; } = new();

    /// <summary>Last renewal of each group (contract 1.28).</summary>
    public ConcurrentDictionary<string, DateTimeOffset> GroupRenewals { get; } = new();

    /// <summary>SCIM clients and sync agents (contract 4.4) and federated identity providers (4.3) per tenant, as BlueID returns them.</summary>
    public ConcurrentDictionary<string, System.Text.Json.Nodes.JsonArray> ProvisioningClients { get; } = new();
    public ConcurrentDictionary<string, System.Text.Json.Nodes.JsonArray> IdentityProviders { get; } = new();

    /// <summary>GET /admin/v1/connection-health (contract 1.73), per tenant.</summary>
    public ConcurrentDictionary<string, System.Text.Json.Nodes.JsonArray> ConnectionProblems { get; } = new();

    /// <summary>Enterprise apps (contract 4.5): SAML apps and OIDC apps of each tenant, by id.</summary>
    public ConcurrentDictionary<string, FakeEnterpriseApp> EnterpriseApps { get; } = new();

    /// <summary>Apps other publishers registered: clientId → (application id, name, publisher, multi-tenant).</summary>
    public ConcurrentDictionary<string, (string Id, string Name, string Publisher, bool MultiTenant)> PublisherApps { get; } = new(StringComparer.Ordinal)
    {
        ["partner-crm"] = ("6f1c0000-0000-4000-8000-000000000001", "Partner CRM", "Partner Co", true),
        ["single-tenant-tool"] = ("6f1c0000-0000-4000-8000-000000000002", "Their tool", "Other Co", false),
    };

    /// <summary>Tenant → application id → added at.</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, DateTimeOffset>> ExternalApps { get; } = new();

    /// <summary>Consent id → (tenant, application id, user id or null for the organization, scopes, granted at).</summary>
    public ConcurrentDictionary<string, (string TenantId, string ApplicationId, string? UserId, string[] Scopes, DateTimeOffset GrantedAt)> Consents { get; } = new();

    /// <summary>
    /// The platform's app catalog (contract 1.35, B-30): clientId → the approved listing. Partner CRM is listed by a verified publisher; an
    /// unverified look-alike shows the reviewer's flag.
    /// </summary>
    public ConcurrentDictionary<string, (string Description, string Category, string? Domain, bool Verified, string[] Scopes, string[] AdminScopes)> Catalog { get; } = new(StringComparer.Ordinal)
    {
        ["partner-crm"] = ("Customers, deals and quotes for small teams.", "SALES", "partner.example", true, ["openid", "profile", "directory.read"], ["directory.read"]),
    };

    /// <summary>A first-party platform app (a Blue product): it cannot be blocked (contract 1.34, B-29).</summary>
    public const string FirstPartyAppId = "6f1c0000-0000-4000-8000-0000000000b1";

    /// <summary>Tenant → application id → blocked (contract 1.34, B-29).</summary>
    public ConcurrentDictionary<string, ConcurrentDictionary<string, (DateTimeOffset At, string By, string? Reason)>> BlockedApps { get; } = new();

    /// <summary>Admin consent requests (contract 1.33, B-28), as people send them from BlueID's consent page.</summary>
    public ConcurrentDictionary<string, FakeConsentRequest> ConsentRequests { get; } = new();

    /// <summary>A person asks for an app's scopes; one pending request per person and app (a new one merges scopes, keeps the new reason).</summary>
    public FakeConsentRequest RequestConsent(FakeUser user, string applicationId, string[] scopes, string reason)
    {
        var pending = ConsentRequests.Values.FirstOrDefault(r => r.TenantId == user.TenantId && r.ApplicationId == applicationId && r.UserId == user.Id && r.Status == "PENDING");
        if (pending is not null)
        {
            pending.Scopes = pending.Scopes.Union(scopes, StringComparer.Ordinal).ToArray();
            pending.Reason = reason;
            return pending;
        }
        var request = new FakeConsentRequest { Id = Guid.NewGuid().ToString(), TenantId = user.TenantId, ApplicationId = applicationId, UserId = user.Id, Scopes = scopes, Reason = reason, RequestedAt = DateTimeOffset.UtcNow };
        ConsentRequests[request.Id] = request;
        return request;
    }

    /// <summary>Tenant → SAML IdP signing certificates (thumbprint, notAfter, active); rotation adds an active one (contract 4.5).</summary>
    public ConcurrentDictionary<string, List<(string Thumbprint, DateTimeOffset NotAfter, bool Active)>> SamlCertificates { get; } = new();

    public int RefreshTokenReuseCount => _used.Count;

    private static string ResourceScopes(string scope, string resource) =>
        string.Join(' ', scope.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(s => s.StartsWith("directory.", StringComparison.Ordinal) || s.StartsWith("admin.", StringComparison.Ordinal) || s.EndsWith(".admin", StringComparison.Ordinal)));

    private async Task<bool> ValidAssertionAsync(string assertion, string type)
    {
        if (type != "urn:ietf:params:oauth:client-assertion-type:jwt-bearer" || string.IsNullOrEmpty(assertion)) return false;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(assertion, new TokenValidationParameters
        {
            ValidIssuer = ClientId,
            ValidAudiences = [Issuer, Issuer + "connect/token"],
            IssuerSigningKey = new ECDsaSecurityKey(ClientKey),
            ValidTypes = ["client-authentication+jwt"],
            ValidateLifetime = true,
            TryAllIssuerSigningKeys = true,
        });
        if (!result.IsValid) return false;
        var jwt = (JsonWebToken)result.SecurityToken;
        if (jwt.Subject != ClientId) return false;
        return _assertionJtis.TryAdd(jwt.Id, true);
    }

    /// <summary>BlueAdmin's own resource (the fixture's <c>BlueId:Resource</c>) and its command-line client (contract 1.31).</summary>
    public const string AdminResource = "https://api.admin.blue.test";
    public const string CliClientId = "blueadmin-cli";

    /// <summary>On as in BlueID 1.32 (B-27): the built-in exchange also gives directory.read/readwrite. Off = a BlueID that refuses them.</summary>
    public bool ExchangeDirectoryScopes { get; set; } = true;

    private int _exchanges;
    public int ExchangeCount => _exchanges;

    /// <summary>What the device grant gives a script: the person's token for BlueAdmin, from <paramref name="clientId"/>.</summary>
    public string ScriptToken(FakeUser user, string clientId = CliClientId, string scope = "admin.center", string idtyp = "user")
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id, ["tid"] = user.TenantId, ["idtyp"] = idtyp, ["acct"] = "member", ["sid"] = "cli-" + user.Id,
            ["auth_time"] = (DateTimeOffset.UtcNow - AuthAge).ToUnixTimeSeconds(), ["amr"] = new[] { "pwd", "mfa" }, ["client_id"] = clientId,
            ["scp"] = scope, ["scope"] = "openid offline_access " + scope, ["ver"] = "1.0",
        };
        if (EmitAdminRoles) claims["bid_admin_roles"] = user.AdminRoles.ToArray();
        return Sign(claims, AdminResource, "at+jwt");
    }

    /// <summary>What a Blue product's server gets by exchanging its member's token for BlueAdmin's <c>launcher.read</c> (contract 1.38, 3.5).</summary>
    public string LauncherToken(FakeUser user, string scope = "launcher.read", string acct = "member", string productClient = "bluemail-web")
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id, ["tid"] = user.TenantId, ["idtyp"] = "user", ["acct"] = acct, ["sid"] = "mail-" + user.Id,
            ["amr"] = new[] { "pwd" }, ["client_id"] = productClient, ["act"] = new Dictionary<string, object> { ["client_id"] = productClient },
            ["scp"] = scope, ["ver"] = "1.0",
        };
        return Sign(claims, AdminResource, "at+jwt");
    }

    public string AccessToken(FakeUser user, string resource, string scope, string sid, long authTime)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id, ["tid"] = user.TenantId, ["idtyp"] = "user", ["acct"] = "member", ["sid"] = sid, ["auth_time"] = authTime,
            ["amr"] = new[] { "pwd" }, ["acr"] = "urn:blueid:acr:1fa", ["client_id"] = ClientId, ["scp"] = scope, ["scope"] = scope,
            ["name"] = user.DisplayName, ["preferred_username"] = user.Upn, ["email"] = user.Upn, ["locale"] = user.Locale,
            ["zoneinfo"] = user.TimeZone, ["ver"] = "1.0",
            ["lic"] = user.Licenses.ToArray(),
            ["roles"] = user.AppRoles.TryGetValue(resource, out var r) ? r.ToArray() : Array.Empty<string>(),
        };
        if (EmitAdminRoles) claims["bid_admin_roles"] = user.AdminRoles.ToArray();
        return Sign(claims, resource, "at+jwt");
    }

    private string IdToken(FakeUser user, string? nonce, string sid, long authTime)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = user.Id, ["tid"] = user.TenantId, ["sid"] = sid, ["auth_time"] = authTime, ["acct"] = "member",
            ["name"] = user.DisplayName, ["preferred_username"] = user.Upn, ["email"] = user.Upn, ["locale"] = user.Locale,
            ["zoneinfo"] = user.TimeZone, ["amr"] = new[] { "pwd" }, ["ver"] = "1.0",
        };
        if (nonce is not null) claims["nonce"] = nonce;
        if (user.Partner is { } p)
        {
            claims["acct"] = "partner";
            claims["bid_partner"] = new Dictionary<string, object> { ["id"] = p.Id, ["tid"] = p.TenantId, ["name"] = p.Name, ["sub"] = "home-" + user.Id };
        }
        if (EmitAdminRoles) claims["bid_admin_roles"] = user.AdminRoles.ToArray();
        return Sign(claims, ClientId, "JWT");
    }

    private string Sign(Dictionary<string, object> claims, string audience, string typ) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Claims = claims,
            IssuedAt = DateTime.UtcNow,
            NotBefore = DateTime.UtcNow.AddSeconds(-5),
            Expires = DateTime.UtcNow.AddMinutes(15),
            TokenType = typ,
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.EcdsaSha256),
            AdditionalHeaderClaims = new Dictionary<string, object>(),
        });

    /// <summary>Validates an access token the fake issued (used by the fake directory and fake products).</summary>
    public async Task<JsonWebToken?> ValidateAccessTokenAsync(string? authorization, string audience)
    {
        if (authorization is null || !authorization.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(authorization[7..], new TokenValidationParameters
        {
            ValidIssuer = Issuer,
            ValidAudience = audience,
            IssuerSigningKey = Key,
            ValidTypes = ["at+jwt"],
        });
        if (!result.IsValid) return null;
        var jwt = (JsonWebToken)result.SecurityToken;
        return jwt.TryGetClaim("sid", out var sid) && _revokedSessions.ContainsKey(sid.Value) ? null : jwt;
    }

    internal void RaiseLicenseChanged(FakeUser user, string sku, bool added) => LicenseChanged?.Invoke(user, sku, added);

    public static string[] Values(JsonWebToken jwt, string claim) =>
        jwt.TryGetPayloadValue<JsonElement>(claim, out var e) && e.ValueKind == JsonValueKind.Array
            ? e.EnumerateArray().Select(x => x.GetString()!).ToArray()
            : jwt.TryGetPayloadValue<string>(claim, out var s) ? [s] : [];
}

/// <summary>An enterprise app of the fake BlueID (contract 4.5).</summary>
/// <summary>A publisher's catalog listing (contract 1.35, B-30) and the platform's review of it.</summary>
public sealed class FakeListing
{
    public bool Listed { get; set; }
    public string Status { get; set; } = "PENDING_REVIEW";
    public string? ReviewReason { get; set; }
    public string? Description { get; set; }
    public string? Category { get; set; }
    public string? HomepageUrl { get; set; }
    public string? PrivacyUrl { get; set; }
    public string? TermsUrl { get; set; }
    public DateTimeOffset SubmittedAt { get; set; }

    /// <summary>The last approved version (name, description), null on a first submission.</summary>
    public (string Name, string? Description)? Previous { get; set; }
}

public sealed class FakeEnterpriseApp
{
    /// <summary>Other organizations may sign in to it (contract 1.18); only these can be listed in the catalog (B-30).</summary>
    public bool MultiTenant { get; set; }

    public FakeListing? Listing { get; set; }

    public string Id { get; init; } = Guid.NewGuid().ToString();
    public required string TenantId { get; init; }
    public required string Kind { get; init; }
    public string Name { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string AcsUrl { get; set; } = "";
    public string ClientId { get; set; } = "";
    public bool AssignmentRequired { get; set; }
    public bool Enabled { get; set; } = true;
    public string? SloUrl { get; set; }

    /// <summary>SCIM push (contract 4.4): target, the write-only token, on/off.</summary>
    public string? ProvisioningUrl { get; set; }
    public string? ProvisioningToken { get; set; }
    public bool ProvisioningEnabled { get; set; }

    /// <summary>Assignment id → (userId, groupId).</summary>
    public ConcurrentDictionary<string, (string? UserId, string? GroupId)> Assignments { get; } = new();
}

/// <summary>One admin consent request at the fake BlueID (contract 1.33).</summary>
public sealed class FakeConsentRequest
{
    public required string Id { get; init; }
    public required string TenantId { get; init; }
    public required string ApplicationId { get; init; }
    public required string UserId { get; init; }
    public required string[] Scopes { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset RequestedAt { get; init; }
    public string Status { get; set; } = "PENDING";
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecidedBy { get; set; }
    public string? DecisionReason { get; set; }
}
