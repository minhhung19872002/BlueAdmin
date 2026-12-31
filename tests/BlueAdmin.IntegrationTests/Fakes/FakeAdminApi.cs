using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using static BlueAdmin.IntegrationTests.Fakes.FakeDirectoryApi;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>
/// Test-only /admin/v1 of the fake BlueID (contract 1.23 section 8.7, shapes from BlueID docs/openapi/admin-v1.json): a delegated token of
/// the directory with admin.read / admin.readwrite, then the person's own admin roles; envelope of 8.1.
/// </summary>
internal static class FakeAdminApi
{
    private static readonly string[] UserWriters = ["GLOBAL_ADMIN", "USER_ADMIN"];
    private static readonly string[] RoleReaders = ["GLOBAL_ADMIN", "GLOBAL_READER", "PRIVILEGED_ROLE_ADMIN", "USER_ADMIN", "HELPDESK_ADMIN", "SECURITY_READER"];
    private static readonly string[] RoleWriters = ["GLOBAL_ADMIN", "PRIVILEGED_ROLE_ADMIN"];
    private static readonly string[] OrgUnitWriters = ["GLOBAL_ADMIN"];
    private static readonly string[] BlueIdRoles =
        ["GLOBAL_ADMIN", "GLOBAL_READER", "USER_ADMIN", "HELPDESK_ADMIN", "GROUPS_ADMIN", "LICENSE_ADMIN", "BILLING_ADMIN", "DOMAIN_ADMIN", "PRIVILEGED_ROLE_ADMIN", "SECURITY_ADMIN"];

    /// <summary>A stable uuid for a fake id (assignment = principal + role, resource = its URL).</summary>
    internal static string Uuid(string seed) => new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(seed))[..16]).ToString("D");

    private static readonly string[] GroupWriters = ["GLOBAL_ADMIN", "USER_ADMIN", "GROUPS_ADMIN"];
    private static readonly string[] GroupReaders = [.. GroupWriters, "GLOBAL_READER", "SECURITY_READER"];
    private static readonly string[] LicenseWriters = ["GLOBAL_ADMIN", "USER_ADMIN", "LICENSE_ADMIN"];
    /// <summary>directory.users.security: not USER_ADMIN (contract 1.46).</summary>
    private static readonly string[] UserSecurity = ["GLOBAL_ADMIN", "HELPDESK_ADMIN", "SECURITY_ADMIN"];
    private static readonly string[] Helpdesk = ["GLOBAL_ADMIN", "USER_ADMIN", "HELPDESK_ADMIN"];
    private static readonly string[] Security = ["GLOBAL_ADMIN", "SECURITY_ADMIN"];
    private static readonly string[] Platform = ["PLATFORM_ADMIN"];
    private static readonly string[] Billing = ["GLOBAL_ADMIN", "BILLING_ADMIN", "USER_ADMIN", "LICENSE_ADMIN", "HELPDESK_ADMIN"];

    /// <summary><c>Units</c>: the only organisational units the caller's role covers (subtree); null = the whole tenant.</summary>
    internal sealed record Caller(FakeUser User, string Tid, HashSet<string>? Units = null);

    /// <summary>Contract 1.42 (8.7): what a unit-scoped role allows.</summary>
    private static readonly Dictionary<string, string[]> UnitRolePermissions = new()
    {
        ["USER_ADMIN"] = ["directory.users.read", "directory.users.write", "directory.groups.read", "directory.groups.write"],
        ["GROUPS_ADMIN"] = ["directory.users.read", "directory.groups.read", "directory.groups.write"],
        ["HELPDESK_ADMIN"] = ["directory.users.read", "directory.users.security"],
    };

    private static HashSet<string> Subtree(FakeBlueId blueId, string unitId)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal) { unitId };
        while (blueId.Data.OrgUnits.Values.Where(o => o.ParentId is not null && ids.Contains(o.ParentId)).Any(o => ids.Add(o.Id))) { }
        return ids;
    }

    /// <summary>As <see cref="AuthAsync"/>, and people holding one of the roles over a unit: they reach only its people.</summary>
    private static async Task<(Caller? Caller, IResult? Error)> UserAuthAsync(HttpContext ctx, FakeBlueId blueId, string[] roles)
    {
        var (c, err) = await AuthAsync(ctx, blueId, null);
        if (c is null || c.User.AdminRoles.Any(roles.Contains)) return (c, err);
        var units = c.User.ScopedAdminRoles.Where(s => roles.Contains(s.Role)).SelectMany(s => Subtree(blueId, s.OrgUnitId)).ToHashSet(StringComparer.Ordinal);
        return units.Count == 0 ? (null, Fail(403, "forbidden")) : (c with { Units = units }, null);
    }

    internal static async Task<(Caller? Caller, IResult? Error)> AuthAsync(HttpContext ctx, FakeBlueId blueId, string[]? roles)
    {
        var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, blueId.DirectoryResource);
        if (jwt is null || (jwt.TryGetClaim("idtyp", out var t) && t.Value == "app")) return (null, Fail(401, "unauthorized"));
        var scopes = jwt.GetClaim("scp").Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var read = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method);
        if (!scopes.Contains("admin.readwrite") && !(read && scopes.Contains("admin.read"))) return (null, Fail(403, "insufficient_scope"));
        if (!blueId.Data.Users.TryGetValue(jwt.Subject, out var user) || !user.AccountEnabled || user.DeletedAt is not null) return (null, Fail(401, "unauthorized"));
        // SECURITY_READER reads what a SECURITY_ADMIN reads.
        if (roles is not null && !user.AdminRoles.Any(r => roles.Contains(r) || (read && r == "SECURITY_READER" && roles.Contains("SECURITY_ADMIN")))) return (null, Fail(403, "forbidden"));
        return (new Caller(user, jwt.GetClaim("tid").Value), null);
    }

    private static FakeUser? Target(FakeBlueId blueId, Caller c, string id) =>
        blueId.Data.Users.TryGetValue(id, out var u) && u.TenantId == c.Tid && u.DeletedAt is null && InUnits(c, u) ? u : null;

    private static bool InUnits(Caller c, FakeUser u) => c.Units is null || (u.OrgUnitId is not null && c.Units.Contains(u.OrgUnitId));

    private static bool InUnits(Caller c, FakeGroup g) => c.Units is null || (g.OrgUnitId is not null && c.Units.Contains(g.OrgUnitId));

    public static void Map(WebApplication app, FakeBlueId blueId)
    {
        var a = app.MapGroup("/admin/v1");
        FakePartners.Map(a, blueId);

        a.MapPost("/users/{id}/disable", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserWriters, u =>
        {
            u.AccountEnabled = false;
            blueId.RevokeUserSessions(u.Id);
            return new { };
        }));
        a.MapPost("/users/{id}/enable", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserWriters, u =>
        {
            u.AccountEnabled = true;
            return new { };
        }));
        a.MapPost("/users/{id}/revoke-sessions", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserSecurity, u => blueId.RevokeUserSessions(u.Id)));
        a.MapPost("/users/{id}/reset-mfa", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserSecurity, u =>
        {
            u.MfaResets++;
            return new { };
        }));
        a.MapPost("/users/{id}/reset-password", async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            var password = body.TryGetProperty("password", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            if (password is { Length: < 8 }) return Fail(400, "password_too_short", "password");
            var mustChange = !body.TryGetProperty("mustChange", out var m) || m.ValueKind != JsonValueKind.False;
            return await UserAction(ctx, blueId, id, UserSecurity, u =>
            {
                // 1.23: without a password BlueID makes one (at least 20 characters) and answers it once.
                var set = password ?? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(18));
                u.AdminSetPassword = set;
                u.MustChangePassword = mustChange;
                blueId.RevokeUserSessions(u.Id);
                return new { password = password is null ? set : null };
            });
        });
        a.MapPost("/users/{id}/rename", async (HttpContext ctx, string id) =>
        {
            var upn = (await ReadAsync(ctx)).TryGetProperty("userPrincipalName", out var v) ? v.GetString() : null;
            if (string.IsNullOrWhiteSpace(upn) || !upn.Contains('@', StringComparison.Ordinal)) return Fail(400, "validation_failed", "userPrincipalName");
            if (blueId.Data.Users.Values.Any(u => string.Equals(u.Upn, upn, StringComparison.OrdinalIgnoreCase) && u.Id != id)) return Fail(409, "upn_taken", "userPrincipalName");
            return await UserAction(ctx, blueId, id, ["GLOBAL_ADMIN", "USER_ADMIN"], u =>
            {
                u.Aliases.Add(u.Upn); // the old name keeps receiving mail as an alias
                u.Upn = upn;
                return FakeDirectoryApi.UserJson(u);
            });
        });
        a.MapPost("/users", async (HttpContext ctx) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            var b = await ReadAsync(ctx);
            string[] known = ["userPrincipalName", "displayName", "givenName", "familyName", "jobTitle", "department", "locale", "timeZone", "password", "mustChangePassword", "orgUnitId"];
            if (b.EnumerateObject().Select(p => p.Name).FirstOrDefault(n => !known.Contains(n)) is { } extra) return Fail(400, "validation_failed", extra);
            string? Text(string name) => b.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var unit = Text("orgUnitId");
            // As BlueID dev 1.44 answers: this API makes no account without a password.
            if (Text("password") is not { Length: > 0 } password) return Fail(400, "bad_request", "Password");
            // Contract 1.43, 8.7: nobody is created without a unit in scope.
            if (c.Units is not null && (unit is null || !c.Units.Contains(unit))) return Fail(403, "org_unit_outside_scope");
            if (unit is not null && !blueId.Data.OrgUnits.ContainsKey(unit)) return Fail(404, "org_unit_not_found");
            var upn = Text("userPrincipalName")!;
            if (!blueId.Data.Tenants[c.Tid].Domains.Any(d => d.Name == upn.Split('@').Last())) return Fail(422, "domain_not_verified", "userPrincipalName");
            if (AddressTaken(blueId, upn, null)) return Fail(409, "upn_taken", "userPrincipalName");
            var u = blueId.Data.AddUser(c.Tid, upn, Text("displayName")!);
            (u.GivenName, u.FamilyName, u.JobTitle, u.Department, u.OrgUnitId) = (Text("givenName"), Text("familyName"), Text("jobTitle"), Text("department"), unit);
            (u.AdminSetPassword, u.MustChangePassword) = (password, !b.TryGetProperty("mustChangePassword", out var must) || must.ValueKind != JsonValueKind.False);
            return Ok(UserJson(u));
        });
        a.MapPost("/users/{id}/aliases", async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            var address = body.TryGetProperty("address", out var ad) ? ad.GetString() : null;
            if (string.IsNullOrWhiteSpace(address) || !address.Contains('@', StringComparison.Ordinal)) return Fail(400, "address_invalid", "address");
            // One address space for people, resource accounts and groups (contract 8.6), on verified domains only.
            if (blueId.Data.Users.Values.Any(u => u.DeletedAt is null && u.Aliases.Append(u.Upn).Contains(address, StringComparer.OrdinalIgnoreCase))) return Fail(409, "address_taken", "address");
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                u.Aliases.Add(address);
                return UserJson(u);
            });
        });
        a.MapDelete("/users/{id}/aliases/{address}", async (HttpContext ctx, string id, string address) =>
        {
            if (blueId.Data.Users.TryGetValue(id, out var target) && !target.Aliases.Contains(address, StringComparer.OrdinalIgnoreCase)) return Fail(404, "address_not_found");
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                u.Aliases.RemoveAll(x => string.Equals(x, address, StringComparison.OrdinalIgnoreCase));
                return UserJson(u);
            });
        });
        a.MapPost("/users/{id}/convert-to-shared-mailbox", async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            var owner = body.TryGetProperty("managerId", out var mg) ? mg.GetString() : null;
            if (blueId.Data.Users.TryGetValue(id, out var target))
            {
                if (target.AccountType != "MEMBER") return Fail(422, "user_not_convertible");
                if (blueId.Data.Users.Values.Any(x => x.ManagerId == id && x.DeletedAt is null)) return Fail(422, "user_has_direct_reports");
            }
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                u.AccountType = "RESOURCE";
                u.ResourceKind = "SHARED_MAILBOX";
                u.ManagerId = owner ?? u.ManagerId;
                u.Licenses.Clear();
                u.AdminRoles.Clear();
                blueId.RevokeUserSessions(u.Id);
                return UserJson(u);
            });
        });
        a.MapGet("/users/{id}/manager", async (HttpContext ctx, string id) =>
        {
            if (blueId.NoManagersInAdminApi) return Results.StatusCode(404);
            var (c, err) = await UserAuthAsync(ctx, blueId, RoleReaders);
            if (c is null) return err!;
            if (Target(blueId, c, id) is not { } u) return Fail(404, "user_not_found");
            return u.ManagerId is not null && Target(blueId, c, u.ManagerId) is { } m ? Ok(UserJson(m)) : Fail(404, "manager_not_found");
        });
        a.MapGet("/users/{id}/direct-reports", async (HttpContext ctx, string id) =>
        {
            if (blueId.NoManagersInAdminApi) return Results.StatusCode(404);
            var (c, err) = await UserAuthAsync(ctx, blueId, RoleReaders);
            if (c is null) return err!;
            return Target(blueId, c, id) is null ? Fail(404, "user_not_found") : Ok(blueId.Data.Users.Values.Where(u => u.ManagerId == id && Target(blueId, c, u.Id) is not null).Select(UserJson).ToList());
        });
        a.MapPut("/users/{id}/manager", async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            var managerId = body.TryGetProperty("managerId", out var mg) ? mg.GetString() : null;
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                u.ManagerId = managerId;
                return UserJson(u);
            });
        });

        // Contract 1.45: worked out from what is there now; 1.46: requests.
        a.MapGet("/license-errors", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Billing);
            if (c is null) return err!;
            var tenant = blueId.Data.Tenants[c.Tid];
            var items = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null).OrderBy(u => u.Upn, StringComparer.Ordinal)
                .SelectMany(u => u.Licenses.Where(s => tenant.SubscriptionStatus.GetValueOrDefault(s, "ACTIVE") != "ACTIVE").Select(s => (object)new
                {
                    userId = u.Id, userPrincipalName = u.Upn, displayName = u.DisplayName, sku = s, groupId = (string?)null, groupName = (string?)null,
                    code = tenant.SubscriptionStatus[s] == "EXPIRED" ? "license_subscription_expired" : "license_subscription_suspended", since = DateTimeOffset.UtcNow.AddDays(-1),
                })).ToList();
            return Ok(new { items, nextCursor = (string?)null, count = items.Count });
        });
        a.MapGet("/license-requests", async (HttpContext ctx, string? status) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Billing);
            if (c is null) return err!;
            return Ok(blueId.Data.LicenseRequests.Values.Where(r => blueId.Data.Users[r.UserId].TenantId == c.Tid && (status is null || r.Status == status))
                .OrderByDescending(r => r.RequestedAt).Select(r => LicenseRequestJson(blueId, r)).ToList());
        });
        foreach (var approve in new[] { true, false })
        {
            a.MapPost("/license-requests/{id}/" + (approve ? "approve" : "deny"), async (HttpContext ctx, string id) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN", "USER_ADMIN", "LICENSE_ADMIN"]);
                if (c is null) return err!;
                if (!blueId.Data.LicenseRequests.TryGetValue(id, out var r) || blueId.Data.Users[r.UserId] is not { } person || person.TenantId != c.Tid) return Fail(404, "license_request_not_found");
                if (r.Status != "PENDING") return Fail(409, "license_request_decided");
                if (approve && !person.Licenses.Contains(r.Sku))
                {
                    var used = blueId.Data.Users.Values.Count(u => u.TenantId == c.Tid && u.DeletedAt is null && u.Licenses.Contains(r.Sku));
                    if (used >= blueId.Data.Tenants[c.Tid].Seats.GetValueOrDefault(r.Sku)) return Fail(409, "license_seats_exhausted");
                    person.Licenses.Add(r.Sku);
                }
                var body = await ReadAsync(ctx);
                (r.Status, r.DecidedAt) = (approve ? "APPROVED" : "DENIED", DateTimeOffset.UtcNow);
                r.DecisionMessage = body.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
                return Ok(LicenseRequestJson(blueId, r));
            });
        }
        a.MapGet("/subscriptions", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Billing);
            if (c is null) return err!;
            var tenant = blueId.Data.Tenants[c.Tid];
            var people = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null).ToList();
            return Ok(tenant.Seats.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => new
            {
                sku = kv.Key, resource = (string?)null, seats = kv.Value, used = people.Count(u => u.Licenses.Contains(kv.Key)),
                validFrom = DateTimeOffset.UtcNow.AddDays(-30), validTo = kv.Key.StartsWith("chat", StringComparison.Ordinal) ? DateTimeOffset.UtcNow.AddDays(10) : (DateTimeOffset?)null,
                status = tenant.SubscriptionStatus.GetValueOrDefault(kv.Key, "ACTIVE"), isTrial = kv.Key.StartsWith("chat", StringComparison.Ordinal), expiresSoon = kv.Key.StartsWith("chat", StringComparison.Ordinal), limits = new Dictionary<string, long>(),
                scheduledChanges = tenant.ScheduledChanges.GetValueOrDefault(kv.Key, []),
                servicePlans = tenant.ServicePlans.GetValueOrDefault(kv.Key, []).Select(p => new { id = p.Id, name = p.Name }),
            }).ToList());
        });
        a.MapGet("/sign-in-logs", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. RoleReaders, "SECURITY_ADMIN", "REPORTS_READER"]);
            if (c is null) return err!;
            var q = ctx.Request.Query;
            var from = q.TryGetValue("from", out var f) ? DateTimeOffset.Parse(f!, System.Globalization.CultureInfo.InvariantCulture) : DateTimeOffset.MinValue;
            var to = q.TryGetValue("to", out var t) ? DateTimeOffset.Parse(t!, System.Globalization.CultureInfo.InvariantCulture) : DateTimeOffset.MaxValue;
            var top = q.TryGetValue("top", out var n) ? int.Parse(n!, System.Globalization.CultureInfo.InvariantCulture) : 50;
            return Ok(blueId.Data.SignIns.Where(s => s.TenantId == c.Tid && s.At >= from && s.At < to
                    && (!q.ContainsKey("userId") || s.UserId == q["userId"]) && (!q.ContainsKey("result") || s.Result == q["result"]))
                .OrderByDescending(s => s.At).Take(top).Select(s => s.Entry).ToList());
        });
        a.MapGet("/audit-logs", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. RoleReaders, "SECURITY_ADMIN", "REPORTS_READER", "COMPLIANCE_ADMIN", "AUDIT_READER"]);
            if (c is null) return err!;
            var q = ctx.Request.Query;
            var from = q.TryGetValue("from", out var f) ? DateTimeOffset.Parse(f!, System.Globalization.CultureInfo.InvariantCulture) : DateTimeOffset.MinValue;
            var to = q.TryGetValue("to", out var t) ? DateTimeOffset.Parse(t!, System.Globalization.CultureInfo.InvariantCulture) : DateTimeOffset.MaxValue;
            var top = q.TryGetValue("top", out var n) ? int.Parse(n!, System.Globalization.CultureInfo.InvariantCulture) : 50;
            return Ok(blueId.Data.AuditLog.Where(e => e.TenantId == c.Tid && e.At >= from && e.At < to
                    && (!q.ContainsKey("action") || e.Action == q["action"]) && (!q.ContainsKey("actorId") || e.ActorId == q["actorId"]))
                .OrderByDescending(e => e.At).Take(top).Select(e => e.Entry).ToList());
        });

        object TenantJson(FakeTenant t) => new
        {
            id = Uuid("tenant/" + t.Id), name = t.Name, slug = t.Slug ?? t.Id, defaultLocale = t.DefaultLocale, defaultTimeZone = t.DefaultTimeZone, status = "ACTIVE", type = "CUSTOMER",
            usersMayConsent = t.UsersMayConsent, profile = t.Profile, dataRegion = "VN",
        };
        a.MapGet("/overview", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN", "GLOBAL_READER", "USER_ADMIN", "SECURITY_ADMIN", "HELPDESK_ADMIN", "BILLING_ADMIN", "DOMAIN_ADMIN"]);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            var people = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null && u.AccountType != "RESOURCE").ToList();
            var members = people.Count(u => u.AccountType == "MEMBER");
            var signIns = blueId.Data.SignIns.Where(s => s.TenantId == c.Tid && s.At > DateTimeOffset.UtcNow.AddDays(-7)).ToList();
            return Ok(new
            {
                name = t.Name, members, guests = people.Count(u => u.AccountType == "GUEST"), disabled = people.Count(u => !u.AccountEnabled),
                groups = blueId.Data.Groups.Values.Count(g => g.TenantId == c.Tid), domains = t.Domains.Count + t.UnverifiedDomains.Count, verifiedDomains = t.Domains.Count,
                mfaPercent = members == 0 ? 0 : 100.0 * people.Count(u => u.AccountType == "MEMBER" && u.AdminRoles.Count > 0) / members, // as reports/mfa-coverage
                signInsLast7Days = signIns.Count, failedSignInsLast7Days = signIns.Count(s => s.Result != "SUCCESS"), expiringSecrets = 0,
                licences = t.Seats.Select(s => new { sku = s.Key, seats = s.Value, used = blueId.Data.SeatsUsed(c.Tid, s.Key) }),
            });
        });
        a.MapGet("/tenant", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN", "GLOBAL_READER", "USER_ADMIN", "SECURITY_ADMIN", "HELPDESK_ADMIN", "BILLING_ADMIN", "DOMAIN_ADMIN"]);
            if (c is null) return err!;
            return Ok(TenantJson(blueId.Data.Tenants[c.Tid]));
        });
        a.MapMethods("/tenant", ["PATCH"], async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (b.TryGetProperty("name", out var n)) t.Name = n.GetString()!;
            if (b.TryGetProperty("defaultLocale", out var l)) t.DefaultLocale = l.GetString()!;
            if (b.TryGetProperty("defaultTimeZone", out var z)) t.DefaultTimeZone = z.GetString()!;
            if (b.TryGetProperty("usersMayConsent", out var u)) t.UsersMayConsent = u.GetBoolean();
            if (b.TryGetProperty("profile", out var p))
            {
                // (1.30) A profile without "helpdesk" keeps the stored one; {} clears it; the URL must be https.
                var next = System.Text.Json.Nodes.JsonNode.Parse(p.GetRawText())!.AsObject();
                if (next["helpdesk"] is System.Text.Json.Nodes.JsonObject hd)
                {
                    if (hd["url"]?.GetValue<string>() is { } url && !url.StartsWith("https://", StringComparison.Ordinal)) return Fail(400, "profile_url_invalid", "profile.helpdesk.url");
                    if (hd.Count == 0) next.Remove("helpdesk");
                }
                else if (t.Profile?["helpdesk"] is { } kept) next["helpdesk"] = kept.DeepClone();
                t.Profile = next;
            }
            return Ok(TenantJson(t));
        });
        a.MapGet("/branding", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN", "GLOBAL_READER"]);
            if (c is null) return err!;
            return Ok(blueId.Data.Tenants[c.Tid].Branding.DeepClone());
        });
        a.MapPut("/branding", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
            if (c is null) return err!;
            var branding = blueId.Data.Tenants[c.Tid].Branding;
            foreach (var p in (await ctx.Request.ReadFromJsonAsync<JsonElement>()).EnumerateObject())
                branding[p.Name] = System.Text.Json.Nodes.JsonNode.Parse(p.Value.GetRawText());
            return Ok(branding.DeepClone());
        });
        foreach (var image in new[] { "logo", "logo-dark", "background" })
        {
            var key = image switch { "logo" => "Logo", "logo-dark" => "DarkLogo", _ => "Background" };
            var version = image == "logo-dark" ? "darkLogoVersion" : image + "Version";
            a.MapPut("/branding/" + image, async (HttpContext ctx) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
                if (c is null) return err!;
                var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
                if (!b.TryGetProperty(image != "background" ? "png" : "image", out var data) || data.GetString() is not { Length: > 0 }) return Fail(400, "validation_failed", "image");
                var branding = blueId.Data.Tenants[c.Tid].Branding;
                branding["has" + key] = true;
                branding[version] = branding[version]!.GetValue<int>() + 1;
                return Ok(branding.DeepClone());
            });
            a.MapDelete("/branding/" + image, async (HttpContext ctx) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
                if (c is null) return err!;
                var branding = blueId.Data.Tenants[c.Tid].Branding;
                branding["has" + key] = false;
                return Ok(branding.DeepClone());
            });
        }
        // Themes per group (contract 1.51).
        async Task<IResult> OnThemes(HttpContext ctx, bool write, Func<Caller, FakeTenant, Task<IResult>> act)
        {
            var (c, err) = await AuthAsync(ctx, blueId, write ? ["GLOBAL_ADMIN"] : ["GLOBAL_ADMIN", "GLOBAL_READER"]);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            return t.ThemesSupported ? await act(c, t) : Results.NotFound();
        }
        object ThemeJson(FakeTheme x) => new
        {
            id = x.Id, name = x.Name, accentColor = x.AccentColor, hasLogo = x.HasLogo, hasDarkLogo = x.HasDarkLogo, logoVersion = 1,
            groups = x.GroupIds.Where(blueId.Data.Groups.ContainsKey).Select(g => new { id = g, displayName = blueId.Data.Groups[g].DisplayName }),
        };
        async Task<IResult> SaveTheme(HttpContext ctx, Caller c, FakeTenant t, FakeTheme? theme)
        {
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var name = b.GetProperty("name").GetString()!;
            var groups = b.GetProperty("groupIds").EnumerateArray().Select(g => g.GetString()!).ToList();
            if (groups.Count is 0 or > 20 || groups.Any(g => !blueId.Data.Groups.TryGetValue(g, out var found) || found.TenantId != c.Tid)) return Fail(400, "theme_groups_invalid", "groupIds");
            if (t.Themes.Any(x => x != theme && string.Equals(x.Name, name, StringComparison.OrdinalIgnoreCase))) return Fail(409, "theme_name_taken", "name");
            if (theme is null && t.Themes.Count >= 5) return Fail(409, "theme_limit");
            var created = theme is null;
            if (theme is null) t.Themes.Add(theme = new FakeTheme { Name = name, AccentColor = "" });
            (theme.Name, theme.AccentColor, theme.GroupIds) = (name, b.GetProperty("accentColor").GetString()!, groups);
            return created ? Results.Json(ThemeJson(theme), statusCode: 201) : Ok(ThemeJson(theme));
        }
        a.MapGet("/branding/themes", async (HttpContext ctx) =>
        {
            return await OnThemes(ctx, false, (_, t) => Task.FromResult(Ok(t.Themes.Select(ThemeJson).ToList())));
        });
        a.MapPost("/branding/themes", async (HttpContext ctx) =>
        {
            return await OnThemes(ctx, true, (c, t) => SaveTheme(ctx, c, t, null));
        });
        a.MapPut("/branding/themes/order", async (HttpContext ctx) =>
        {
            return await OnThemes(ctx, true, async (_, t) =>
            {
                var ids = (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("ids").EnumerateArray().Select(x => x.GetString()!).ToList();
                if (!ids.Order(StringComparer.Ordinal).SequenceEqual(t.Themes.Select(x => x.Id).Order(StringComparer.Ordinal))) return Fail(400, "theme_order_invalid", "ids");
                t.Themes.Sort((x, y) => ids.IndexOf(x.Id).CompareTo(ids.IndexOf(y.Id)));
                return Results.NoContent();
            });
        });
        a.MapPut("/branding/themes/{id}", (HttpContext ctx, string id) => OnThemes(ctx, true, (c, t) =>
            t.Themes.Find(x => x.Id == id) is { } theme ? SaveTheme(ctx, c, t, theme) : Task.FromResult(Fail(404, "theme_not_found"))));
        a.MapDelete("/branding/themes/{id}", (HttpContext ctx, string id) => OnThemes(ctx, true, (_, t) =>
            Task.FromResult(t.Themes.RemoveAll(x => x.Id == id) == 1 ? Results.NoContent() : Fail(404, "theme_not_found"))));
        foreach (var kind in new[] { "logo", "logo-dark" })
        {
            async Task<IResult> SetLogo(HttpContext ctx, string id, bool put) => await OnThemes(ctx, true, async (_, t) =>
            {
                if (t.Themes.Find(x => x.Id == id) is not { } theme) return Fail(404, "theme_not_found");
                if (put && (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("png").GetString() is not { Length: > 0 }) return Fail(400, "validation_failed", "png");
                if (kind == "logo") theme.HasLogo = put;
                else theme.HasDarkLogo = put;
                return Ok(ThemeJson(theme));
            });
            a.MapPut("/branding/themes/{id}/" + kind, (HttpContext ctx, string id) => SetLogo(ctx, id, true));
            a.MapDelete("/branding/themes/{id}/" + kind, (HttpContext ctx, string id) => SetLogo(ctx, id, false));
        }
        var domainWriters = new[] { "GLOBAL_ADMIN", "DOMAIN_ADMIN" };
        object DomainJson(string name, bool verified, bool isDefault, string[] services) => new
        {
            isPlatform = blueId.Data.Tenants.Values.Any(t => t.PlatformDomains.Contains(name)), isFallback = blueId.Data.Tenants.Values.Any(t => t.FallbackDomain == name),
            id = Uuid("domain/" + name), name, unicodeName = name, verified, verifiedAt = verified ? DateTimeOffset.UtcNow.AddDays(-1) : (DateTimeOffset?)null, isDefault, federated = false,
            verificationRecord = "blueid-verification=" + Uuid("txt/" + name)[..8], supportedServices = services,
        };
        string? DomainName(FakeTenant t, string id) =>
            t.Domains.Select(d => d.Name).Concat(t.UnverifiedDomains.Keys).FirstOrDefault(n => Uuid("domain/" + n) == id);
        a.MapGet("/domains", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. domainWriters, "GLOBAL_READER", "USER_ADMIN"]);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            return Ok(t.Domains.Select(d => DomainJson(d.Name, true, d.IsDefault, d.Services))
                .Concat(t.UnverifiedDomains.Select(d => DomainJson(d.Key, false, false, d.Value))).ToList());
        });
        a.MapPost("/domains", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var name = b.GetProperty("domain").GetString()!;
            if (blueId.Data.Tenants.Values.Any(t => t.Domains.Any(d => d.Name == name) || t.UnverifiedDomains.ContainsKey(name))) return Fail(409, "domain_exists");
            var services = b.TryGetProperty("supportedServices", out var s) && s.ValueKind == JsonValueKind.Array ? s.EnumerateArray().Select(x => x.GetString()!).ToArray() : [];
            blueId.Data.Tenants[c.Tid].UnverifiedDomains[name] = services;
            return Ok(DomainJson(name, false, false, services));
        });
        a.MapGet("/domains/platform", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. domainWriters, "GLOBAL_READER", "USER_ADMIN"]);
            if (c is null) return err!;
            return Ok(new { suffix = blueId.Data.PlatformSuffix, max = 5, used = blueId.Data.Tenants[c.Tid].PlatformDomains.Count });
        });
        a.MapPost("/domains/platform", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            if (blueId.Data.PlatformSuffix is not { } suffix) return Fail(422, "platform_domain_unavailable");
            var t = blueId.Data.Tenants[c.Tid];
            var label = (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString()!;
            if (label == "admin") return Fail(400, "slug_reserved", "name");
            var name = label + "." + suffix;
            if (t.PlatformDomains.Contains(name)) return Fail(409, "domain_exists");
            if (blueId.Data.Tenants.Values.Any(o => o.PlatformDomains.Contains(name))) return Fail(409, "domain_taken");
            if (t.PlatformDomains.Count >= 5) return Fail(409, "platform_domain_limit");
            t.PlatformDomains.Add(name);
            t.FallbackDomain ??= name;
            t.Domains.Add((name, false, []));
            return Ok(DomainJson(name, true, false, []));
        });
        a.MapPost("/domains/{id}/fallback", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            if (DomainName(t, id) is not { } name) return Fail(404, "domain_not_found");
            if (!t.PlatformDomains.Contains(name)) return Fail(422, "domain_not_platform");
            t.FallbackDomain = name;
            return Ok(new { });
        });
        a.MapPost("/domains/{id}/verify", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            if (DomainName(t, id) is not { } name) return Fail(404, "domain_not_found");
            if (t.UnverifiedDomains.TryGetValue(name, out var services))
            {
                if (!blueId.Data.PublishedTxt.Contains(name)) return Ok(DomainJson(name, false, false, services));
                t.UnverifiedDomains.Remove(name);
                t.Domains.Add((name, false, services));
            }
            var d = t.Domains.Single(x => x.Name == name);
            return Ok(DomainJson(name, true, d.IsDefault, d.Services));
        });
        a.MapMethods("/domains/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            if (DomainName(t, id) is not { } name) return Fail(404, "domain_not_found");
            var services = (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("supportedServices").EnumerateArray().Select(x => x.GetString()!).ToArray();
            if (t.UnverifiedDomains.ContainsKey(name))
            {
                t.UnverifiedDomains[name] = services;
                return Ok(DomainJson(name, false, false, services));
            }
            var i = t.Domains.FindIndex(x => x.Name == name);
            t.Domains[i] = (name, t.Domains[i].IsDefault, services);
            return Ok(DomainJson(name, true, t.Domains[i].IsDefault, services));
        });
        a.MapPost("/domains/{id}/default", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            if (DomainName(t, id) is not { } name || !t.Domains.Any(d => d.Name == name)) return Fail(404, "domain_not_found");
            for (var i = 0; i < t.Domains.Count; i++) t.Domains[i] = (t.Domains[i].Name, t.Domains[i].Name == name, t.Domains[i].Services);
            return Ok(new { });
        });
        int Users(string tid, string name) => blueId.Data.Users.Values.Count(u => u.TenantId == tid && u.DeletedAt is null && u.Upn.EndsWith("@" + name, StringComparison.OrdinalIgnoreCase));
        int Addresses(string tid, string name) => blueId.Data.Users.Values.Where(u => u.TenantId == tid && u.DeletedAt is null).Sum(u => u.Aliases.Count(x => x.EndsWith("@" + name, StringComparison.OrdinalIgnoreCase)));
        a.MapGet("/domains/{id}/usage", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. domainWriters, "GLOBAL_READER"]);
            if (c is null) return err!;
            if (DomainName(blueId.Data.Tenants[c.Tid], id) is not { } name) return Fail(404, "domain_not_found");
            return Ok(new { id, name, users = Users(c.Tid, name), addresses = Addresses(c.Tid, name) });
        });
        a.MapDelete("/domains/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, domainWriters);
            if (c is null) return err!;
            var t = blueId.Data.Tenants[c.Tid];
            if (DomainName(t, id) is not { } name) return Fail(404, "domain_not_found");
            if (t.FallbackDomain == name) return Fail(409, "domain_is_fallback");
            var wasDefault = t.Domains.Any(d => d.Name == name && d.IsDefault);
            if (wasDefault && (ctx.Request.Query["useFallback"] != "true" || t.FallbackDomain is null)) return Fail(409, "domain_is_default");
            if (Users(c.Tid, name) + Addresses(c.Tid, name) > 0) return Fail(409, "domain_in_use");
            t.PlatformDomains.Remove(name);
            if (wasDefault) for (var i = 0; i < t.Domains.Count; i++) t.Domains[i] = (t.Domains[i].Name, t.Domains[i].Name == t.FallbackDomain, t.Domains[i].Services);
            if (!t.UnverifiedDomains.Remove(name)) t.Domains.RemoveAll(d => d.Name == name);
            return Ok(new { });
        });
        var reportReaders = new[] { "GLOBAL_ADMIN", "GLOBAL_READER", "SECURITY_ADMIN", "REPORTS_READER" };
        a.MapGet("/reports/failed-sign-ins", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, reportReaders);
            if (c is null) return err!;
            var since = DateTimeOffset.UtcNow.AddDays(-int.Parse(ctx.Request.Query["days"]!, System.Globalization.CultureInfo.InvariantCulture));
            return Ok(blueId.Data.SignIns.Where(s => s.TenantId == c.Tid && s.Result != "SUCCESS" && s.At >= since && s.UserId is not null).GroupBy(s => s.UserId!)
                .Select(g => new { userId = g.Key, userPrincipalName = blueId.Data.Users.TryGetValue(g.Key, out var u) ? u.Upn : null, failures = g.Count(), last = g.Max(x => x.At), distinctIps = 1 })
                .ToList());
        });
        a.MapGet("/reports/inactive-users", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, reportReaders);
            if (c is null) return err!;
            var since = DateTimeOffset.UtcNow.AddDays(-int.Parse(ctx.Request.Query["days"]!, System.Globalization.CultureInfo.InvariantCulture));
            var active = blueId.Data.SignIns.Where(s => s.TenantId == c.Tid && s.Result == "SUCCESS" && s.At >= since).Select(s => s.UserId).ToHashSet();
            return Ok(blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null && !active.Contains(u.Id))
                .Select(u => new { id = u.Id, userPrincipalName = u.Upn, displayName = u.DisplayName, lastSignInAt = (DateTimeOffset?)null }).ToList());
        });
        a.MapGet("/reports/application-usage", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, reportReaders);
            if (c is null) return err!;
            if (blueId.Data.ReportsBefore158) return Results.NotFound();
            return Ok(new object[]
            {
                new { clientId = "bluemail-web", name = "BlueMail", kind = "oidc", people = 12, lastUsedAt = DateTimeOffset.UtcNow.AddHours(-1), lastOwnUseAt = (DateTimeOffset?)null, refused = 2 },
                new { clientId = "https://hr.acme.test/saml", name = "Acme HR", kind = "saml", people = 0, lastUsedAt = (DateTimeOffset?)null, lastOwnUseAt = (DateTimeOffset?)null, refused = 0 },
            });
        });
        a.MapGet("/reports/authentication-methods", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, reportReaders);
            if (c is null) return err!;
            if (blueId.Data.ReportsBefore158) return Results.NotFound();
            return Ok(new
            {
                members = 20, phishingResistant = 5, none = 4,
                methods = new[] { ("PASSKEY", 4, 3), ("SECURITY_KEY", 1, 0), ("TOTP", 11, 9), ("EMAIL_OTP", 6, 1), ("RECOVERY_CODES", 10, 0) }
                    .Select(m => new { method = m.Item1, people = m.Item2, usedRecently = m.Item3 }),
            });
        });
        a.MapGet("/reports/mfa-coverage", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, reportReaders);
            if (c is null) return err!;
            var members = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null).ToList();
            var withMfa = members.Count(u => u.AdminRoles.Count > 0);
            return Ok(new
            {
                members = members.Count, withMfa, percent = members.Count == 0 ? 0 : 100.0 * withMfa / members.Count, required = false,
                without = members.Where(u => u.AdminRoles.Count == 0).Select(u => new { id = u.Id, userPrincipalName = u.Upn, displayName = u.DisplayName, lastSignInAt = (DateTimeOffset?)null }),
            });
        });

        a.MapGet("/admin-roles", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleReaders);
            if (c is null) return err!;
            var own = BlueIdRoles.Select(r => (object)new
            {
                code = r, source = "blueid", displayName = "BlueID " + r, description = "Description of " + r, permissions = Array.Empty<string>(),
                scopes = r is "USER_ADMIN" or "HELPDESK_ADMIN" or "GROUPS_ADMIN" or "LICENSE_ADMIN" ? new[] { "TENANT", "ORG_UNIT" } : new[] { "TENANT" }, assignableTo = blueId.NoRoleGroups ? new[] { "USER" } : new[] { "USER", "GROUP" }, resourceId = (string?)null, resource = (string?)null, product = (string?)null,
            });
            var products = blueId.ProductResources.Keys.SelectMany(res => new[] { ("Admin", new[] { "USER", "GROUP" }), ("Reader", new[] { "USER" }) }.Select(x => (object)new
            {
                code = x.Item1, source = "product", displayName = x.Item1, description = x.Item1 + " of " + res, permissions = Array.Empty<string>(),
                scopes = new[] { "TENANT" }, assignableTo = x.Item2, resourceId = Uuid(res), resource = res, product = res.Split('.')[1].ToUpperInvariant(),
            }));
            return Ok(own.Concat(products).ToList());
        });
        a.MapGet("/admin-role-assignments", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleReaders);
            if (c is null) return err!;
            object Row(string id, string role, FakeUser? u, string? unit, FakeGroup? g) => new
            {
                id, role, userId = u?.Id, userPrincipalName = u?.Upn, scope = unit is null ? "TENANT" : "ORG_UNIT", orgUnitId = unit, groupId = g?.Id, groupName = g?.DisplayName,
            };
            // Contract 1.86: one row for the group, and one for each person who has the role through it.
            var throughGroups = blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid).SelectMany(g => g.AdminRoles.SelectMany(r =>
                g.Members.Where(m => blueId.Data.Users.ContainsKey(m.Id)).Select(m => Row(Uuid(g.Id + "/" + r + "/" + m.Id), r, blueId.Data.Users[m.Id], null, g)).Prepend(Row(Uuid(g.Id + "/" + r), r, null, null, g))));
            return Ok(blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null)
                .SelectMany(u => u.AdminRoles.Select(r => Row(Uuid(u.Id + "/" + r), r, u, null, null))
                    .Concat(u.ScopedAdminRoles.Select(s => Row(Uuid(u.Id + "/" + s.Role + "/" + s.OrgUnitId), s.Role, u, s.OrgUnitId, null))))
                .Concat(throughGroups).ToList());
        });
        a.MapPost("/admin-role-assignments", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleWriters);
            if (c is null) return err!;
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var role = b.GetProperty("role").GetString()!;
            if (!BlueIdRoles.Contains(role)) return Fail(400, "admin_role_unknown", "role");
            if (b.TryGetProperty("groupId", out var gid) && gid.ValueKind == JsonValueKind.String)
            {
                if (!blueId.Data.Groups.TryGetValue(gid.GetString()!, out var holder) || holder.TenantId != c.Tid) return Fail(404, "group_not_found");
                if (!holder.RoleAssignable) return Fail(422, "group_not_role_assignable");
                if (holder.AdminRoles.Contains(role)) return Fail(409, "role_already_assigned");
                holder.AdminRoles.Add(role);
                return Ok(new { });
            }
            if (Target(blueId, c, b.GetProperty("userId").GetString()!) is not { } u) return Fail(404, "user_not_found");
            if (b.TryGetProperty("scope", out var scope) && scope.GetString() == "ORG_UNIT")
            {
                // Roles that can be limited to a unit (admin-roles scopes ["TENANT", "ORG_UNIT"]).
                if (role is not ("USER_ADMIN" or "HELPDESK_ADMIN" or "GROUPS_ADMIN" or "LICENSE_ADMIN")) return Fail(400, "admin_role_tenant_only", "scope");
                var ou = b.GetProperty("orgUnitId").GetString()!;
                if (!(blueId.Data.OrgUnits.TryGetValue(ou, out var unit) && unit.TenantId == c.Tid)) return Fail(404, "org_unit_not_found");
                if (u.ScopedAdminRoles.Contains((role, ou))) return Fail(409, "role_already_assigned");
                u.ScopedAdminRoles.Add((role, ou));
                return Ok(new { });
            }
            if (u.AdminRoles.Contains(role)) return Fail(409, "role_already_assigned");
            u.AdminRoles.Add(role);
            return Ok(new { });
        });
        a.MapDelete("/admin-role-assignments/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleWriters);
            if (c is null) return err!;
            foreach (var u in blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid))
                foreach (var r in u.AdminRoles.ToList())
                    if (Uuid(u.Id + "/" + r) == id)
                    {
                        u.AdminRoles.Remove(r);
                        return Ok(new { });
                    }
            foreach (var u in blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid))
                foreach (var sr in u.ScopedAdminRoles.ToList())
                    if (Uuid(u.Id + "/" + sr.Role + "/" + sr.OrgUnitId) == id)
                    {
                        u.ScopedAdminRoles.Remove(sr);
                        return Ok(new { });
                    }
            foreach (var g in blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid))
                foreach (var r in g.AdminRoles.ToList())
                {
                    if (g.Members.Any(m => Uuid(g.Id + "/" + r + "/" + m.Id) == id)) return Fail(409, "role_from_group");
                    if (Uuid(g.Id + "/" + r) != id) continue;
                    g.AdminRoles.Remove(r);
                    return Ok(new { });
                }
            return Fail(404, "role_not_assigned");
        });
        string? ResourceOf(string resourceId) => blueId.ProductResources.Keys.FirstOrDefault(r => Uuid(r) == resourceId);
        a.MapGet("/app-role-assignments", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleReaders);
            if (c is null) return err!;
            var resourceId = ctx.Request.Query["resourceId"].ToString();
            if (ResourceOf(resourceId) is not { } res) return Fail(404, "resource_not_found");
            var people = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null && u.AppRoles.ContainsKey(res))
                .SelectMany(u => u.AppRoles[res].Select(r => new { id = Uuid(u.Id + "/" + res + "/" + r), resourceId, role = r, userId = (string?)u.Id, groupId = (string?)null, applicationId = (string?)null, principalName = (string?)u.Upn }));
            var groups = blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid && g.AppRoles.ContainsKey(res))
                .SelectMany(g => g.AppRoles[res].Select(r => new { id = Uuid(g.Id + "/" + res + "/" + r), resourceId, role = r, userId = (string?)null, groupId = (string?)g.Id, applicationId = (string?)null, principalName = (string?)g.DisplayName }));
            return Ok(people.Concat(groups).ToList());
        });
        async Task<IResult> ChangeAppRole(HttpContext ctx, bool assign)
        {
            var (c, err) = await AuthAsync(ctx, blueId, RoleWriters);
            if (c is null) return err!;
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (ResourceOf(b.GetProperty("resourceId").GetString()!) is not { } res) return Fail(404, "resource_not_found");
            var role = b.GetProperty("role").GetString()!;
            string? S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            Dictionary<string, List<string>>? roles = S("userId") is { } uid ? Target(blueId, c, uid)?.AppRoles
                : S("groupId") is { } gid && blueId.Data.Groups.TryGetValue(gid, out var g) && g.TenantId == c.Tid ? g.AppRoles : null;
            if (roles is null) return Fail(404, S("userId") is null ? "group_not_found" : "user_not_found");
            var list = roles.TryGetValue(res, out var l) ? l : roles[res] = [];
            if (assign == list.Contains(role)) return Fail(assign ? 409 : 404, assign ? "role_already_assigned" : "role_not_assigned");
            if (assign) list.Add(role); else list.Remove(role);
            return Ok(new { });
        }
        a.MapPost("/app-role-assignments", (Delegate)((HttpContext ctx) => ChangeAppRole(ctx, true)));
        a.MapPost("/app-role-assignments/remove", (Delegate)((HttpContext ctx) => ChangeAppRole(ctx, false)));

        a.MapGet("/groups", async (HttpContext ctx) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupReaders);
            if (c is null) return err!;
            var filter = FakeDirectoryApi.GroupFilter(ctx.Request.Query["filter"]);
            if (filter is null) return Fail(400, "filter_invalid");
            var all = blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid && InUnits(c, g)).Where(filter)
                .Where(g => blueId.Before190 || ctx.Request.Query["hasOwner"].FirstOrDefault() is not { } owned || (owned == "true") == (g.Owners.Count > 0))
                .OrderBy(g => g.DisplayName, StringComparer.Ordinal).ThenBy(g => g.Id, StringComparer.Ordinal).ToList();
            var (page, next) = FakeDirectoryApi.Paginate(all, int.TryParse(ctx.Request.Query["top"], out var t) ? t : 100, ctx.Request.Query["cursor"], blueId.Data.EndlessLists);
            return Ok(new { items = page.Select(FakeDirectoryApi.GroupJson), nextCursor = next });
        });
        // Contract 1.48 (B-40).
        a.MapPost("/groups/{id}/owner-claims", async (HttpContext ctx, string id) =>
        {
            if (!blueId.Data.OwnerClaimsSupported) return Results.NotFound();
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            return await OnGroup(ctx, id, GroupWriters, g => Task.FromResult(blueId.Data.IssueOwnerClaims(blueId.Issuer, g, body)));
        });
        a.MapPut("/groups/{id}/org-unit", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            var unit = (await ReadAsync(ctx)).GetProperty("orgUnitId").GetString();
            if (unit is not null && !blueId.Data.OrgUnits.ContainsKey(unit)) return Fail(404, "org_unit_not_found");
            if (c.Units is not null && (unit is null || !c.Units.Contains(unit))) return Fail(403, "org_unit_outside_scope");
            g.OrgUnitId = unit;
            return Ok(FakeDirectoryApi.GroupJson(g));
        });
        async Task<IResult> OnGroup(HttpContext ctx, string id, string[] roles, Func<FakeGroup, Task<IResult>> act)
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, roles);
            if (c is null) return err!;
            return blueId.Data.Groups.TryGetValue(id, out var g) && g.TenantId == c.Tid && InUnits(c, g) ? await act(g) : Fail(404, "group_not_found");
        }
        a.MapGet("/groups/{id}", (HttpContext ctx, string id) => OnGroup(ctx, id, GroupReaders, g => Task.FromResult(Ok(FakeDirectoryApi.GroupJson(g)))));
        a.MapGet("/groups/{id}/members", (HttpContext ctx, string id) => OnGroup(ctx, id, GroupReaders, g =>
            Task.FromResult(Ok(g.Members.Select(m => FakeDirectoryApi.Member(blueId.Data, m.Type, m.Id)).ToList()))));
        a.MapGet("/groups/{id}/owners", (HttpContext ctx, string id) => OnGroup(ctx, id, GroupReaders, g =>
        {
            blueId.OwnerReads.Enqueue(id);
            return Task.FromResult(g.OwnersBroken ? Fail(500, "internal_error") : Ok(g.Owners.Select(o => FakeDirectoryApi.Member(blueId.Data, "user", o)).ToList()));
        }));
        a.MapPost("/groups/{id}/members", (HttpContext ctx, string id) => OnGroup(ctx, id, GroupWriters, async g =>
        {
            var (c, _) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (g.Membership == "DYNAMIC") return Fail(422, "group_is_dynamic");
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var user = b.TryGetProperty("userId", out var u) ? u.GetString() : null;
            var memberId = user ?? b.GetProperty("groupId").GetString()!;
            if (user is not null && blueId.Data.Users.TryGetValue(user, out var person) && !InUnits(c!, person)) return Fail(404, "user_not_found");
            if (g.Type == "COLLABORATION" && user is null) return Fail(422, "group_nesting_not_allowed");
            if (g.Type == "COLLABORATION" && (!g.AllowGuests || !g.GuestAccess) && blueId.Data.Users.TryGetValue(memberId, out var guest) && guest.AccountType == "GUEST") return Fail(422, "group_guests_not_allowed");
            if (g.Members.Any(m => m.Id == memberId)) return Fail(409, "member_exists");
            g.Members.Add((user is null ? "group" : "user", memberId));
            return Ok(new { });
        }));
        a.MapDelete("/groups/{id}/members/{memberId}", (HttpContext ctx, string id, string memberId) => OnGroup(ctx, id, GroupWriters, g =>
        {
            g.Members.RemoveAll(m => m.Id == memberId);
            return Task.FromResult(Ok(new { }));
        }));

        a.MapPost("/groups", async (HttpContext ctx) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            string? S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var mail = S("mail");
            if (mail is not null && blueId.Data.Groups.Values.Any(g => string.Equals(g.Mail, mail, StringComparison.OrdinalIgnoreCase))) return Fail(409, "group_mail_taken");
            // admin-v1 CreateGroup: visibility is a non-nullable enum (BlueID dev answers null with 400 bad_request).
            if (b.TryGetProperty("visibility", out var vis) && vis.ValueKind == JsonValueKind.Null) return Fail(400, "bad_request");
            // Contract 1.84: before it the kind is not in the enum; it needs an address and is the only one with a guest setting.
            if (S("type") == "COLLABORATION" && blueId.NoCollaborationGroups) return Fail(400, "bad_request");
            if (S("type") == "COLLABORATION" && mail is null) return Fail(400, "group_mail_required", "mail");
            if (S("type") != "COLLABORATION" && b.TryGetProperty("allowGuests", out _)) return Fail(400, "group_guest_setting_not_allowed", "allowGuests");
            var assignable = b.TryGetProperty("isAssignableToRole", out var forRoles) && forRoles.GetBoolean();
            if (assignable && !c.User.AdminRoles.Contains("GLOBAL_ADMIN")) return Fail(403, "group_is_privileged");
            if (assignable && (S("type") != "SECURITY" || S("membership") == "DYNAMIC")) return Fail(400, "group_role_assignable_invalid", "isAssignableToRole");
            var unit = S("orgUnitId");
            if (unit is not null && !blueId.Data.OrgUnits.ContainsKey(unit)) return Fail(404, "org_unit_not_found");
            if (c.Units is not null && (unit is null || !c.Units.Contains(unit))) return Fail(403, "org_unit_outside_scope");
            if (c.Units is not null && S("membership") == "DYNAMIC") return Fail(403, "group_rule_tenant_wide");
            var (name, nameError) = NameByPolicy(c.Tid, S("displayName")!);
            if (nameError is not null) return nameError;
            var g = blueId.Data.AddGroup(c.Tid, name, S("type") ?? "SECURITY", S("membership") ?? "ASSIGNED");
            g.Mail = mail;
            g.AllowGuests = b.TryGetProperty("allowGuests", out var guests) && guests.GetBoolean();
            g.RoleAssignable = assignable;
            g.OrgUnitId = unit;
            g.Description = S("description");
            g.DynamicRule = S("dynamicRule");
            g.Visibility = S("visibility") ?? "PUBLIC";
            return Ok(FakeDirectoryApi.GroupJson(g));
        });
        a.MapMethods("/groups/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            var b = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            foreach (var p in b.EnumerateObject())
            {
                if (p.Name == "allowGuests")
                {
                    if (g.Type != "COLLABORATION") return Fail(400, "group_guest_setting_not_allowed", "allowGuests");
                    g.AllowGuests = p.Value.GetBoolean();
                    continue;
                }
                // null leaves a field alone, "" clears it.
                if (p.Value.ValueKind != JsonValueKind.String) continue;
                var v = p.Value.GetString();
                switch (p.Name)
                {
                    case "displayName": g.DisplayName = v!; break;
                    case "description": g.Description = v is { Length: > 0 } ? v : null; break;
                    case "visibility": g.Visibility = v ?? "PUBLIC"; break;
                    case "dynamicRule": g.DynamicRule = v; break;
                    case "mail":
                        // Contract 1.44, 8.7: refused when taken; one of the group's own extra addresses becomes the primary one.
                        if (AddressTaken(blueId, v!, g.Id)) return Fail(409, "group_mail_taken", "mail");
                        g.Aliases.RemoveAll(x => string.Equals(x, v, StringComparison.OrdinalIgnoreCase));
                        g.Mail = v;
                        break;
                    default: return Fail(400, "validation_failed");
                }
            }
            return Ok(FakeDirectoryApi.GroupJson(g));
        });
        a.MapPost("/groups/{id}/aliases", (HttpContext ctx, string id) => OnGroup(ctx, id, GroupWriters, async g =>
        {
            var address = (await ReadAsync(ctx)).GetProperty("address").GetString()!;
            if (g.Type == "SECURITY") return Fail(400, "group_mail_not_allowed", "address");
            if (!blueId.Data.Tenants[g.TenantId].Domains.Any(d => address.EndsWith("@" + d.Name, StringComparison.OrdinalIgnoreCase))) return Fail(422, "domain_not_verified", "address");
            if (AddressTaken(blueId, address, null)) return Fail(409, "address_taken", "address");
            g.Aliases.Add(address);
            return Ok(FakeDirectoryApi.GroupJson(g));
        }));
        a.MapDelete("/groups/{id}/aliases/{address}", (HttpContext ctx, string id, string address) => OnGroup(ctx, id, GroupWriters, g =>
        {
            if (string.Equals(g.Mail, address, StringComparison.OrdinalIgnoreCase)) return Task.FromResult(Fail(422, "address_is_primary"));
            return Task.FromResult(g.Aliases.RemoveAll(x => string.Equals(x, address, StringComparison.OrdinalIgnoreCase)) == 0
                ? Fail(404, "address_not_found") : Ok(FakeDirectoryApi.GroupJson(g)));
        }));
        a.MapDelete("/groups/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            blueId.Data.Groups.TryRemove(id, out _);
            blueId.Data.DeletedGroups[id] = (g, DateTimeOffset.UtcNow);
            return Ok(new { });
        });
        a.MapGet("/groups/deleted", async (HttpContext ctx) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            return Ok(blueId.Data.DeletedGroups.Values.Where(d => d.Group.TenantId == c.Tid && InUnits(c, d.Group)).OrderByDescending(d => d.DeletedAt).Select(d => new
            {
                id = d.Group.Id, displayName = d.Group.DisplayName, description = d.Group.Description, mail = d.Group.Mail, type = d.Group.Type,
                membership = d.Group.Membership, source = "LOCAL", deletedAt = d.DeletedAt, restoreUntil = d.DeletedAt.AddDays(30),
            }).ToList());
        });
        a.MapPost("/groups/{id}/restore", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.DeletedGroups.TryGetValue(id, out var d) || d.Group.TenantId != c.Tid || !InUnits(c, d.Group)) return Fail(404, "group_not_found");
            if (d.Group.Mail is { } mail && (blueId.Data.Groups.Values.Any(x => string.Equals(x.Mail, mail, StringComparison.OrdinalIgnoreCase))
                || blueId.Data.Users.Values.Any(u => string.Equals(u.Upn, mail, StringComparison.OrdinalIgnoreCase)))) return Fail(409, "group_mail_taken");
            blueId.Data.DeletedGroups.TryRemove(id, out _);
            blueId.Data.Groups[id] = d.Group;
            return Ok(new { group = FakeDirectoryApi.GroupJson(d.Group), skippedNestings = Array.Empty<string>() });
        });
        a.MapDelete("/groups/{id}/permanent", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.DeletedGroups.TryGetValue(id, out var d) || d.Group.TenantId != c.Tid || !InUnits(c, d.Group)) return Fail(404, "group_not_found");
            blueId.Data.DeletedGroups.TryRemove(id, out _);
            return Ok(new { });
        });
        a.MapPost("/groups/{id}/owners", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            var userId = (await ctx.Request.ReadFromJsonAsync<JsonElement>()).GetProperty("userId").GetString()!;
            if (!blueId.Data.Users.TryGetValue(userId, out var u) || u.TenantId != c.Tid || !InUnits(c, u)) return Fail(404, "user_not_found");
            if (g.Owners.Contains(userId)) return Fail(409, "owner_exists");
            g.Owners.Add(userId);
            return Ok(new { });
        });
        a.MapDelete("/groups/{id}/owners/{userId}", async (HttpContext ctx, string id, string userId) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            return g.Owners.Remove(userId) ? Ok(new { }) : Fail(404, "owner_not_found");
        });
        a.MapGet("/groups/{id}/licenses", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, [.. GroupWriters, .. LicenseWriters, "GLOBAL_READER", "HELPDESK_ADMIN"]);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            return Ok(g.Licenses.ToList());
        });
        a.MapPost("/groups/{id}/licenses", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, LicenseWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var sku = body.GetProperty("sku").GetString()!;
            if (!blueId.Data.Tenants[c.Tid].Seats.ContainsKey(sku)) return Fail(409, "license_seats_exhausted");
            if (g.Licenses.Contains(sku)) return Fail(409, "license_already_assigned");
            if (blueId.Data.DisabledPlans(c.Tid, sku, body) is not { } off) return Fail(400, "service_plan_unknown", "disabledPlans");
            g.Licenses.Add(sku);
            g.DisabledPlans[sku] = off;
            return Ok(new { });
        });
        object LicensePlans(FakeGroup g) => g.Licenses.Select(s => new
        {
            sku = s, plans = blueId.Data.Tenants[g.TenantId].ServicePlans.GetValueOrDefault(s, []).Select(p => new { id = p.Id, name = p.Name }), disabledPlans = g.DisabledPlans.GetValueOrDefault(s, []),
        }).ToList();
        a.MapGet("/groups/{id}/license-plans", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, [.. GroupWriters, .. LicenseWriters, "GLOBAL_READER", "HELPDESK_ADMIN"]);
            if (c is null) return err!;
            return blueId.Data.Groups.TryGetValue(id, out var g) && g.TenantId == c.Tid && InUnits(c, g) ? Ok(LicensePlans(g)) : Fail(404, "group_not_found");
        });
        a.MapPut("/groups/{id}/licenses/{sku}", async (HttpContext ctx, string id, string sku) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, LicenseWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            if (!g.Licenses.Contains(sku)) return Fail(404, "license_not_assigned");
            if (blueId.Data.DisabledPlans(c.Tid, sku, await ctx.Request.ReadFromJsonAsync<JsonElement>()) is not { } off) return Fail(400, "service_plan_unknown", "disabledPlans");
            g.DisabledPlans[sku] = off;
            return Ok(LicensePlans(g));
        });
        a.MapDelete("/groups/{id}/licenses/{sku}", async (HttpContext ctx, string id, string sku) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, LicenseWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            return g.Licenses.Remove(sku) ? Ok(new { }) : Fail(404, "license_not_assigned");
        });

        // GET /admin/v1/users: the directory list plus isAdmin and licensed (contract 1.23).
        a.MapGet("/me/admin-access", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, null);
            if (c is null) return err!;
            blueId.AdminAccessCalls++;
            return Ok(new
            {
                tenantPermissions = Array.Empty<string>(),
                orgUnitPermissions = c.User.ScopedAdminRoles.SelectMany(s => UnitRolePermissions.GetValueOrDefault(s.Role, [])).Distinct().ToList(),
                roles = c.User.AdminRoles.Select(r => new { role = r, scope = "TENANT", orgUnitId = (string?)null, orgUnitName = (string?)null, orgUnitIds = new List<string>(), permissions = Array.Empty<string>(), expiresAt = (DateTimeOffset?)null })
                    .Concat(c.User.ScopedAdminRoles.Select(s => new
                    {
                        role = s.Role, scope = "ORG_UNIT", orgUnitId = (string?)s.OrgUnitId, orgUnitName = (string?)blueId.Data.OrgUnits[s.OrgUnitId].Name,
                        orgUnitIds = Subtree(blueId, s.OrgUnitId).ToList(), permissions = UnitRolePermissions.GetValueOrDefault(s.Role, []), expiresAt = (DateTimeOffset?)null,
                    })).ToList(),
            });
        });
        a.MapGet("/users/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, Helpdesk);
            if (c is null) return err!;
            return Target(blueId, c, id) is { } u ? Ok(UserJson(u)) : Fail(404, "user_not_found");
        });
        a.MapGet("/users/{id}/photo", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, Helpdesk);
            return c is null ? err! : FakeDirectoryApi.PhotoOf(Target(blueId, c, id), ctx);
        });
        a.MapPut("/users/{id}/photo", async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            var sizes = body.TryGetProperty("sizes", out var s) && s.ValueKind == JsonValueKind.Object ? s.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString()) : null;
            var decoded = new Dictionary<string, byte[]>();
            if (sizes is not null)
            {
                if (!sizes.Keys.ToHashSet().SetEquals(["48", "96", "240"])) return Fail(400, "photo_sizes_required", "sizes");
                foreach (var (key, value) in sizes)
                {
                    var bytes = new byte[value?.Length ?? 0];
                    if (!Convert.TryFromBase64String(value ?? "", bytes, out var n) || n > 262_144 || SquareSide(bytes[..n]) != int.Parse(key, CultureInfo.InvariantCulture))
                        return Fail(400, "photo_invalid", "sizes." + key);
                    decoded[key] = bytes[..n];
                }
            }
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                u.PhotoSizes = decoded;
                u.Photo = sizes is null ? null : (decoded["96"], decoded["96"][0] == 0xFF ? "image/jpeg" : "image/png");
                return new { };
            });
        });
        a.MapDelete("/users/{id}/photo", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserWriters, u =>
        {
            u.Photo = null;
            return new { };
        }));
        a.MapGet("/users/{id}/member-of", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, Helpdesk);
            if (c is null) return err!;
            return Target(blueId, c, id) is null ? Fail(404, "user_not_found")
                : Ok(blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid && g.Members.Any(m => m.Id == id)).Select(FakeDirectoryApi.GroupJson).ToList());
        });
        a.MapGet("/users/{id}/licenses", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, Helpdesk);
            if (c is null) return err!;
            return Target(blueId, c, id) is { } u ? Ok(u.Licenses.Select(s => blueId.Data.LicenseJson(u, s, null)).ToList()) : Fail(404, "user_not_found");
        });
        a.MapMethods("/users/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var body = await ReadAsync(ctx);
            if (FakeDirectoryApi.ProfilePatchError(body) is { } wrong) return wrong;
            return await UserAction(ctx, blueId, id, UserWriters, u =>
            {
                // null leaves a field alone, "" clears it.
                foreach (var p in body.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)) FakeDirectoryApi.PatchProfile(u, p);
                u.Version++;
                return UserJson(u);
            });
        });
        a.MapDelete("/users/{id}", async (HttpContext ctx, string id) => await UserAction(ctx, blueId, id, UserWriters, u =>
        {
            u.DeletedAt = DateTimeOffset.UtcNow;
            return new { };
        }));
        a.MapGet("/users", async (HttpContext ctx) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, ["GLOBAL_ADMIN", "GLOBAL_READER", "USER_ADMIN", "HELPDESK_ADMIN", "LICENSE_ADMIN"]);
            if (c is null) return err!;
            var filter = FakeDirectoryApi.ParseFilter(ctx.Request.Query["filter"]);
            if (filter is null) return Fail(400, "filter_invalid");
            bool? Flag(string name) => bool.TryParse(ctx.Request.Query[name], out var v) ? v : null;
            var isAdmin = Flag("isAdmin");
            var licensed = Flag("licensed");
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? Math.Clamp(t, 1, 999) : 100;
            var all = blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null && InUnits(c, u)).Where(filter)
                .Where(u => isAdmin is null || (u.AdminRoles.Count > 0) == isAdmin)
                .Where(u => licensed is null || (u.Licenses.Count > 0) == licensed)
                .OrderBy(u => u.DisplayName, StringComparer.Ordinal).ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
            var (page, next) = FakeDirectoryApi.Paginate(all, top, ctx.Request.Query["cursor"]);
            return Ok(new { items = page.Select(FakeDirectoryApi.UserJson), nextCursor = next, count = ctx.Request.Query["count"] == "true" ? all.Count : (int?)null });
        });
        a.MapGet("/users/deleted", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            return Ok(blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is not null).Select(UserJson).ToList());
        });
        a.MapPost("/users/{id}/restore", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            if (!blueId.Data.Users.TryGetValue(id, out var u) || u.TenantId != c.Tid || u.DeletedAt is null) return Fail(404, "user_not_found");
            // Contract 1.43: the name and addresses stay reserved, so restoring never meets a conflict; the window does close.
            if (u.DeletedAt < DateTimeOffset.UtcNow.AddDays(-30)) return Fail(409, "user_restore_window_passed");
            u.DeletedAt = null;
            u.AccountEnabled = true;
            return Ok(UserJson(u));
        });
        a.MapDelete("/users/{id}/permanent", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            if (!blueId.Data.Users.TryGetValue(id, out var u) || u.TenantId != c.Tid || u.DeletedAt is null) return Fail(404, "user_not_found");
            blueId.Data.Users.TryRemove(id, out _);
            return Ok(new { });
        });

        a.MapGet("/guests", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            return Ok(blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid && u.AccountType == "GUEST" && u.DeletedAt is null).Select(GuestJson).ToList());
        });
        a.MapPost("/guests/{id}/review", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            var days = (await ReadAsync(ctx)).TryGetProperty("expiresInDays", out var d) ? d.GetInt32() : 0;
            if (days is < 1 or > 365) return Fail(400, "validation_failed", "expiresInDays");
            var g = Target(blueId, c, id);
            if (g is null || g.AccountType != "GUEST") return Fail(404, "user_not_found");
            g.GuestExpiresAt = DateTimeOffset.UtcNow.AddDays(days);
            return Ok(GuestJson(g));
        });
        a.MapPost("/guests/invitations", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var email = body.GetProperty("email").GetString()!;
            if (blueId.Data.Users.Values.Any(u => u.TenantId == c.Tid && u.DeletedAt is null && string.Equals(u.Upn, email, StringComparison.OrdinalIgnoreCase))) return Fail(409, "guest_already_invited");
            var name = body.TryGetProperty("displayName", out var dn) && dn.ValueKind == JsonValueKind.String ? dn.GetString()! : email.Split('@')[0];
            var guest = blueId.Data.AddUser(c.Tid, email, name);
            guest.AccountType = "GUEST";
            guest.InvitationState = "PENDING";
            guest.GuestExpiresAt = DateTimeOffset.UtcNow.AddDays(body.TryGetProperty("expiresInDays", out var d) ? d.GetInt32() : 30);
            return Ok(GuestJson(guest));
        });
        // Organisational units (OpenAPI admin-v1: /org-units, /users/{id}/org-unit).
        object OrgUnitJson(FakeOrgUnit o) => new { id = o.Id, parentId = o.ParentId, name = o.Name };
        a.MapGet("/org-units", async (HttpContext ctx) =>
        {
            // The whole tree, also for someone who manages the people or groups of only some units (contract 1.43, 1.48).
            var (c, err) = await UserAuthAsync(ctx, blueId, blueId.Data.HideUnitTree ? ["GLOBAL_ADMIN"] : [.. RoleReaders, "GROUPS_ADMIN"]);
            if (c is null) return err!;
            return Ok(blueId.Data.OrgUnits.Values.Where(o => o.TenantId == c.Tid).Select(OrgUnitJson).ToList());
        });
        a.MapPost("/org-units", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, OrgUnitWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var name = body.TryGetProperty("name", out var n) ? n.GetString()?.Trim() : null;
            if (string.IsNullOrEmpty(name) || name.Length > 128) return Fail(400, "validation_failed", "name");
            var parent = body.TryGetProperty("parentId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
            if (parent is not null && !(blueId.Data.OrgUnits.TryGetValue(parent, out var po) && po.TenantId == c.Tid)) return Fail(404, "org_unit_not_found", "parentId");
            if (blueId.Data.OrgUnits.Values.Any(o => o.TenantId == c.Tid && o.ParentId == parent && string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase))) return Fail(409, "org_unit_name_taken", "name");
            var unit = new FakeOrgUnit { TenantId = c.Tid, ParentId = parent, Name = name };
            blueId.Data.OrgUnits[unit.Id] = unit;
            return Ok(OrgUnitJson(unit));
        });
        a.MapMethods("/org-units/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, OrgUnitWriters);
            if (c is null) return err!;
            if (!blueId.Data.OrgUnits.TryGetValue(id, out var unit) || unit.TenantId != c.Tid) return Fail(404, "org_unit_not_found");
            var body = await ReadAsync(ctx);
            if (body.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
            {
                var name = n.GetString()!.Trim();
                if (name.Length is 0 or > 128) return Fail(400, "validation_failed", "name");
                unit.Name = name;
            }
            if (body.TryGetProperty("moveToRoot", out var root) && root.ValueKind == JsonValueKind.True) unit.ParentId = null;
            else if (body.TryGetProperty("parentId", out var p) && p.ValueKind == JsonValueKind.String)
            {
                var parent = p.GetString()!;
                if (!(blueId.Data.OrgUnits.TryGetValue(parent, out var po) && po.TenantId == c.Tid)) return Fail(404, "org_unit_not_found", "parentId");
                // A unit cannot move under itself or one of its own units.
                for (var at = parent; at is not null; at = blueId.Data.OrgUnits.TryGetValue(at, out var x) ? x.ParentId : null)
                {
                    if (at == id) return Fail(409, "org_unit_cycle", "parentId");
                }
                unit.ParentId = parent;
            }
            return Ok(OrgUnitJson(unit));
        });
        a.MapDelete("/org-units/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, OrgUnitWriters);
            if (c is null) return err!;
            if (!blueId.Data.OrgUnits.TryGetValue(id, out var unit) || unit.TenantId != c.Tid) return Fail(404, "org_unit_not_found");
            if (blueId.Data.OrgUnits.Values.Any(o => o.ParentId == id) || blueId.Data.Users.Values.Any(u => u.OrgUnitId == id) || blueId.Data.Groups.Values.Any(g => g.OrgUnitId == id)) return Fail(409, "org_unit_not_empty");
            blueId.Data.OrgUnits.TryRemove(id, out _);
            return Ok(new { id });
        });
        a.MapPut("/users/{id}/org-unit", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            if (!blueId.Data.Users.TryGetValue(id, out var u) || u.TenantId != c.Tid) return Fail(404, "user_not_found");
            var body = await ReadAsync(ctx);
            var unit = body.TryGetProperty("orgUnitId", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString() : null;
            if (unit is not null && !(blueId.Data.OrgUnits.TryGetValue(unit, out var ou) && ou.TenantId == c.Tid)) return Fail(404, "org_unit_not_found", "orgUnitId");
            u.OrgUnitId = unit;
            return Ok(UserJson(u));
        });

        a.MapPost("/resource-accounts", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, UserWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var upn = body.GetProperty("userPrincipalName").GetString()!;
            if (blueId.Data.Users.Values.Any(u => string.Equals(u.Upn, upn, StringComparison.OrdinalIgnoreCase))) return Fail(409, "upn_taken", "userPrincipalName");
            var r = blueId.Data.AddUser(c.Tid, upn, body.GetProperty("displayName").GetString()!);
            r.AccountType = "RESOURCE";
            r.ResourceKind = body.GetProperty("kind").GetString();
            r.Capacity = body.TryGetProperty("capacity", out var cap) && cap.ValueKind == JsonValueKind.Number ? cap.GetInt32() : null;
            r.Location = body.TryGetProperty("location", out var loc) && loc.ValueKind == JsonValueKind.String ? loc.GetString() : null;
            r.ManagerId = body.TryGetProperty("managerId", out var mg) ? mg.GetString() : null;
            return Ok(UserJson(r));
        });

        System.Text.Json.Nodes.JsonObject PolicyOf(string tid, string kind) => blueId.Policies.GetOrAdd(tid + "/" + kind, _ => kind switch
        {
            "password" => new() { ["minLength"] = 12, ["requireClasses"] = 0, ["blocklistEnabled"] = true, ["maxAgeDays"] = null, ["history"] = 0 },
            // Contract 1.25 default: as before, everyone, alternate then primary address, second factor if registered.
            // Contract 1.26 default: as before 1.26, admins invite anyone.
            // Contract 1.29 default: off.
            "license-auto-claim" => new() { ["enabled"] = false, ["rules"] = new System.Text.Json.Nodes.JsonArray() },
            // Contract 1.52: null fields is BlueID's usual list.
            "license-requests" => new() { ["ownProcess"] = false, ["message"] = null, ["url"] = null },
            "profile-card" => new() { ["fields"] = null },
            // Contract 1.89 default: guests reach the collaboration groups they belong to.
            "collaboration-groups" => new() { ["guestsMayAccess"] = true },
            // Contract 1.83 default: nobody early.
            "release-track" => new() { ["track"] = "STANDARD", ["groupIds"] = new System.Text.Json.Nodes.JsonArray() },
            "profile-fields" => new() { ["pronouns"] = false, ["namePronunciation"] = false },
            "guest-invitations" => new() { ["whoMayInvite"] = "ADMINS", ["ownersMayInvite"] = false, ["domainMode"] = "ALL", ["domains"] = new System.Text.Json.Nodes.JsonArray() },
            "self-service-reset" => new()
            {
                ["enabled"] = true, ["appliesTo"] = "ALL", ["groupIds"] = new System.Text.Json.Nodes.JsonArray(),
                ["emailMethods"] = new System.Text.Json.Nodes.JsonArray("ALTERNATE_EMAIL", "PRIMARY_EMAIL"), ["secondFactor"] = "IF_REGISTERED",
            },
            _ => new() { ["required"] = false, ["emailOtpAllowed"] = true, ["rememberDeviceDays"] = 30, ["passkeyAttestation"] = "none", ["appPasswordsAllowed"] = false, ["allowedAaguids"] = new System.Text.Json.Nodes.JsonArray() },
        });
        foreach (var kind in new[] { "password", "mfa", "self-service-reset", "guest-invitations", "license-auto-claim", "profile-fields", "release-track", "collaboration-groups" })
        {
            a.MapGet("/policies/" + kind, async (HttpContext ctx) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
                if (c is null) return err!;
                if (kind == "collaboration-groups" && blueId.NoCollaborationGroups) return Results.NotFound();
                return Ok(PolicyOf(c.Tid, kind).DeepClone());
            });
            a.MapPut("/policies/" + kind, async (HttpContext ctx) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, Security);
                if (c is null) return err!;
                var body = System.Text.Json.Nodes.JsonNode.Parse((await ReadAsync(ctx)).GetRawText())!.AsObject();
                if (kind == "password" && (body["minLength"]?.GetValue<int>() ?? 0) < 8) return Fail(400, "validation_failed", "minLength");
                if (kind == "mfa" && body["rememberDeviceDays"]?.GetValue<int>() is < 0 or > 90) return Fail(400, "validation_failed", "rememberDeviceDays");
                if (kind == "collaboration-groups" && body["guestsMayAccess"] is null) return Fail(400, "policy_value_invalid", "guestsMayAccess");
                if (kind == "guest-invitations")
                {
                    var mode = body["domainMode"]?.GetValue<string>() ?? PolicyOf(c.Tid, kind)["domainMode"]!.GetValue<string>();
                    var domains = body["domains"]?.AsArray().Count ?? PolicyOf(c.Tid, kind)["domains"]!.AsArray().Count;
                    if (body["whoMayInvite"]?.GetValue<string>() is { } who && who is not ("NOBODY" or "ADMINS" or "MEMBERS")) return Fail(400, "policy_value_invalid", "whoMayInvite");
                    if (mode is "ALLOW" or "BLOCK" && domains == 0) return Fail(400, "policy_value_invalid", "domains");
                }
                if (kind == "license-auto-claim" && body["rules"] is System.Text.Json.Nodes.JsonArray rules)
                {
                    // Contract 1.29: known SKU, its own resource, one SKU per resource, at most 50; GET always gives the resource.
                    if (rules.Count > 50) return Fail(400, "policy_value_invalid", "rules");
                    var seats = blueId.Data.Tenants[c.Tid].Seats;
                    var resources = new HashSet<string>(StringComparer.Ordinal);
                    for (var i = 0; i < rules.Count; i++)
                    {
                        var sku = rules[i]!["sku"]!.GetValue<string>();
                        if (!seats.ContainsKey(sku)) return Fail(400, "license_sku_unknown", $"rules[{i}].sku");
                        var resource = "https://api." + sku.Split('.')[0] + ".blue.test";
                        if (rules[i]!["resource"]?.GetValue<string>() is { } given && given != resource) return Fail(400, "policy_value_invalid", $"rules[{i}].resource");
                        if (!resources.Add(resource)) return Fail(400, "policy_value_invalid", "rules");
                        rules[i]!["resource"] = resource;
                    }
                }
                if (kind == "release-track")
                {
                    // Contract 1.83: 1 to 20 groups of the tenant with the selected track, none with the others.
                    var ids = body["groupIds"]?.AsArray().Select(g => g!.GetValue<string>()).ToList() ?? [];
                    var chosen = body["track"]?.GetValue<string>();
                    if (chosen is not ("STANDARD" or "TARGETED_ALL" or "TARGETED_SELECTED")) return Fail(400, "release_track_invalid", "track");
                    if (chosen == "TARGETED_SELECTED" ? ids.Count is 0 or > 20 || ids.Any(g => !blueId.Data.Groups.TryGetValue(g, out var of) || of.TenantId != c.Tid) : ids.Count > 0)
                        return Fail(400, "release_track_groups_invalid", "groupIds");
                }
                if (kind == "self-service-reset")
                {
                    var groups = body["groupIds"]?.AsArray().Select(g => g!.GetValue<string>()).ToList() ?? [];
                    var methods = body["emailMethods"]?.AsArray().Count ?? 0;
                    if ((body["enabled"]?.GetValue<bool>() ?? true) && methods == 0) return Fail(400, "policy_value_invalid", "emailMethods");
                    if (body["appliesTo"]?.GetValue<string>() == "GROUPS" && groups.Count is 0 or > 20) return Fail(400, "policy_value_invalid", "groupIds");
                    if (groups.Any(g => !blueId.Data.Groups.TryGetValue(g, out var grp) || grp.TenantId != c.Tid)) return Fail(400, "group_not_found", "groupIds");
                }
                if (kind == "collaboration-groups")
                {
                    foreach (var g in blueId.Data.Groups.Values.Where(g => g.TenantId == c.Tid)) g.GuestAccess = body["guestsMayAccess"]!.GetValue<bool>();
                }
                var policy = PolicyOf(c.Tid, kind);
                if (kind == "profile-fields")
                {
                    // D69: turning a field off erases what people had entered.
                    foreach (var u in blueId.Data.Users.Values.Where(u => u.TenantId == c.Tid))
                    {
                        if (body["pronouns"]?.GetValue<bool>() == false) u.Pronouns = null;
                        if (body["namePronunciation"]?.GetValue<bool>() == false) u.NamePronunciation = null;
                    }
                }
                foreach (var (k, v) in body.ToList()) policy[k] = v?.DeepClone();
                return Ok(policy.DeepClone());
            });
        }
        // Contract 1.52 (B-44): the fields of a person's card.
        string[] usual = ["pronouns", "namePronunciation", "jobTitle", "department", "office", "manager", "mail", "businessPhone", "mobilePhone"];
        (string Name, string? Label, string Type)[] cardFields =
        [
            .. new[] { "jobTitle", "department", "office", "orgUnit" }.Select(n => (n, (string?)null, "TEXT")), ("manager", null, "PERSON"), ("mail", null, "EMAIL"), ("businessPhone", null, "PHONE"),
            ("mobilePhone", null, "PHONE"), ("timeZone", null, "TIME_ZONE"), ("pronouns", null, "TEXT"), ("namePronunciation", null, "TEXT"), ("employeeId", null, "TEXT"), ("employeeHireDate", null, "DATE"),
            ("extensions.costCenter", "Cost center", "TEXT"),
        ];
        object CardJson(string tid)
        {
            var fields = PolicyOf(tid, "profile-card")["fields"]?.AsArray().Select(f => f!.GetValue<string>()).ToArray();
            return new { fields = fields ?? usual, isDefault = fields is null, available = cardFields.Select(f => new { name = f.Name, label = f.Label, type = f.Type }) };
        }
        // Contract 1.57 (B-49): the organization's own way to ask for a license.
        a.MapGet("/policies/license-requests", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return blueId.Data.OwnRequestProcessSupported ? Ok(PolicyOf(c.Tid, "license-requests").DeepClone()) : Results.NotFound();
        });
        a.MapPut("/policies/license-requests", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var body = System.Text.Json.Nodes.JsonNode.Parse((await ReadAsync(ctx)).GetRawText())!.AsObject();
            var text = body["message"]?.GetValue<string>();
            if (body["ownProcess"]!.GetValue<bool>() && string.IsNullOrWhiteSpace(text) || text?.Length > 1000) return Fail(400, "license_request_policy_message_invalid", "message");
            if (body["url"]?.GetValue<string>() is { } url && !url.StartsWith("https://", StringComparison.Ordinal)) return Fail(400, "license_request_policy_url_invalid", "url");
            var policy = PolicyOf(c.Tid, "license-requests");
            foreach (var k in new[] { "ownProcess", "message", "url" }) policy[k] = body[k]?.DeepClone();
            return Ok(policy.DeepClone());
        });
        a.MapGet("/policies/profile-card", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return blueId.Data.ProfileCardSupported ? Ok(CardJson(c.Tid)) : Results.NotFound();
        });
        a.MapPut("/policies/profile-card", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var fields = (await ReadAsync(ctx)).GetProperty("fields");
            var names = fields.ValueKind == JsonValueKind.Null ? null : fields.EnumerateArray().Select(f => f.GetString()!).ToList();
            if (names is not null && (names.Distinct().Count() != names.Count || names.Any(n => cardFields.All(f => f.Name != n)))) return Fail(400, "profile_card_field_invalid", "fields");
            PolicyOf(c.Tid, "profile-card")["fields"] = System.Text.Json.Nodes.JsonNode.Parse(fields.GetRawText());
            return Ok(CardJson(c.Tid));
        });
        // Contract 1.28 (B-22): group naming and expiry, with ETag/If-Match.
        string GroupPolicyEtag(string tid) => "\"gp" + blueId.GroupPolicyVersions.GetOrAdd(tid, 1) + "\"";
        System.Text.Json.Nodes.JsonObject GroupPolicyOf(string tid) => blueId.Policies.GetOrAdd(tid + "/groups", _ => new()
        {
            ["naming"] = new System.Text.Json.Nodes.JsonObject { ["prefix"] = "", ["suffix"] = "", ["blockedWords"] = new System.Text.Json.Nodes.JsonArray() },
            ["expiration"] = new System.Text.Json.Nodes.JsonObject { ["enabled"] = false, ["days"] = 365, ["appliesTo"] = "ALL", ["groupIds"] = new System.Text.Json.Nodes.JsonArray(), ["since"] = null },
        });
        (string Name, IResult? Error) NameByPolicy(string tid, string name)
        {
            var naming = GroupPolicyOf(tid)["naming"]!;
            var words = naming["blockedWords"]!.AsArray().Select(w => w!.GetValue<string>()).ToList();
            var tokens = System.Text.RegularExpressions.Regex.Split(name.ToLowerInvariant(), @"\W+").Where(t => t.Length > 0).ToList();
            foreach (var w in words)
            {
                var parts = w.ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                for (var i = 0; i + parts.Length <= tokens.Count; i++)
                {
                    if (tokens.Skip(i).Take(parts.Length).SequenceEqual(parts)) return (name, Fail(400, "group_name_blocked", "displayName"));
                }
            }
            var prefix = naming["prefix"]!.GetValue<string>();
            var suffix = naming["suffix"]!.GetValue<string>();
            if (prefix.Length > 0 && !name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) name = prefix + name;
            if (suffix.Length > 0 && !name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) name += suffix;
            return name.Length > 256 ? (name, Fail(400, "group_name_policy", "displayName")) : (name, null);
        }
        a.MapGet("/policies/groups", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return FakeDirectoryApi.Ok(GroupPolicyOf(c.Tid).DeepClone(), GroupPolicyEtag(c.Tid), ctx: ctx);
        });
        a.MapPut("/policies/groups", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (ifMatch.Length > 0 && ifMatch != GroupPolicyEtag(c.Tid)) return Fail(412, "etag_mismatch");
            var body = System.Text.Json.Nodes.JsonNode.Parse((await ReadAsync(ctx)).GetRawText())!.AsObject();
            var naming = body["naming"]!.AsObject();
            var exp = body["expiration"]!.AsObject();
            if ((naming["prefix"]?.GetValue<string>() ?? "").Length > 50) return Fail(400, "policy_value_invalid", "naming.prefix");
            if (exp["days"]!.GetValue<int>() is < 30 or > 3650) return Fail(400, "policy_value_invalid", "expiration.days");
            var groups = exp["groupIds"]?.AsArray().Select(g => g!.GetValue<string>()).ToList() ?? [];
            if (groups.Any(g => !blueId.Data.Groups.TryGetValue(g, out var grp) || grp.TenantId != c.Tid)) return Fail(400, "group_not_found", "expiration.groupIds");
            var old = GroupPolicyOf(c.Tid)["expiration"]!;
            var expiryChanged = old["enabled"]!.GetValue<bool>() != exp["enabled"]!.GetValue<bool>() || old["days"]!.GetValue<int>() != exp["days"]!.GetValue<int>()
                || old["appliesTo"]!.GetValue<string>() != exp["appliesTo"]!.GetValue<string>();
            exp["since"] = expiryChanged ? DateTimeOffset.UtcNow : old["since"]?.DeepClone();
            var policy = new System.Text.Json.Nodes.JsonObject { ["naming"] = naming.DeepClone(), ["expiration"] = exp.DeepClone() };
            blueId.Policies[c.Tid + "/groups"] = policy;
            blueId.GroupPolicyVersions.AddOrUpdate(c.Tid, 2, (_, v) => v + 1);
            return FakeDirectoryApi.Ok(policy.DeepClone(), GroupPolicyEtag(c.Tid), ctx: ctx);
        });
        object Expiration(FakeGroup g)
        {
            var exp = GroupPolicyOf(g.TenantId)["expiration"]!;
            var ids = exp["groupIds"]!.AsArray().Select(x => x!.GetValue<string>()).ToList();
            var covered = exp["enabled"]!.GetValue<bool>() && (exp["appliesTo"]!.GetValue<string>() == "ALL" || ids.Contains(g.Id));
            DateTimeOffset? renewed = blueId.GroupRenewals.TryGetValue(g.Id, out var r) ? r : null;
            DateTimeOffset? expires = null;
            if (covered)
            {
                var since = exp["since"]?.GetValue<DateTimeOffset>() ?? DateTimeOffset.UtcNow;
                var byDays = (renewed ?? since).AddDays(exp["days"]!.GetValue<int>());
                expires = byDays < since.AddDays(30) ? since.AddDays(30) : byDays;
            }
            return new { groupId = g.Id, covered, expiresAt = expires, renewedAt = renewed };
        }
        a.MapGet("/groups/{id}/expiration", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, [.. GroupWriters, "GLOBAL_READER", "HELPDESK_ADMIN"]);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            return Ok(Expiration(g));
        });
        a.MapPost("/groups/{id}/renew", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await UserAuthAsync(ctx, blueId, GroupWriters);
            if (c is null) return err!;
            if (!blueId.Data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !InUnits(c, g)) return Fail(404, "group_not_found");
            blueId.GroupRenewals[g.Id] = DateTimeOffset.UtcNow;
            return Ok(Expiration(g));
        });

        // Provisioning and federation (contract 4.3, 4.4): policies.read.
        a.MapGet("/provisioning", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return Ok(new
            {
                clients = blueId.ProvisioningClients.GetOrAdd(c.Tid, _ => []).DeepClone(), scimBaseUrl = "https://id.blue.test/scim/v2/" + c.Tid,
                agentBaseUrl = "https://id.blue.test/agent/v1/" + c.Tid, tenantId = c.Tid,
            });
        });
        a.MapGet("/federation", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return Ok(new
            {
                providers = blueId.IdentityProviders.GetOrAdd(c.Tid, _ => []).DeepClone(),
                serviceProvider = new { oidcRedirectUri = "https://id.blue.test/federation/oidc/callback", samlEntityId = "https://id.blue.test/federation/saml", samlAcsUrl = "https://id.blue.test/federation/saml/acs", samlMetadataUrl = "https://id.blue.test/federation/saml/metadata", samlSloUrl = (string?)null, samlCertificates = Array.Empty<object>() },
            });
        });

        // Cross-tenant settings (contract 4.1, 4.6): unset = guests in/out, no MFA trust, external access and direct connect off.
        System.Text.Json.Nodes.JsonObject CrossOf(string tid) => blueId.Policies.GetOrAdd(tid + "/cross-tenant", _ => new()
        {
            ["default"] = new System.Text.Json.Nodes.JsonObject
            {
                ["inboundAllowed"] = true, ["inboundTrustMfa"] = false, ["outboundAllowed"] = true, ["externalAccessInbound"] = false,
                ["externalAccessOutbound"] = false, ["directConnectInbound"] = false, ["directConnectOutbound"] = false,
            },
            ["partners"] = new System.Text.Json.Nodes.JsonArray(),
        });
        string[] product4 = ["externalAccessInbound", "externalAccessOutbound", "directConnectInbound", "directConnectOutbound"];
        a.MapGet("/policies/cross-tenant", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            if (c is null) return err!;
            return Ok(CrossOf(c.Tid).DeepClone());
        });
        a.MapPut("/policies/cross-tenant", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var body = System.Text.Json.Nodes.JsonNode.Parse((await ReadAsync(ctx)).GetRawText())!.AsObject();
            var policy = CrossOf(c.Tid);
            var partnerId = body["partnerTenantId"]?.GetValue<string>();
            if (body["partnerDomain"]?.GetValue<string>() is { } domain)
            {
                partnerId = blueId.Data.Tenants.Values.FirstOrDefault(t => t.Domains.Any(d => string.Equals(d.Name, domain, StringComparison.OrdinalIgnoreCase)))?.Id;
                if (partnerId is null) return Fail(404, "partner_not_found", "partnerDomain");
            }
            if (partnerId == c.Tid) return Fail(400, "partner_is_self", "partnerDomain");
            System.Text.Json.Nodes.JsonObject target;
            if (partnerId is null) target = policy["default"]!.AsObject();
            else
            {
                if (!blueId.Data.Tenants.TryGetValue(partnerId, out var pt)) return Fail(404, "partner_not_found", "partnerTenantId");
                var partners = policy["partners"]!.AsArray();
                var row = partners.FirstOrDefault(p => p!["tenantId"]!.GetValue<string>() == partnerId)?.AsObject();
                if (row is null)
                {
                    row = new System.Text.Json.Nodes.JsonObject { ["tenantId"] = partnerId, ["name"] = pt.Name, ["settings"] = new System.Text.Json.Nodes.JsonObject() };
                    foreach (var k in product4) row["settings"]![k] = null;
                    partners.Add(row);
                }
                target = row["settings"]!.AsObject();
            }
            foreach (var k in new[] { "inboundAllowed", "inboundTrustMfa", "outboundAllowed" }) target[k] = body[k]?.DeepClone();
            // Product values: not sent = unchanged (contract 4.6).
            foreach (var k in product4) if (body.ContainsKey(k) && (partnerId is not null || body[k] is not null)) target[k] = body[k]?.DeepClone();
            return Ok(policy.DeepClone());
        });
        a.MapDelete("/policies/cross-tenant/partners/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var partners = CrossOf(c.Tid)["partners"]!.AsArray();
            var row = partners.FirstOrDefault(p => p!["tenantId"]!.GetValue<string>() == id);
            if (row is null) return Fail(404, "cross_tenant_policy_not_found");
            partners.Remove(row);
            return Ok(CrossOf(c.Tid).DeepClone());
        });

        // Enterprise apps (contract 4.5): apps.read for admins, security and app admins; apps.write for global and app admins.
        string[] appReaders = ["GLOBAL_ADMIN", "GLOBAL_READER", "APP_ADMIN", "SECURITY_ADMIN"];
        string[] appWriters = ["GLOBAL_ADMIN", "APP_ADMIN"];
        object AppAssignment(string id, (string? UserId, string? GroupId) x) => new
        {
            id, userId = x.UserId, userPrincipalName = x.UserId is null ? null : blueId.Data.Users.GetValueOrDefault(x.UserId)?.Upn,
            groupId = x.GroupId, groupName = x.GroupId is null ? null : blueId.Data.Groups.GetValueOrDefault(x.GroupId)?.DisplayName,
        };
        object SamlDto(FakeEnterpriseApp x) => new
        {
            id = x.Id, name = x.Name, entityId = x.EntityId, acsUrl = x.AcsUrl, nameIdFormat = "emailAddress", attributes = Array.Empty<object>(),
            assignmentRequired = x.AssignmentRequired, enabled = x.Enabled, assignments = x.Assignments.Count, provisioning = Provisioning(x),
            launchUrl = "https://id.blue.test/saml/" + x.TenantId + "/apps/" + x.Id + "/start", sloUrl = x.SloUrl,
            signingCertificate = (object?)null, encryptionCertificate = (object?)null, encryptionMethod = "aes256-gcm",
        };
        object? Provisioning(FakeEnterpriseApp x) => x.ProvisioningUrl is null ? null : new { targetUrl = x.ProvisioningUrl, enabled = x.ProvisioningEnabled, lastRunAt = (DateTimeOffset?)null };
        List<(string Thumbprint, DateTimeOffset NotAfter, bool Active)> Certs(string tid) =>
            blueId.SamlCertificates.GetOrAdd(tid, _ => [("AB12CD34", DateTimeOffset.UtcNow.AddYears(3), true)]);
        FakeEnterpriseApp? AppOf(Caller c, string id) => blueId.EnterpriseApps.TryGetValue(id, out var x) && x.TenantId == c.Tid ? x : null;
        a.MapGet("/enterprise-apps", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            var apps = blueId.EnterpriseApps.Values.Where(x => x.TenantId == c.Tid).OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
            return Ok(new
            {
                idp = new
                {
                    entityId = "https://id.blue.test/saml/" + c.Tid, ssoUrl = "https://id.blue.test/saml/" + c.Tid + "/sso",
                    metadataUrl = "https://id.blue.test/saml/" + c.Tid + "/metadata", sloUrl = "https://id.blue.test/saml/" + c.Tid + "/slo",
                    certificates = Certs(c.Tid).Select(x => new { thumbprint = x.Thumbprint, notAfter = x.NotAfter, active = x.Active }).ToList(),
                },
                saml = apps.Where(x => x.Kind == "SAML").Select(SamlDto),
                oidc = apps.Where(x => x.Kind == "OIDC").Select(x => new { id = x.Id, name = x.Name, clientId = x.ClientId, assignmentRequired = x.AssignmentRequired, assignments = x.Assignments.Count, provisioning = Provisioning(x) }),
            });
        });
        async Task<IResult> SaveSaml(HttpContext ctx, string? id)
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            string? Str(string name) => body.TryGetProperty(name, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            var app = id is null ? new FakeEnterpriseApp { TenantId = c.Tid, Kind = "SAML" } : AppOf(c, id);
            if (app is null || app.Kind != "SAML") return Fail(404, "application_not_found");
            var entityId = Str("entityId");
            var acs = Str("acsUrl");
            if (Str("metadataXml") is { } xml)
            {
                // The SP's metadata: entityID and the HTTP-POST ACS (contract 1.21); fields sent alongside win.
                var doc = System.Xml.Linq.XDocument.Parse(xml);
                entityId ??= doc.Root?.Attribute("entityID")?.Value;
                acs ??= doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "AssertionConsumerService")?.Attribute("Location")?.Value;
            }
            if (string.IsNullOrEmpty(entityId)) return Fail(400, "validation_failed", "entityId");
            if (string.IsNullOrEmpty(acs)) return Fail(400, "validation_failed", "acsUrl");
            if (blueId.EnterpriseApps.Values.Any(x => x.TenantId == c.Tid && x.Kind == "SAML" && x.EntityId == entityId && x.Id != app.Id)) return Fail(409, "saml_entity_taken");
            app.Name = Str("name") ?? app.Name;
            app.EntityId = entityId;
            app.AcsUrl = acs;
            if (body.TryGetProperty("sloUrl", out var slo)) app.SloUrl = slo.ValueKind == System.Text.Json.JsonValueKind.String ? (slo.GetString() is { Length: > 0 } url ? url : null) : app.SloUrl;
            app.AssignmentRequired = body.TryGetProperty("assignmentRequired", out var req) && req.GetBoolean();
            app.Enabled = !body.TryGetProperty("enabled", out var en) || en.GetBoolean();
            blueId.EnterpriseApps[app.Id] = app;
            return Ok(SamlDto(app));
        }
        // A block that returns: an expression lambda over HttpContext alone binds as a RequestDelegate and drops the result.
        a.MapPost("/enterprise-apps/saml", async (HttpContext ctx) => { return await SaveSaml(ctx, null); });
        a.MapPut("/enterprise-apps/saml/{id}", async (HttpContext ctx, string id) => await SaveSaml(ctx, id));
        a.MapDelete("/enterprise-apps/saml/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, id) is not { Kind: "SAML" }) return Fail(404, "application_not_found");
            blueId.EnterpriseApps.TryRemove(id, out _);
            return Ok(new { });
        });
        a.MapPut("/enterprise-apps/oidc/{id}/assignment-required", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, id) is not { Kind: "OIDC" } app) return Fail(404, "application_not_found");
            app.AssignmentRequired = (await ReadAsync(ctx)).GetProperty("required").GetBoolean();
            return Ok(new { });
        });
        a.MapPut("/enterprise-apps/{appId}/provisioning", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { } app) return Fail(404, "application_not_found");
            var body = await ReadAsync(ctx);
            var url = body.GetProperty("targetUrl").GetString();
            var token = body.TryGetProperty("token", out var t) && t.ValueKind == System.Text.Json.JsonValueKind.String ? t.GetString() : null;
            if (token is null && url != app.ProvisioningUrl) return Results.Json(new { success = false, data = (object?)null, message = "validation_failed", errors = new[] { new { code = "outbound_token_required_for_new_url", field = "token" } } }, statusCode: 400);
            app.ProvisioningUrl = url;
            app.ProvisioningToken = token ?? app.ProvisioningToken;
            app.ProvisioningEnabled = body.GetProperty("enabled").GetBoolean();
            return Ok(new { });
        });
        a.MapDelete("/enterprise-apps/{appId}/provisioning", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { } app) return Fail(404, "application_not_found");
            (app.ProvisioningUrl, app.ProvisioningToken, app.ProvisioningEnabled) = (null, null, false);
            return Ok(new { });
        });
        a.MapPost("/enterprise-apps/saml-certificate/rotate", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var certs = Certs(c.Tid);
            lock (certs)
            {
                for (var i = 0; i < certs.Count; i++) certs[i] = certs[i] with { Active = false };
                certs.Add((Convert.ToHexString(Guid.NewGuid().ToByteArray())[..8], DateTimeOffset.UtcNow.AddYears(3), true));
            }
            return Ok(new { });
        });
        string AppName(string applicationId) => blueId.PublisherApps.Values.FirstOrDefault(x => x.Id == applicationId).Name ?? applicationId;
        a.MapGet("/consents", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            return Ok(blueId.Consents.Where(x => x.Value.TenantId == c.Tid).OrderBy(x => x.Value.GrantedAt).Select(x => new
            {
                id = x.Key, applicationId = x.Value.ApplicationId, application = AppName(x.Value.ApplicationId), userId = x.Value.UserId,
                userPrincipalName = x.Value.UserId is { } uid && blueId.Data.Users.TryGetValue(uid, out var u) ? u.Upn : null, scopes = x.Value.Scopes, grantedAt = x.Value.GrantedAt,
            }).ToList());
        });
        a.MapPost("/consents", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var appId = body.GetProperty("applicationId").GetString()!;
            if (!blueId.PublisherApps.Values.Any(x => x.Id == appId)) return Fail(404, "application_not_found", "applicationId");
            var scopes = body.GetProperty("scopes").EnumerateArray().Select(x => x.GetString()!).ToArray();
            var id = Guid.NewGuid().ToString();
            blueId.Consents[id] = (c.Tid, appId, null, scopes, DateTimeOffset.UtcNow);
            return Ok(new { id, applicationId = appId, application = AppName(appId), userId = (string?)null, userPrincipalName = (string?)null, scopes, grantedAt = DateTimeOffset.UtcNow });
        });
        a.MapDelete("/consents/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (!blueId.Consents.TryGetValue(id, out var x) || x.TenantId != c.Tid) return Fail(404, "consent_not_found");
            blueId.Consents.TryRemove(id, out _);
            return Ok(new { });
        });
        // Catalog listings and their review (1.35, B-30).
        object ListingDto(FakeListing? l) => new
        {
            listed = l?.Listed ?? false, status = l?.Status, reviewReason = l?.ReviewReason, description = l?.Description, category = l?.Category,
            homepageUrl = l?.HomepageUrl, privacyUrl = l?.PrivacyUrl, termsUrl = l?.TermsUrl, submittedAt = l?.SubmittedAt, reviewedAt = (DateTimeOffset?)null,
            visible = l is { Listed: true, Status: "LISTED" },
        };
        object ReviewDto(FakeEnterpriseApp x)
        {
            var l = x.Listing!;
            var domain = blueId.Data.Tenants.TryGetValue(x.TenantId, out var t) ? t.Domains.Where(d => d.IsDefault).Select(d => d.Name).FirstOrDefault() : null;
            return new
            {
                applicationId = x.Id, clientId = x.ClientId, application = x.Name, publisher = t?.Name ?? x.TenantId, publisherTenantId = x.TenantId,
                publisherDomain = domain, verifiedPublisher = domain is not null, description = l.Description, category = l.Category, logoUrl = (string?)null,
                homepageUrl = l.HomepageUrl, privacyUrl = l.PrivacyUrl, termsUrl = l.TermsUrl, scopes = new[] { "openid", "profile" },
                redirectUris = new[] { "https://" + (domain ?? "example.com") + "/signin" }, submittedAt = l.SubmittedAt, status = l.Status, reviewReason = l.ReviewReason,
                previous = l.Previous is { } p ? new { application = p.Name, publisher = t?.Name, description = p.Description, category = (string?)null, homepageUrl = (string?)null, privacyUrl = (string?)null, termsUrl = (string?)null, scopes = (string[]?)null, redirectUris = (string[]?)null } : null,
            };
        }
        a.MapGet("/applications/{appId}/listing", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { Kind: "OIDC" } app) return Fail(404, "application_not_found");
            return Ok(ListingDto(app.Listing));
        });
        a.MapPut("/applications/{appId}/listing", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { Kind: "OIDC" } app) return Fail(404, "application_not_found");
            if (!app.MultiTenant) return Fail(422, "app_not_multitenant");
            var b = await ReadAsync(ctx);
            string? S(string k) => b.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            var l = app.Listing ??= new FakeListing();
            if (l.Status == "LISTED") l.Previous = (app.Name, l.Description);
            l.Listed = b.GetProperty("listed").GetBoolean();
            (l.Description, l.Category, l.HomepageUrl, l.PrivacyUrl, l.TermsUrl) = (S("description"), S("category"), S("homepageUrl"), S("privacyUrl"), S("termsUrl"));
            if (l.Listed) (l.Status, l.ReviewReason, l.SubmittedAt) = ("PENDING_REVIEW", null, DateTimeOffset.UtcNow);
            return Ok(ListingDto(l));
        });
        a.MapGet("/platform/catalog-reviews", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            var status = ctx.Request.Query["status"].ToString();
            return Ok(blueId.EnterpriseApps.Values.Where(x => x.Listing is { Listed: true } l && l.Status == status).OrderBy(x => x.Listing!.SubmittedAt).Select(ReviewDto).ToList());
        });
        a.MapPost("/platform/catalog-reviews/{appId}/{decision}", async (HttpContext ctx, string appId, string decision) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            if (!blueId.EnterpriseApps.TryGetValue(appId, out var app) || app.Listing is not { Listed: true } l) return Fail(404, "catalog_review_not_found");
            if (l.Status != "PENDING_REVIEW") return Fail(409, "catalog_review_decided");
            if (decision == "approve") (l.Status, l.ReviewReason) = ("LISTED", null);
            else if (decision == "reject") (l.Status, l.ReviewReason) = ("REJECTED", (await ReadAsync(ctx)).GetProperty("reason").GetString());
            else return Fail(404, "not_found");
            return Ok(ReviewDto(app));
        });

        // App catalog (1.35, B-30): approved listings only, two a page.
        a.MapGet("/applications/catalog", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            var search = ctx.Request.Query["search"].ToString();
            var category = ctx.Request.Query["category"].ToString();
            var offset = int.TryParse(ctx.Request.Query["cursor"], out var o) ? o : 0;
            var added = blueId.ExternalApps.GetOrAdd(c.Tid, _ => new());
            var blocked = blueId.BlockedApps.GetOrAdd(c.Tid, _ => new());
            var all = blueId.Catalog.Where(x => blueId.PublisherApps.ContainsKey(x.Key)).Select(x => (ClientId: x.Key, App: blueId.PublisherApps[x.Key], Listing: x.Value))
                .Where(x => category.Length == 0 || x.Listing.Category == category)
                .Where(x => search.Length == 0 || x.App.Name.Contains(search, StringComparison.OrdinalIgnoreCase) || x.App.Publisher.Contains(search, StringComparison.OrdinalIgnoreCase))
                .OrderBy(x => x.App.Name, StringComparer.Ordinal).ToList();
            var items = all.Skip(offset).Take(2).Select(x => new
            {
                applicationId = x.App.Id, clientId = x.ClientId, application = x.App.Name, publisher = x.App.Publisher, publisherDomain = x.Listing.Domain,
                verifiedPublisher = x.Listing.Verified, description = x.Listing.Description, category = x.Listing.Category, logoUrl = (string?)null,
                homepageUrl = "https://" + (x.Listing.Domain ?? "example.com"), privacyUrl = "https://" + (x.Listing.Domain ?? "example.com") + "/privacy",
                termsUrl = "https://" + (x.Listing.Domain ?? "example.com") + "/terms", scopes = x.Listing.Scopes, adminConsentScopes = x.Listing.AdminScopes,
                added = added.ContainsKey(x.App.Id), blocked = blocked.ContainsKey(x.App.Id),
                consented = blueId.Consents.Values.Any(k => k.TenantId == c.Tid && k.ApplicationId == x.App.Id && k.UserId is null),
            }).ToList();
            return Ok(new { items, nextCursor = offset + 2 < all.Count ? (offset + 2).ToString(System.Globalization.CultureInfo.InvariantCulture) : null });
        });

        // Blocked apps (1.34, B-29).
        a.MapGet("/applications/blocked", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            var blocked = blueId.BlockedApps.GetOrAdd(c.Tid, _ => new());
            return Ok(blocked.OrderBy(x => x.Value.At).Select(x => new
            {
                applicationId = x.Key, application = AppName(x.Key), publisher = blueId.PublisherApps.Values.FirstOrDefault(p => p.Id == x.Key).Publisher,
                blockedAt = x.Value.At, blockedBy = x.Value.By, reason = x.Value.Reason,
            }).ToList());
        });
        a.MapPost("/applications/blocked", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var appId = body.GetProperty("applicationId").GetString()!;
            if (appId == FakeBlueId.FirstPartyAppId) return Fail(422, "app_not_blockable", "applicationId");
            if (!blueId.PublisherApps.Values.Any(x => x.Id == appId)) return Fail(404, "application_not_found", "applicationId");
            var reason = body.TryGetProperty("reason", out var rv) && rv.ValueKind == JsonValueKind.String ? rv.GetString() : null;
            var at = DateTimeOffset.UtcNow;
            // Blocking again only updates the reason.
            blueId.BlockedApps.GetOrAdd(c.Tid, _ => new()).AddOrUpdate(appId, (at, c.User.Id, reason), (_, old) => (old.At, old.By, reason));
            var x = blueId.BlockedApps[c.Tid][appId];
            return Ok(new { applicationId = appId, application = AppName(appId), publisher = blueId.PublisherApps.Values.First(p => p.Id == appId).Publisher, blockedAt = x.At, blockedBy = x.By, reason = x.Reason });
        });
        a.MapDelete("/applications/blocked/{appId}", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (!blueId.BlockedApps.GetOrAdd(c.Tid, _ => new()).TryRemove(appId, out _)) return Fail(404, "app_not_blocked");
            return Ok(new { });
        });

        // Admin consent requests (1.33, B-28).
        object RequestJson(FakeConsentRequest r) => new
        {
            id = r.Id, applicationId = r.ApplicationId, application = AppName(r.ApplicationId),
            publisher = blueId.PublisherApps.Values.FirstOrDefault(x => x.Id == r.ApplicationId).Publisher,
            scopes = r.Scopes, requestedBy = new { userId = r.UserId, userPrincipalName = blueId.Data.Users.TryGetValue(r.UserId, out var u) ? u.Upn : null },
            reason = r.Reason, requestedAt = r.RequestedAt, status = r.Status, decidedAt = r.DecidedAt, decidedBy = r.DecidedBy, decisionReason = r.DecisionReason,
        };
        a.MapGet("/consent-requests", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            var status = ctx.Request.Query["status"].ToString();
            if (status.Length > 0 && status is not ("PENDING" or "APPROVED" or "DENIED")) return Fail(400, "status_invalid", "status");
            return Ok(blueId.ConsentRequests.Values.Where(r => r.TenantId == c.Tid && (status.Length == 0 || r.Status == status))
                .OrderByDescending(r => r.RequestedAt).Take(500).Select(RequestJson).ToList());
        });
        a.MapPost("/consent-requests/{id}/approve", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (!blueId.ConsentRequests.TryGetValue(id, out var r) || r.TenantId != c.Tid) return Fail(404, "consent_request_not_found");
            if (r.Status != "PENDING") return Fail(409, "consent_request_decided");
            // As POST /consents for the whole organization, the request's scopes merged into the admin consent (nothing removed).
            var existing = blueId.Consents.FirstOrDefault(x => x.Value.TenantId == c.Tid && x.Value.ApplicationId == r.ApplicationId && x.Value.UserId is null);
            var granted = (existing.Value.Scopes ?? []).Union(r.Scopes, StringComparer.Ordinal).ToArray();
            blueId.Consents[existing.Key ?? Guid.NewGuid().ToString()] = (c.Tid, r.ApplicationId, null, granted, DateTimeOffset.UtcNow);
            foreach (var other in blueId.ConsentRequests.Values.Where(x => x.TenantId == c.Tid && x.ApplicationId == r.ApplicationId && x.Status == "PENDING" && x.Scopes.All(granted.Contains)))
                (other.Status, other.DecidedAt, other.DecidedBy) = ("APPROVED", DateTimeOffset.UtcNow, c.User.Id);
            return Ok(RequestJson(r));
        });
        a.MapPost("/consent-requests/{id}/deny", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var reason = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("reason", out var rv) && rv.ValueKind == JsonValueKind.String ? rv.GetString() : null;
            if (reason is { Length: > 500 }) return Fail(400, "consent_request_reason_invalid", "reason");
            if (!blueId.ConsentRequests.TryGetValue(id, out var r) || r.TenantId != c.Tid) return Fail(404, "consent_request_not_found");
            if (r.Status != "PENDING") return Fail(409, "consent_request_decided");
            // Decided per application: every pending request for it is denied with the same reason.
            foreach (var other in blueId.ConsentRequests.Values.Where(x => x.TenantId == c.Tid && x.ApplicationId == r.ApplicationId && x.Status == "PENDING"))
                (other.Status, other.DecidedAt, other.DecidedBy, other.DecisionReason) = ("DENIED", DateTimeOffset.UtcNow, c.User.Id, reason);
            return Ok(RequestJson(r));
        });
        a.MapGet("/applications/external", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            var added = blueId.ExternalApps.GetOrAdd(c.Tid, _ => new());
            return Ok(blueId.PublisherApps.Where(p => added.ContainsKey(p.Value.Id))
                .Select(p => new { applicationId = p.Value.Id, clientId = p.Key, name = p.Value.Name, publisher = p.Value.Publisher, addedAt = added[p.Value.Id] }).ToList());
        });
        a.MapPost("/applications/external", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var clientId = (await ReadAsync(ctx)).GetProperty("clientId").GetString()!;
            if (!blueId.PublisherApps.TryGetValue(clientId, out var app)) return Fail(404, "application_not_found", "clientId");
            if (!app.MultiTenant) return Fail(422, "application_not_multi_tenant", "clientId");
            if (blueId.BlockedApps.TryGetValue(c.Tid, out var blockedHere) && blockedHere.ContainsKey(app.Id)) return Fail(409, "app_blocked", "clientId");
            var added = blueId.ExternalApps.GetOrAdd(c.Tid, _ => new());
            if (!added.TryAdd(app.Id, DateTimeOffset.UtcNow)) return Fail(409, "application_already_added", "clientId");
            return Ok(new { applicationId = app.Id, clientId, name = app.Name, publisher = app.Publisher, addedAt = added[app.Id] });
        });
        a.MapDelete("/applications/external/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (!blueId.ExternalApps.GetOrAdd(c.Tid, _ => new()).TryRemove(id, out _)) return Fail(404, "application_not_found");
            return Ok(new { });
        });
        a.MapGet("/enterprise-apps/{appId}/assignments", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appReaders);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { } app) return Fail(404, "application_not_found");
            return Ok(app.Assignments.Select(kv => AppAssignment(kv.Key, kv.Value)).ToList());
        });
        a.MapPost("/enterprise-apps/{appId}/assignments", async (HttpContext ctx, string appId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            if (AppOf(c, appId) is not { } app) return Fail(404, "application_not_found");
            var body = await ReadAsync(ctx);
            var userId = body.TryGetProperty("userId", out var u) && u.ValueKind == System.Text.Json.JsonValueKind.String ? u.GetString() : null;
            var groupId = body.TryGetProperty("groupId", out var g) && g.ValueKind == System.Text.Json.JsonValueKind.String ? g.GetString() : null;
            if (userId is not null && Target(blueId, c, userId) is null) return Fail(404, "user_not_found", "userId");
            if (groupId is not null && (!blueId.Data.Groups.TryGetValue(groupId, out var grp) || grp.TenantId != c.Tid)) return Fail(404, "group_not_found", "groupId");
            if (app.Assignments.Values.Any(x => x.UserId == userId && x.GroupId == groupId)) return Fail(409, "assignment_exists");
            var id = Guid.NewGuid().ToString();
            app.Assignments[id] = (userId, groupId);
            return Ok(AppAssignment(id, app.Assignments[id]));
        });
        a.MapDelete("/enterprise-apps/assignments/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, appWriters);
            if (c is null) return err!;
            var app = blueId.EnterpriseApps.Values.FirstOrDefault(x => x.TenantId == c.Tid && x.Assignments.ContainsKey(id));
            if (app is null) return Fail(404, "assignment_not_found");
            app.Assignments.TryRemove(id, out _);
            return Ok(new { });
        });

        a.MapGet("/policies/tokens", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var p = blueId.TokenPolicies.GetValueOrDefault(c.Tid);
            return Ok(new { accessTokenMinutes = p.Access, refreshTokenDays = p.Refresh, defaultAccessTokenMinutes = 15, defaultRefreshTokenDays = 30 });
        });
        a.MapPut("/policies/tokens", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Security);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            int? Int(string name) => body.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : null;
            var access = Int("accessTokenMinutes");
            var refresh = Int("refreshTokenDays");
            if (access is < 5 or > 60) return Fail(400, "validation_failed", "accessTokenMinutes");
            if (refresh is < 1 or > 90) return Fail(400, "validation_failed", "refreshTokenDays");
            blueId.TokenPolicies[c.Tid] = (access, refresh);
            return Ok(new { accessTokenMinutes = access, refreshTokenDays = refresh, defaultAccessTokenMinutes = 15, defaultRefreshTokenDays = 30 });
        });

        a.MapGet("/platform/tenants", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            return Ok(blueId.Data.Tenants.Values.OrderBy(t => t.Name, StringComparer.Ordinal)
                .Select(t => new { id = t.Id, name = t.Name, slug = t.Slug ?? t.Id, status = "ACTIVE", users = blueId.Data.Users.Values.Count(u => u.TenantId == t.Id && u.DeletedAt is null) }).ToList());
        });
        a.MapPut("/platform/tenants/{id}/slug", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            var slug = (await ReadAsync(ctx)).GetProperty("slug").GetString() ?? "";
            if (!blueId.Data.Tenants.TryGetValue(id, out var t)) return Fail(404, "tenant_not_found");
            if (!System.Text.RegularExpressions.Regex.IsMatch(slug, "^(?!.*--)[a-z0-9][a-z0-9-]{1,48}[a-z0-9]$")) return Fail(400, "slug_not_an_address", "slug");
            if (slug is "www" or "admin" or "login" or "bluesite") return Fail(400, "slug_reserved", "slug");
            if (blueId.Data.Tenants.Values.Any(o => o.Id != id && ((o.Slug ?? o.Id) == slug || o.FormerSlugs.Contains(slug)))) return Fail(409, "tenant_slug_taken", "slug");
            if ((t.Slug ?? t.Id) != slug)
            {
                t.FormerSlugs.Add(t.Slug ?? t.Id);
                t.FormerSlugs.Remove(slug);
                t.Slug = slug;
            }
            // The tenant's page (contract 13.53): the names are inside "tenant", the former ones beside it.
            return Ok(new { tenant = new { id = t.Id, name = t.Name, slug, status = "ACTIVE" }, domains = Array.Empty<object>(), formerSlugs = t.FormerSlugs });
        });
        a.MapGet("/connection-health", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            return c is null ? err! : Ok(blueId.ConnectionProblems.GetOrAdd(c.Tid, _ => []).DeepClone());
        });
        a.MapPost("/platform/tenants/{id}/support-sessions", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            var body = await ReadAsync(ctx);
            var reason = body.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";
            var minutes = body.TryGetProperty("minutes", out var m) ? m.GetInt32() : 0;
            if (reason.Length < 10) return Fail(400, "validation_failed", "reason");
            if (minutes is < 5 or > 120) return Fail(400, "validation_failed", "minutes");
            if (!blueId.Data.Tenants.ContainsKey(id)) return Fail(404, "tenant_not_found");
            if (blueId.Data.SupportApproval.GetValueOrDefault(id))
            {
                var ask = new FakeSupportRequest { TenantId = id, UserId = body.GetProperty("userId").GetString()!, OperatorId = c.User.Id, Reason = reason, Minutes = minutes };
                blueId.Data.SupportRequests[ask.Id] = ask;
                return Results.Json(new { success = true, data = new { url = (string?)null, endsAt = (DateTimeOffset?)null, ticketExpiresAt = (DateTimeOffset?)null, request = SupportJson(blueId, ask) } }, statusCode: 202);
            }
            return Ok(new { url = "/support/start?ticket=" + Guid.NewGuid().ToString("N"), endsAt = DateTimeOffset.UtcNow.AddMinutes(minutes), ticketExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2) });
        });
        // Contract 1.47 (B-39): the organization approves support sessions first.
        a.MapGet("/policies/support-access", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            return c is null ? err! : Ok(new { approvalRequired = blueId.Data.SupportApproval.GetValueOrDefault(c.Tid) });
        });
        a.MapPut("/policies/support-access", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
            if (c is null) return err!;
            blueId.Data.SupportApproval[c.Tid] = (await ReadAsync(ctx)).GetProperty("approvalRequired").GetBoolean();
            return Ok(new { approvalRequired = blueId.Data.SupportApproval[c.Tid] });
        });
        a.MapGet("/policies/support-access/requests", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, [.. Security, "GLOBAL_READER"]);
            return c is null ? err! : Ok(blueId.Data.SupportRequests.Values.Where(r => r.TenantId == c.Tid).OrderByDescending(r => r.RequestedAt).Select(r => SupportJson(blueId, r)).ToList());
        });
        foreach (var approve in new[] { true, false })
        {
            a.MapPost("/policies/support-access/requests/{id}/" + (approve ? "approve" : "deny"), async (HttpContext ctx, string id) =>
            {
                var (c, err) = await AuthAsync(ctx, blueId, ["GLOBAL_ADMIN"]);
                if (c is null) return err!;
                if (!blueId.Data.SupportRequests.TryGetValue(id, out var r) || r.TenantId != c.Tid) return Fail(404, "support_request_not_found");
                if (r.Status != "PENDING") return Fail(409, "support_request_decided");
                (r.Status, r.DecidedAt) = (approve ? "APPROVED" : "DENIED", DateTimeOffset.UtcNow);
                return Ok(SupportJson(blueId, r));
            });
        }
        a.MapGet("/platform/tenants/{id}/support-requests", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            return c is null ? err! : Ok(blueId.Data.SupportRequests.Values.Where(r => r.TenantId == id).OrderByDescending(r => r.RequestedAt).Select(r => SupportJson(blueId, r)).ToList());
        });
        a.MapPost("/platform/tenants/{id}/support-requests/{requestId}/start", async (HttpContext ctx, string id, string requestId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, Platform);
            if (c is null) return err!;
            if (!blueId.Data.SupportRequests.TryGetValue(requestId, out var r) || r.TenantId != id || r.OperatorId != c.User.Id) return Fail(404, "support_request_not_found");
            if (r.Status != "APPROVED") return Fail(409, "support_request_not_approved");
            if (r.StartedAt is not null) return Fail(409, "support_request_used");
            r.StartedAt = DateTimeOffset.UtcNow;
            return Ok(new { url = "/support/start?ticket=" + Guid.NewGuid().ToString("N"), endsAt = DateTimeOffset.UtcNow.AddMinutes(r.Minutes), ticketExpiresAt = DateTimeOffset.UtcNow.AddMinutes(2) });
        });
    }

    private static object GuestJson(FakeUser u) => new
    {
        id = u.Id, mail = u.Upn, displayName = u.DisplayName, invitationState = u.InvitationState, homeTenantId = (string?)null, homeTenantName = (string?)null,
        expiresAt = u.GuestExpiresAt, lastSignInAt = u.LastSignInAt, createdAt = DateTimeOffset.UtcNow.AddDays(-1), emailCodeGuest = true,
    };

    private static async Task<IResult> UserAction(HttpContext ctx, FakeBlueId blueId, string id, string[] roles, Func<FakeUser, object> act)
    {
        var (c, err) = await UserAuthAsync(ctx, blueId, roles);
        if (c is null) return err!;
        var u = Target(blueId, c, id);
        if (u is null) return Fail(404, "user_not_found");
        if (u.Id == c.User.Id && ctx.Request.Path.Value!.EndsWith("/disable", StringComparison.Ordinal)) return Fail(422, "cannot_disable_self");
        u.UpdatedAt = DateTimeOffset.UtcNow;
        var done = act(u);
        // The change is made; a slow answer lets a test drop the caller in between.
        if (blueId.UserActionDelay > TimeSpan.Zero) await Task.Delay(blueId.UserActionDelay);
        return Ok(done);
    }

    private static object SupportJson(FakeBlueId blueId, FakeSupportRequest r) => new
    {
        id = r.Id, userId = r.UserId, userPrincipalName = blueId.Data.Users.GetValueOrDefault(r.UserId)?.Upn, operatorName = blueId.Data.Users.GetValueOrDefault(r.OperatorId)?.DisplayName,
        reason = r.Reason, minutes = r.Minutes, requestedAt = r.RequestedAt, expiresAt = r.RequestedAt.AddHours(12), status = r.Status, decidedAt = r.DecidedAt, startedAt = r.StartedAt,
    };

    private static object LicenseRequestJson(FakeBlueId blueId, FakeLicenseRequest r) => new
    {
        id = r.Id, userId = r.UserId, userPrincipalName = blueId.Data.Users[r.UserId].Upn, displayName = blueId.Data.Users[r.UserId].DisplayName, sku = r.Sku, reason = r.Reason,
        requestedAt = r.RequestedAt, status = r.Status, decidedAt = r.DecidedAt, decisionMessage = r.DecisionMessage,
    };

    /// <summary>One address space for people (deleted ones keep theirs), resource accounts and groups (contract 8.6, 1.43).</summary>
    private static bool AddressTaken(FakeBlueId blueId, string address, string? exceptGroup) =>
        blueId.Data.Users.Values.Any(u => u.Aliases.Append(u.Upn).Contains(address, StringComparer.OrdinalIgnoreCase))
        || blueId.Data.Groups.Values.Any(g => g.Id != exceptGroup && g.Aliases.Append(g.Mail).Contains(address, StringComparer.OrdinalIgnoreCase));

    /// <summary>Side of a square PNG or JPEG in pixels, 0 when it is neither or not square.</summary>
    private static int SquareSide(byte[] b)
    {
        int Word(int at) => at + 1 < b.Length ? (b[at] << 8) | b[at + 1] : 0;
        if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50) return Word(18) == Word(22) ? Word(18) : 0;
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return 0;
        for (var i = 2; i + 9 < b.Length && b[i] == 0xFF; i += 2 + Word(i + 2))
            if (b[i + 1] is 0xC0 or 0xC1 or 0xC2) return Word(i + 5) == Word(i + 7) ? Word(i + 5) : 0;
        return 0;
    }

    private static async Task<JsonElement> ReadAsync(HttpContext ctx)
    {
        if (ctx.Request.ContentLength is 0 or null && !ctx.Request.HasJsonContentType()) return JsonDocument.Parse("{}").RootElement;
        return await ctx.Request.ReadFromJsonAsync<JsonElement>();
    }
}
