using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.OrgMessages;
using BlueAdmin.Application.Integrations.BlueId;
using BlueAdmin.Infrastructure.Integrations.Downstream;

namespace BlueAdmin.Infrastructure.Integrations.BlueId;

/// <summary>GET /directory/v1/users/{id}/transitiveMemberOf with BlueAdmin's app token for the tenant (contract 3.5), kept ten minutes.</summary>
public sealed class MemberGroups(IDownstream downstream, IDownstreamCache cache) : IMemberGroups
{
    private const int MaxPages = 10;
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);

    public async Task<IReadOnlySet<string>?> OfAsync(string tenantId, string userSub, CancellationToken ct)
    {
        if (!downstream.IsConfigured(Systems.BlueId)) return null;
        var path = "/directory/v1/users/" + Uri.EscapeDataString(userSub) + "/transitiveMemberOf";
        if (await cache.GetAsync(tenantId, userSub, Systems.BlueId, path, ct) is { } hit) return JsonSerializer.Deserialize<HashSet<string>>(hit);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        for (var i = 0; i < MaxPages; i++)
        {
            var page = (await downstream.SendAsync(new DownstreamRequest
            {
                System = Systems.BlueId, Method = HttpMethod.Get, Path = path + "?top=200" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)),
                Identity = CallIdentity.App, AppTenant = tenantId, Scope = "directory.read.all", Timeout = TimeSpan.FromSeconds(3),
            }, ct)).As<Page<DirectoryGroup>>();
            if (!page.IsOk) return null;
            ids.UnionWith(page.Value!.Items.Select(g => g.Id));
            cursor = page.Value.NextCursor;
            if (cursor is null) break;
        }
        await cache.SetAsync(tenantId, userSub, Systems.BlueId, path, JsonSerializer.Serialize(ids), Keep, ct);
        return ids;
    }
}
