using BlueAdmin.Application.Abstractions;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using BlueID.AspNetCore;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Infrastructure.Integrations.Downstream;

public interface IAppTokens
{
    /// <summary>BlueAdmin's own read-only application token for <paramref name="resource"/> of <paramref name="tenant"/> (request B-06).</summary>
    Task<TokenOutcome> GetAsync(string resource, string scope, string? tenant, CancellationToken ct);
}

/// <summary>Client credentials through the package's <see cref="BlueIdTokenClient"/> (cached by the package).</summary>
public sealed class AppTokens(BlueIdTokenClient tokens, IOptions<BlueAdminOptions> options) : IAppTokens
{
    public async Task<TokenOutcome> GetAsync(string resource, string scope, string? tenant, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(options.Value.BlueId.KeyPem) && string.IsNullOrWhiteSpace(options.Value.BlueId.KeyFile))
        {
            return new TokenOutcome(null, SourceState.NotConfigured, "no_client_key");
        }
        try
        {
            var token = tenant is null ? await tokens.GetAsync(resource, scope, ct) : await tokens.GetAsync(resource, scope, tenant, ct);
            return TokenOutcome.Ok(token);
        }
        catch (BlueIdException ex)
        {
            // BlueID 1.21 serves client credentials with a tenant only for products with a SKU (contract 3.4): request B-06.
            return new TokenOutcome(null, SourceState.AwaitingBlueId, "B-06: " + ex.Message);
        }
        catch (Exception ex) when (TokenOutcome.IsTransport(ex, ct))
        {
            return TokenOutcome.Unreachable();
        }
    }
}
