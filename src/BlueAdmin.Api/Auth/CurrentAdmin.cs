using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Security;
using BlueAdmin.Infrastructure.Options;
using BlueAdmin.Infrastructure.Sessions;
using Microsoft.Extensions.Options;

namespace BlueAdmin.Api.Auth;

/// <summary>The admin of the request — or of the background operation (<see cref="AmbientAdmin"/>) when one is running.</summary>
public sealed class CurrentAdmin(IHttpContextAccessor accessor, IOptions<BlueAdminOptions> options) : ICurrentAdmin, ICurrentSession, ICurrentSessionId
{
    private static AdminSnapshot? Ambient => AmbientAdmin.Current;

    private ClaimsPrincipal? User => accessor.HttpContext?.User;

    private string? Claim(string type) => User?.FindFirst(type)?.Value;

    public bool IsAuthenticated => Ambient is not null
        || User?.Identity?.IsAuthenticated == true && Claim(BaClaims.Sub) is not null && Claim(BaClaims.Tid) is not null && (RequestBearer is null || IsScriptToken);

    /// <summary>The token of a request that came with <c>Authorization: Bearer</c> (then the BlueID scheme, never the cookie, authenticated it).</summary>
    private string? RequestBearer => AuthSetup.BearerOf(accessor.HttpContext?.Request);

    /// <summary>Contract 1.31, 3.5: a person's token (<c>idtyp</c> user) of BlueAdmin's command-line client with <c>admin.center</c>. Any
    /// other token for BlueAdmin's resource (an app token, another client) opens nothing.</summary>
    private bool IsScriptToken
    {
        get
        {
            var cli = options.Value.BlueId.CliClientId;
            return !string.IsNullOrWhiteSpace(cli) && Claim("client_id") == cli && Claim("idtyp") == "user"
                && (Claim("scp") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(options.Value.BlueId.CliScope, StringComparer.Ordinal);
        }
    }

    public string? BearerToken => Ambient is { } a ? a.BearerToken : IsAuthenticated ? RequestBearer : null;
    public string Sub => Ambient?.Sub ?? Claim(BaClaims.Sub) ?? "";
    public string TenantId => Ambient?.TenantId ?? Claim(BaClaims.Tid) ?? "";
    public string? DisplayName => Ambient is { } a ? a.DisplayName : Claim(BaClaims.Name);
    public string? Email => Ambient is { } a ? a.Email : Claim(BaClaims.Email);
    public string? UserPrincipalName => Ambient is { } a ? a.UserPrincipalName : Claim(BaClaims.Upn);
    public string? SessionId => Ambient is { } a ? a.SessionId : RequestBearer is null ? Claim(BaClaims.SessionId) : null;

    public const string RequestKeyHeader = "Idempotency-Key";
    private readonly string _ownKey = Guid.NewGuid().ToString("N");

    public Guid NewRowId(string kind)
    {
        var key = accessor.HttpContext?.Request.Headers[RequestKeyHeader].ToString() is { Length: > 0 and <= 200 } sent ? sent : _ownKey;
        return new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', TenantId, Sub, kind, key))).AsSpan(0, 16));
    }

    public IReadOnlySet<string> Roles => Ambient?.Roles ?? ReadRoles(User);

    /// <summary>Set by <see cref="UnitScopeMiddleware"/>.</summary>
    public UnitScope? UnitScope => Ambient is { } a ? a.UnitScope : accessor.HttpContext?.Items[typeof(UnitScope)] as UnitScope;

    /// <summary>English unless the admin chose another language: the web sends the language it shows (header
    /// <see cref="LocaleHeader"/>, which follows the saved preference). The BlueID <c>locale</c> claim and the browser's language are not used.</summary>
    public string Locale => Ambient?.Locale ?? NormalizeLocale(accessor.HttpContext?.Request.Headers[LocaleHeader].ToString());

    public const string LocaleHeader = "X-BA-Locale";
    public string TimeZone => Ambient?.TimeZone ?? Claim(BaClaims.ZoneInfo) ?? "UTC";
    public string? Ip => Ambient is { } a ? a.Ip : accessor.HttpContext?.Connection.RemoteIpAddress?.ToString();

    public DateTimeOffset? AuthTime => Ambient is { } a ? a.AuthTime : long.TryParse(Claim(BaClaims.AuthTime), out var t) ? DateTimeOffset.FromUnixTimeSeconds(t) : null;

    public bool IsSupportSession => Ambient?.IsSupportSession ?? Claim(BaClaims.Act) is { } act && act.Contains("\"bid_support\":true", StringComparison.Ordinal)
        || User?.FindAll(BaClaims.Amr).Any(c => c.Value == "support") == true;

    public PartnerSession? Partner => Ambient is { } a ? a.Partner : ReadPartner(Claim(BaClaims.Partner));

    /// <summary>A claim that cannot be read still marks a partner's session: it must never pass for one of the organization's own people.</summary>
    public static PartnerSession? ReadPartner(string? claim)
    {
        if (claim is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(claim);
            string Text(string name) => doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
            return new(Text("id"), Text("tid"), Text("name"));
        }
        catch (JsonException)
        {
            return new("", "", "");
        }
    }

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
