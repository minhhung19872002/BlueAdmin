using System.Security.Claims;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Infrastructure.Sessions;

namespace BlueAdmin.Api.Auth;

public sealed class CurrentAdmin(IHttpContextAccessor accessor) : ICurrentAdmin, ICurrentSession
{
    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    private string? Claim(string type) => User?.FindFirst(type)?.Value;

    public bool IsAuthenticated => User?.Identity?.IsAuthenticated == true && Claim(BaClaims.Sub) is not null && Claim(BaClaims.Tid) is not null;
    public string Sub => Claim(BaClaims.Sub) ?? "";
    public string TenantId => Claim(BaClaims.Tid) ?? "";
    public string? DisplayName => Claim(BaClaims.Name);
    public string? Email => Claim(BaClaims.Email);
    public string? UserPrincipalName => Claim(BaClaims.Upn);
    public string? SessionId => Claim(BaClaims.SessionId);

    public IReadOnlySet<string> Roles => ReadRoles(User);

    public string Locale => NormalizeLocale(Claim(BaClaims.Locale));
    public string TimeZone => Claim(BaClaims.ZoneInfo) ?? "UTC";
    public string? Ip => accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public DateTimeOffset? AuthTime => long.TryParse(Claim(BaClaims.AuthTime), out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : null;

    public bool IsSupportSession => Claim(BaClaims.Act) is { } act && act.Contains("\"bid_support\":true", StringComparison.Ordinal)
        || User?.FindAll(BaClaims.Amr).Any(c => c.Value == "support") == true;

    /// <summary>Roles from the array claim (BlueID contract 1.18: always JSON arrays; one claim per value after mapping).</summary>
    public static IReadOnlySet<string> ReadRoles(ClaimsPrincipal? user)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        if (user is null) return set;
        foreach (var c in user.FindAll(BaClaims.AdminRoles))
        {
            if (c.Value.StartsWith('['))
            {
                try
                {
                    foreach (var v in JsonSerializer.Deserialize<string[]>(c.Value) ?? []) set.Add(v);
                }
                catch (JsonException)
                {
                    // Malformed claim: no role from it.
                }
            }
            else
            {
                set.Add(c.Value);
            }
        }
        return set;
    }

    public static string NormalizeLocale(string? locale) =>
        locale is not null && locale.StartsWith("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en";
}
