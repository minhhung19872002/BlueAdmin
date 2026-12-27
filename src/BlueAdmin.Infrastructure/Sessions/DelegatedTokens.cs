using System.Data.Common;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Infrastructure.Options;
using BlueID.AspNetCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using StackExchange.Redis;

namespace BlueAdmin.Infrastructure.Sessions;

/// <summary>Gives the current session id (the <c>ba_sid</c> claim of the cookie).</summary>
public interface ICurrentSession
{
    string? SessionId { get; }

    /// <summary>A script's BlueID token for BlueAdmin (A-009); exchanged per resource instead of a session's refresh token.</summary>
    string? BearerToken { get; }
}

public sealed record TokenOutcome(string? AccessToken, SourceState State, string? Reason)
{
    public static TokenOutcome Ok(string token) => new(token, SourceState.Ok, null);

    /// <summary>Reason when BlueID itself could not be reached for the token: the target system was never asked, so it is not "down".</summary>
    public const string BlueIdUnreachable = "blueid_unreachable";

    public static TokenOutcome Unreachable() => new(null, SourceState.Unavailable, BlueIdUnreachable);

    /// <summary>Failures of reaching BlueID (discovery, token endpoint, a proxy's non-JSON error page), not answers from it.</summary>
    public static bool IsTransport(Exception ex, CancellationToken ct) =>
        !ct.IsCancellationRequested && ex is HttpRequestException or IOException or TaskCanceledException or JsonException or InvalidOperationException;
}

public interface IDelegatedTokens
{
    /// <summary>An access token of the signed-in admin for <paramref name="resource"/> (BlueID contract 3.2: refresh token with another resource).</summary>
    Task<TokenOutcome> GetAsync(string resource, string scope, CancellationToken ct);
}

/// <summary>
/// Delegated tokens per resource from the session's refresh token. Refresh tokens rotate (contract 4): every refresh runs under the
/// session lock and the new refresh token is stored before the lock is released, so parallel calls never reuse an old one.
/// </summary>
public sealed class DelegatedTokens(
    ICurrentSession current,
    IAdminSessionStore sessions,
    IHttpClientFactory http,
    IOptions<BlueAdminOptions> options,
    IOptions<BlueIdOptions> blueIdOptions,
    ConfigurationManager<OpenIdConnectConfiguration> metadata,
    IMemoryCache cache,
    IServiceScopeFactory scopes,
    ILogger<DelegatedTokens> log) : IDelegatedTokens
{
    private static readonly TimeSpan Margin = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan RefreshTimeout = TimeSpan.FromSeconds(20);

    public async Task<TokenOutcome> GetAsync(string resource, string scope, CancellationToken ct)
    {
        var sessionId = current.SessionId;
        if (sessionId is null && current.BearerToken is { } bearer) return await ExchangeAsync(bearer, resource, scope, ct);
        if (sessionId is null) return new TokenOutcome(null, SourceState.TokenUnavailable, "no_session");
        var key = resource + " " + scope;

        var session = await sessions.GetAsync(sessionId, ct);
        if (session is null) return new TokenOutcome(null, SourceState.TokenUnavailable, "session_expired");
        if (Fresh(session, key) is { } cached) return TokenOutcome.Ok(cached);

        await using var held = await sessions.LockAsync(sessionId, TimeSpan.FromSeconds(8), ct);
        if (held is null) return new TokenOutcome(null, SourceState.Unavailable, "session_busy");

        // Another request may have refreshed while we waited.
        session = await sessions.GetAsync(sessionId, ct);
        if (session is null) return new TokenOutcome(null, SourceState.TokenUnavailable, "session_expired");
        if (Fresh(session, key) is { } again) return TokenOutcome.Ok(again);
        if (session.RefreshToken is null) return new TokenOutcome(null, SourceState.TokenUnavailable, "no_refresh_token");

        // Once BlueID is asked it rotates the refresh token: the answer must be stored even if the browser has left (the request is
        // cancelled), or the next refresh presents the old token and BlueID revokes the whole chain (contract 4). So the request's
        // cancellation does not reach the refresh; a bounded time of its own does.
        using var refreshTime = new CancellationTokenSource(RefreshTimeout);
        try
        {
            return await RefreshAsync(session, session.RefreshToken, key, resource, scope, refreshTime.Token);
        }
        catch (Exception ex) when (TokenOutcome.IsTransport(ex, CancellationToken.None))
        {
            log.LogWarning(ex, "BlueID could not be reached for a token for {Resource}", resource);
            return TokenOutcome.Unreachable();
        }
    }

    private async Task<TokenOutcome> RefreshAsync(AdminSession session, string refreshToken, string key, string resource, string scope, CancellationToken ct)
    {
        var config = await metadata.GetConfigurationAsync(ct);
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["client_id"] = blueIdOptions.Value.ClientId ?? options.Value.BlueId.ClientId,
            ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
            ["client_assertion"] = BlueIdTokenClient.CreateAssertion(blueIdOptions.Value, options.Value.BlueId.Issuer),
            ["resource"] = resource,
            ["scope"] = scope,
        };
        using var client = http.CreateClient(BlueIdDefaults.HttpClient);
        using var response = await client.PostAsync(config.TokenEndpoint, new FormUrlEncodedContent(form), ct);
        if ((int)response.StatusCode >= 500) return TokenOutcome.Unreachable(); // BlueID down behind its proxy (e.g. 502)
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        if (!response.IsSuccessStatusCode)
        {
            var error = body.TryGetProperty("error", out var e) ? e.GetString() : null;
            var description = body.TryGetProperty("error_description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
            log.LogWarning("BlueID refused a token for {Resource} ({Scope}): {Error} {Description}", resource, scope, error, description);
            var directory = resource.EndsWith("/directory", StringComparison.Ordinal);
            return error switch
            {
                // For BlueID's own resource the refresh token is dead (revoked, expired, reused): the admin must sign in again.
                // For a product resource (contract 1.23, 3.5) BlueID refuses a scope the product does not grant the admin center; the
                // refresh token is kept. Signing in again would meet the same refusal, so this never ends the session; a dead session
                // shows on the next directory call, which does sign out.
                "invalid_grant" or "invalid_request" when !directory => new TokenOutcome(null, SourceState.Unavailable, "product_token_refused"),
                "invalid_grant" => new TokenOutcome(null, SourceState.TokenUnavailable, "session_expired"),
                // A product: the sign-in has no admin.* scope or the resource is not a Blue product (3.5) — the operator's settings.
                "invalid_target" or "invalid_scope" or "unauthorized_client" when !directory => new TokenOutcome(null, SourceState.NotConfigured, error),
                // BlueAdmin may not ask for /admin/v1 (request B-02).
                "invalid_target" or "invalid_scope" or "unauthorized_client" => new TokenOutcome(null, SourceState.AwaitingBlueId, "B-02"),
                _ => new TokenOutcome(null, SourceState.Unavailable, error ?? ((int)response.StatusCode).ToString()),
            };
        }

        var access = body.GetProperty("access_token").GetString()!;
        var expiresIn = body.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 300;
        if (body.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { } newRefresh) session.RefreshToken = newRefresh;
        if (!IsFor(access, resource))
        {
            // A token for another audience is never sent on (contract 3.2): it would hand the admin's /admin/v1 rights to the
            // product. BlueID before BUG-126 answered so (request B-18, fixed); kept as a guard.
            await sessions.SaveAsync(session, ct);
            log.LogWarning("BlueID answered a token for {Resource} with another audience; it is not used", resource);
            return new TokenOutcome(null, SourceState.Unavailable, "token_audience");
        }
        session.Tokens[key] = new CachedToken { AccessToken = access, ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(expiresIn) };
        var rolesChanged = AdminRoleChanges.Read(session, access);
        await sessions.SaveAsync(session, ct);
        if (rolesChanged) await NotifyByRolesAsync(session, ct);
        return TokenOutcome.Ok(access);
    }

    /// <summary>Its own scope: other calls of the same request may be using the request's database context. A failure does not cost the token.</summary>
    private async Task NotifyByRolesAsync(AdminSession session, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var changes = scope.ServiceProvider.GetRequiredService<AdminRoleChanges>();
            await changes.NotifyByRolesAsync(session.TenantId, session.Sub, await changes.SinceAsync(session) ?? [], ct);
        }
        catch (Exception ex) when (ex is DbException or RedisException or TimeoutException or InvalidOperationException)
        {
            log.LogWarning(ex, "The notifications of a person whose admin roles changed could not be adjusted");
        }
    }

    /// <summary>
    /// A script (A-009): BlueAdmin's confidential app exchanges the script's own token (client <c>blueadmin-cli</c>) for the resource
    /// (contract 1.31, 3.5 and 9; no platform rule for the reserved scopes). The result lives at most 15 minutes and never beyond the
    /// script's token; it is kept in memory under a hash of that token until a minute before it ends, and never refreshed.
    /// </summary>
    private async Task<TokenOutcome> ExchangeAsync(string subjectToken, string resource, string scope, CancellationToken ct)
    {
        var cacheKey = "xchg:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(subjectToken))) + " " + resource + " " + scope;
        if (cache.TryGetValue<string>(cacheKey, out var cached) && cached is not null) return TokenOutcome.Ok(cached);
        try
        {
            var config = await metadata.GetConfigurationAsync(ct);
            var form = new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:token-exchange",
                ["subject_token"] = subjectToken,
                ["subject_token_type"] = "urn:ietf:params:oauth:token-type:access_token",
                ["client_id"] = blueIdOptions.Value.ClientId ?? options.Value.BlueId.ClientId,
                ["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer",
                ["client_assertion"] = BlueIdTokenClient.CreateAssertion(blueIdOptions.Value, options.Value.BlueId.Issuer),
                ["resource"] = resource,
            };
            if (!string.IsNullOrWhiteSpace(scope)) form["scope"] = scope;
            using var client = http.CreateClient(BlueIdDefaults.HttpClient);
            using var response = await client.PostAsync(config.TokenEndpoint, new FormUrlEncodedContent(form), ct);
            if ((int)response.StatusCode >= 500) return TokenOutcome.Unreachable();
            var body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            if (!response.IsSuccessStatusCode)
            {
                var error = body.TryGetProperty("error", out var e) ? e.GetString() : null;
                log.LogWarning("BlueID refused to exchange a script's token for {Resource} ({Scope}): {Error}", resource, scope, error);
                return error switch
                {
                    // The script's token ended or was revoked: the script signs in again (device code), as the web would.
                    "invalid_grant" => new TokenOutcome(null, SourceState.TokenUnavailable, "session_expired"),
                    // Since contract 1.32 (B-27) the built-in exchange also gives directory.read/readwrite: a refusal is configuration.
                    "invalid_scope" or "invalid_target" or "unauthorized_client" => new TokenOutcome(null, SourceState.NotConfigured, error),
                    _ => new TokenOutcome(null, SourceState.Unavailable, error ?? ((int)response.StatusCode).ToString()),
                };
            }
            var access = body.GetProperty("access_token").GetString()!;
            if (!IsFor(access, resource))
            {
                log.LogWarning("BlueID exchanged a script's token for {Resource} with another audience; it is not used", resource);
                return new TokenOutcome(null, SourceState.Unavailable, "token_audience");
            }
            var expiresIn = body.TryGetProperty("expires_in", out var exp) ? exp.GetInt32() : 300;
            var keep = TimeSpan.FromSeconds(expiresIn) - Margin;
            if (keep > TimeSpan.Zero) cache.Set(cacheKey, access, keep);
            return TokenOutcome.Ok(access);
        }
        catch (Exception ex) when (TokenOutcome.IsTransport(ex, ct))
        {
            log.LogWarning(ex, "BlueID could not be reached to exchange a script's token for {Resource}", resource);
            return TokenOutcome.Unreachable();
        }
    }

    /// <summary>Contract 3.2: one token has exactly one <c>aud</c>, the resource asked for.</summary>
    private static bool IsFor(string accessToken, string resource)
    {
        try
        {
            return new JsonWebToken(accessToken).Audiences.Contains(resource, StringComparer.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static string? Fresh(AdminSession session, string key) =>
        session.Tokens.TryGetValue(key, out var t) && t.ExpiresAt - Margin > DateTimeOffset.UtcNow ? t.AccessToken : null;
}
