namespace BlueAdmin.Api.Auth;

/// <summary>Claims kept in the BlueAdmin cookie principal (from the BlueID ID token; tokens stay on the server).</summary>
public static class BaClaims
{
    public const string SessionId = "ba_sid";
    public const string Sub = "sub";
    public const string Tid = "tid";
    public const string Sid = "sid";
    public const string Name = "name";
    public const string Email = "email";
    public const string Upn = "preferred_username";
    public const string Locale = "locale";
    public const string ZoneInfo = "zoneinfo";
    public const string AuthTime = "auth_time";
    public const string Iat = "iat";

    /// <summary>BlueID admin role codes — request B-05.</summary>
    public const string AdminRoles = "bid_admin_roles";
    public const string Act = "act";

    /// <summary>Contract 1.87: <c>{ id, tid, name, sub }</c> of someone who works here for a partner.</summary>
    public const string Partner = "bid_partner";
    public const string Amr = "amr";
}
