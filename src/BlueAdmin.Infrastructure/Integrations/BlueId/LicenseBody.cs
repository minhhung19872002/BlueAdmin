namespace BlueAdmin.Infrastructure.Integrations.BlueId;

/// <summary>Body and audit details of a license assignment: the apps turned off are sent only when there are some (contract 1.54, B-46).</summary>
internal static class LicenseBody
{
    public static object For(string sku, IReadOnlyList<string>? disabledPlans) => disabledPlans is { Count: > 0 } ? new { sku, disabledPlans } : new { sku };

    public static Dictionary<string, string> Details(string sku, IReadOnlyList<string>? disabledPlans)
    {
        var details = new Dictionary<string, string> { ["sku"] = sku };
        if (disabledPlans is not null) details["disabledPlans"] = string.Join(",", disabledPlans);
        return details;
    }
}
