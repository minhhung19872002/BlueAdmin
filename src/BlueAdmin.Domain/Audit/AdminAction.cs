using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Domain.Common;

namespace BlueAdmin.Domain.Audit;

public enum ActionResult
{
    Success,
    Failure,
    Denied,
}

/// <summary>One call to a target system made for the action.</summary>
public sealed class DownstreamCall
{
    public string System { get; set; } = "";
    public string? Method { get; set; }
    public string? Path { get; set; }
    public string? RequestId { get; set; }
    public int? Status { get; set; }
    public string? ErrorCode { get; set; }
    public int? DurationMs { get; set; }
}

/// <summary>
/// One admin action (spec principle 3, section 5): append-only, hash-chained per tenant (D7).
/// </summary>
public sealed class AdminAction : Entity
{
    public long Seq { get; set; }
    public string ActorSub { get; set; } = "";
    public string? ActorName { get; set; }
    public string Action { get; set; } = "";
    public string? TargetType { get; set; }
    public string? Target { get; set; }
    public string? TargetName { get; set; }
    public DownstreamCall? Downstream { get; set; }
    public ActionResult Result { get; set; }
    public string? ErrorCode { get; set; }
    public string? Ip { get; set; }
    public Dictionary<string, string> Details { get; set; } = [];
    public string PrevHash { get; set; } = "";
    public string Hash { get; set; } = "";

    /// <summary>Chain the row belongs to: the tenant, or "-platform-" for platform rows.</summary>
    public string Chain { get; set; } = "";

    public static string ChainOf(string? tenantId) => tenantId ?? "-platform-";

    /// <summary>Canonical content hashed with the previous hash (order fixed, UTC ticks, no localisation).</summary>
    public string ComputeHash()
    {
        var canonical = JsonSerializer.Serialize(new object?[]
        {
            Id.ToString("D"), TenantId, Seq, CreatedAt.UtcTicks, ActorSub, ActorName, Action, TargetType, Target, TargetName,
            Downstream?.System, Downstream?.Method, Downstream?.Path, Downstream?.RequestId, Downstream?.Status, Downstream?.ErrorCode,
            Result.ToString(), ErrorCode, Ip, Details.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value).ToArray(),
        });
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(PrevHash + "\n" + canonical));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
