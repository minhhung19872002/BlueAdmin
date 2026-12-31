using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.JsonWebTokens;

namespace BlueAdmin.IntegrationTests.Fakes;

/// <summary>Test-only /directory/v1 of the fake BlueID (contract 1.21 section 8): envelope, filters, cursor, ETag, admin checks.</summary>
internal static class FakeDirectoryApi
{
    private static readonly string[] WriteRoles = ["GLOBAL_ADMIN", "USER_ADMIN"];
    private static readonly string[] LicenseRoles = ["GLOBAL_ADMIN", "USER_ADMIN", "LICENSE_ADMIN"];
    private static readonly string[] GroupRoles = ["GLOBAL_ADMIN", "USER_ADMIN", "GROUPS_ADMIN"];

    internal static IResult Ok(object data, string? etag = null, int status = 200, HttpContext? ctx = null)
    {
        if (etag is not null && ctx is not null) ctx.Response.Headers.ETag = etag;
        return Results.Json(new { success = true, data, message = (string?)null, errors = Array.Empty<object>() }, statusCode: status);
    }

    internal static IResult Fail(int status, string code, string? field = null) =>
        Results.Json(new { success = false, data = (object?)null, message = code, errors = new[] { new { code, field } } }, statusCode: status);

    private sealed record Caller(string Sub, string Tid, string[] Scopes, FakeUser User);

    private static async Task<(Caller? Caller, IResult? Error)> AuthAsync(HttpContext ctx, FakeBlueId blueId, bool write)
    {
        var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, blueId.DirectoryResource);
        if (jwt is null) return (null, Fail(401, "unauthorized"));
        var scopes = jwt.GetClaim("scp").Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (!write && jwt.TryGetClaim("idtyp", out var kind) && kind.Value == "app" && scopes.Contains("directory.read.all"))
        {
            // Contract 8.4: an application's .all scope reads the whole tenant, private groups included.
            return (new Caller(jwt.Subject, jwt.GetClaim("tid").Value, scopes, new FakeUser { TenantId = "", Upn = "", DisplayName = "" }), null);
        }
        if (!scopes.Contains(write ? "directory.readwrite" : "directory.read") && !(!write && scopes.Contains("directory.readwrite")))
        {
            return (null, Fail(403, "insufficient_scope"));
        }
        var sub = jwt.Subject;
        if (!blueId.Data.Users.TryGetValue(sub, out var user) || !user.AccountEnabled) return (null, Fail(401, "unauthorized"));
        if (user.Partner is not null) return (null, Fail(403, "guest_directory_limited"));
        return (new Caller(sub, jwt.GetClaim("tid").Value, scopes, user), null);
    }

    private static bool HasRole(Caller c, string[] roles) => c.User.AdminRoles.Any(roles.Contains);

    internal static object UserJson(FakeUser u) => new
    {
        id = u.Id, tenantId = u.TenantId, userPrincipalName = u.Upn, displayName = u.DisplayName, givenName = u.GivenName, familyName = u.FamilyName,
        mail = u.Upn, addresses = new[] { new { address = u.Upn, type = "PRIMARY" } }.Concat(u.Aliases.Select(x => new { address = x, type = "ALIAS" })).ToArray(), jobTitle = u.JobTitle, department = u.Department, pronouns = u.Pronouns, namePronunciation = u.NamePronunciation,
        office = u.Office, mobilePhone = u.MobilePhone, businessPhone = u.BusinessPhone, employeeId = u.EmployeeId, managerId = u.ManagerId,
        orgUnitId = u.OrgUnitId, accountType = u.AccountType, homeTenantId = (string?)null, source = u.Source, externalId = (string?)null,
        status = u.DeletedAt is not null ? "DELETED" : u.AccountEnabled ? "ACTIVE" : "DISABLED", accountEnabled = u.AccountEnabled,
        locale = u.Locale, timeZone = u.TimeZone, hourCycle = "h23", usageLocation = u.UsageLocation,
        licenses = u.Licenses.ToArray(), resource = u.ResourceKind is null ? null : new { kind = u.ResourceKind, capacity = u.Capacity, location = u.Location },
        photo = u.Photo is { } p ? new { etag = "p" + p.Bytes.Length } : null,
        createdAt = u.CreatedAt, updatedAt = u.UpdatedAt, lastSignInAt = u.LastSignInAt, deletedAt = u.DeletedAt,
        restoreUntil = u.DeletedAt?.AddDays(30), eTag = u.ETag, futureField = "ignored-by-consumers",
    };

    /// <summary>The text fields of BlueID's UserPatch, the same in /directory/v1 and /admin/v1: "" clears one. False: another field.</summary>
    internal static bool PatchProfile(FakeUser u, JsonProperty p)
    {
        var v = p.Value.ValueKind == JsonValueKind.String && p.Value.GetString() is { Length: > 0 } text ? text : null;
        switch (p.Name)
        {
            case "displayName": u.DisplayName = v ?? u.DisplayName; return true;
            case "jobTitle": u.JobTitle = v; return true;
            case "department": u.Department = v; return true;
            case "office": u.Office = v; return true;
            case "givenName": u.GivenName = v; return true;
            case "familyName": u.FamilyName = v; return true;
            case "mobilePhone": u.MobilePhone = v; return true;
            case "businessPhone": u.BusinessPhone = v; return true;
            case "employeeId": u.EmployeeId = v; return true;
            case "usageLocation": u.UsageLocation = v; return true;
            default: return false;
        }
    }

    internal static IResult? ProfilePatchError(JsonElement body) =>
        body.TryGetProperty("usageLocation", out var l) && l.ValueKind == JsonValueKind.String && l.GetString() is { Length: > 0 } code && !(code.Length == 2 && code.All(char.IsAsciiLetterUpper))
            ? Fail(400, "usage_location_invalid", "usageLocation")
            : null;

    internal static IResult PhotoOf(FakeUser? u, HttpContext ctx)
    {
        if (ctx.Request.Query["size"].ToString() is not ("" or "48" or "96" or "240")) return Fail(400, "photo_size_invalid");
        return u?.Photo is { } p ? Results.Bytes(p.Bytes, p.Type) : Fail(404, "photo_not_found");
    }

    internal static object GroupJson(FakeGroup g) => new
    {
        id = g.Id, displayName = g.DisplayName, description = g.Description, mail = g.Mail, type = g.Type, membership = g.Membership,
        addresses = g.Mail is null ? [] : g.Aliases.Select(a => new { address = a, type = "ALIAS" }).Prepend(new { address = g.Mail, type = "PRIMARY" }).ToArray(),
        dynamicRule = g.DynamicRule, visibility = g.Visibility, orgUnitId = g.OrgUnitId, allowGuests = g.Type == "COLLABORATION" ? g.AllowGuests : (bool?)null, guestAccess = g.Type == "COLLABORATION" ? g.GuestAccess : (bool?)null, isAssignableToRole = g.RoleAssignable, source = "LOCAL", externalId = (string?)null, createdAt = DateTimeOffset.UtcNow, updatedAt = DateTimeOffset.UtcNow,
    };

    internal static Func<FakeUser, bool>? ParseFilter(string? filter) => FakeFilter<FakeUser>.Parse(filter, attr => attr switch
    {
        "id" => u => u.Id,
        "userPrincipalName" => u => u.Upn,
        "mail" => u => u.Upn,
        "displayName" => u => u.DisplayName,
        "givenName" => u => u.GivenName,
        "familyName" => u => u.FamilyName,
        "jobTitle" => u => u.JobTitle,
        "department" => u => u.Department,
        "office" => u => u.Office,
        "managerId" => u => u.ManagerId,
        "orgUnitId" => u => u.OrgUnitId,
        "accountType" => u => u.AccountType,
        "source" => u => u.Source,
        "accountEnabled" => u => u.AccountEnabled ? "true" : "false",
        "status" => u => u.AccountEnabled ? "ACTIVE" : "DISABLED",
        "resourceKind" => u => u.ResourceKind,
        "locale" => u => u.Locale,
        "usageLocation" => u => u.UsageLocation,
        _ => null,
    });

    internal static (List<T> Page, string? Next) Paginate<T>(List<T> all, int top, string? cursor, bool endless = false)
    {
        var offset = string.IsNullOrEmpty(cursor) ? 0 : int.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(cursor)), System.Globalization.CultureInfo.InvariantCulture);
        if (endless && all.Count > 0)
            return (Enumerable.Range(offset, top).Select(i => all[i % all.Count]).ToList(), Convert.ToBase64String(Encoding.UTF8.GetBytes((offset + top).ToString(System.Globalization.CultureInfo.InvariantCulture))));
        var page = all.Skip(offset).Take(top).ToList();
        var next = offset + top < all.Count ? Convert.ToBase64String(Encoding.UTF8.GetBytes((offset + top).ToString(System.Globalization.CultureInfo.InvariantCulture))) : null;
        return (page, next);
    }

    public static void Map(WebApplication app, FakeBlueId blueId)
    {
        var data = blueId.Data;
        var d = app.MapGroup("/directory/v1");

        // Contract 10 (1.23 for BlueAdmin, 3.5): every active tenant, sorted by id, with an app token of scope internal.tenants.read.
        app.MapGet("/internal/v1/tenants", async (HttpContext ctx) =>
        {
            Interlocked.Increment(ref blueId.TenantListReads);
            var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, blueId.DirectoryResource);
            if (jwt is null || !jwt.TryGetClaim("idtyp", out var t) || t.Value != "app") return Fail(401, "unauthorized");
            if (!jwt.GetClaim("scp").Value.Split(' ').Contains("internal.tenants.read")) return Fail(403, "insufficient_scope");
            var items = data.Tenants.Values.OrderBy(x => x.Id, StringComparer.Ordinal).Select(x => new
            {
                id = x.Id, name = x.Name, status = "ACTIVE", defaultLocale = x.DefaultLocale, defaultTimeZone = "Asia/Ho_Chi_Minh", dataRegion = "vn",
                // The same chat trial ending in 10 days as /admin/v1/subscriptions.
                subscriptions = x.Seats.Select(kv => new { sku = kv.Key, seats = kv.Value, validFrom = (DateTimeOffset?)null, validTo = kv.Key.StartsWith("chat", StringComparison.Ordinal) ? new DateTimeOffset(DateTime.UtcNow.Date.AddDays(10), TimeSpan.Zero) : (DateTimeOffset?)null, trial = kv.Key.StartsWith("chat", StringComparison.Ordinal) }),
            });
            var top = int.TryParse(ctx.Request.Query["top"], out var n) ? n : 200;
            return Ok(new { items = items.Take(top), nextCursor = (string?)null });
        });

        d.MapGet("/users", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var filter = ParseFilter(ctx.Request.Query["filter"]);
            if (filter is null) return Fail(400, "filter_invalid");
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? Math.Clamp(t, 1, 999) : 100;
            // Contract 1.90: the SKUs of https://api.<product>.blue.test start with the product's name; before it the parameter is ignored.
            var without = blueId.Before190 ? null : ctx.Request.Query["withoutLicense"].FirstOrDefault();
            var product = without is null ? null : Uri.TryCreate(without, UriKind.Absolute, out var r) && r.Host.StartsWith("api.", StringComparison.Ordinal) ? r.Host.Split('.')[1] + "." : "";
            if (product is "") return Fail(400, "license_resource_unknown", "withoutLicense");
            var all = data.Users.Values.Where(u => u.TenantId == c.Tid && u.DeletedAt is null).Where(filter)
                .Where(u => product is null || (u.AccountType != "RESOURCE" && !u.Licenses.Any(l => l.StartsWith(product, StringComparison.Ordinal))))
                .OrderBy(u => u.DisplayName, StringComparer.Ordinal).ThenBy(u => u.Id, StringComparer.Ordinal).ToList();
            var (page, next) = Paginate(all, top, ctx.Request.Query["cursor"], data.EndlessLists);
            blueId.UsersHandedOut += page.Count();
            object result = ctx.Request.Query["count"] == "true"
                ? new { items = page.Select(UserJson), nextCursor = next, count = all.Count }
                : new { items = page.Select(UserJson), nextCursor = next };
            return Ok(result);
        });

        d.MapGet("/users/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var u = Find(data, c.Tid, id);
            return u is null ? Fail(404, "user_not_found") : Ok(UserJson(u), u.ETag, ctx: ctx);
        });

        d.MapGet("/users/{id}/photo", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            return c is null ? err! : PhotoOf(Find(data, c.Tid, id), ctx);
        });

        d.MapPost("/users", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, WriteRoles)) return Fail(403, "forbidden");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var upn = body.GetProperty("userPrincipalName").GetString()!;
            var domain = upn.Split('@').Last();
            if (!data.Tenants[c.Tid].Domains.Any(x => x.Name == domain)) return Fail(422, "domain_not_verified", "userPrincipalName");
            if (data.Users.Values.Any(u => string.Equals(u.Upn, upn, StringComparison.OrdinalIgnoreCase))) return Fail(409, "upn_taken", "userPrincipalName");
            var password = body.TryGetProperty("password", out var pw) && pw.ValueKind == JsonValueKind.String ? pw.GetString() : null;
            if (password is { Length: < 8 }) return Fail(400, "password_too_short", "password");
            var user = data.AddUser(c.Tid, upn, body.GetProperty("displayName").GetString()!);
            user.AdminSetPassword = password;
            if (password is not null) user.MustChangePassword = !body.TryGetProperty("mustChangePassword", out var must) || must.ValueKind != JsonValueKind.False;
            if (body.TryGetProperty("jobTitle", out var jt) && jt.ValueKind == JsonValueKind.String) user.JobTitle = jt.GetString();
            if (body.TryGetProperty("department", out var dep) && dep.ValueKind == JsonValueKind.String) user.Department = dep.GetString();
            if (body.TryGetProperty("givenName", out var gn) && gn.ValueKind == JsonValueKind.String) user.GivenName = gn.GetString();
            if (body.TryGetProperty("familyName", out var fam) && fam.ValueKind == JsonValueKind.String) user.FamilyName = fam.GetString();
            // Contract 8.4 names every field it takes; the manager and the unit are not among them, nor office, phone and country before 1.90.
            string? Text(string field) => !blueId.Before190 && body.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            user.Office = Text("office");
            user.MobilePhone = Text("mobilePhone");
            user.UsageLocation = Text("usageLocation");
            if (body.TryGetProperty("accountType", out var at) && at.GetString() == "RESOURCE")
            {
                user.AccountType = "RESOURCE";
                user.ResourceKind = body.GetProperty("resource").GetProperty("kind").GetString();
            }
            return Ok(UserJson(user), user.ETag, 201, ctx);
        });

        d.MapMethods("/users/{id}", ["PATCH"], async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, WriteRoles)) return Fail(403, "forbidden");
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            var ifMatch = ctx.Request.Headers.IfMatch.ToString();
            if (string.IsNullOrEmpty(ifMatch)) return Fail(412, "if_match_required");
            if (ifMatch != u.ETag) return Fail(412, "etag_mismatch");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            if (ProfilePatchError(body) is { } wrong) return wrong;
            // As BlueID: null (or no field) leaves a value alone, "" clears it.
            foreach (var p in body.EnumerateObject().Where(p => p.Value.ValueKind != JsonValueKind.Null))
            {
                if (PatchProfile(u, p)) continue;
                switch (p.Name)
                {
                    case "capacity":
                        // Contract 8.6: rooms only, 1 to 100 000, can change but not be removed.
                        if (u.ResourceKind != "ROOM" || p.Value.ValueKind != JsonValueKind.Number || p.Value.GetInt32() is < 1 or > 100_000) return Fail(400, "resource_capacity_invalid", p.Name);
                        u.Capacity = p.Value.GetInt32();
                        break;
                    case "location":
                        // Contract 8.6: resource accounts only; "" removes it.
                        if (u.AccountType != "RESOURCE" || p.Value.ValueKind != JsonValueKind.String) return Fail(400, "resource_location_invalid", p.Name);
                        u.Location = p.Value.GetString() is { Length: > 0 } loc ? loc : null;
                        break;
                    case "pronouns" or "namePronunciation":
                    {
                        // Contract 1.30: only when the policy turns the field on; "" clears.
                        var on = blueId.Policies.TryGetValue(c.Tid + "/profile-fields", out var pf) && (pf[p.Name]?.GetValue<bool>() ?? false);
                        if (!on) return Fail(400, "profile_field_disabled", p.Name);
                        var v = p.Value.GetString();
                        if (v is { Length: > 0 } && v.Length > (p.Name == "pronouns" ? 40 : 100)) return Fail(400, "profile_field_too_long", p.Name);
                        if (p.Name == "pronouns") u.Pronouns = string.IsNullOrEmpty(v) ? null : v;
                        else u.NamePronunciation = string.IsNullOrEmpty(v) ? null : v;
                        break;
                    }
                    default: break; // a field BlueID does not have here (managerId, orgUnitId) is left unread
                }
            }
            u.Version++;
            u.UpdatedAt = DateTimeOffset.UtcNow;
            return Ok(UserJson(u), u.ETag, ctx: ctx);
        });

        d.MapDelete("/users/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, WriteRoles)) return Fail(403, "forbidden");
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            if (u.AdminRoles.Contains("GLOBAL_ADMIN") && data.Users.Values.Count(x => x.TenantId == c.Tid && x.DeletedAt is null && x.AdminRoles.Contains("GLOBAL_ADMIN")) == 1)
            {
                return Fail(409, "last_global_admin");
            }
            u.DeletedAt = DateTimeOffset.UtcNow;
            return Results.NoContent();
        });

        d.MapGet("/users/{id}/manager", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            var m = u.ManagerId is null ? null : Find(data, c.Tid, u.ManagerId);
            return m is null ? Fail(404, "manager_not_found") : Ok(UserJson(m));
        });

        d.MapGet("/users/{id}/directReports", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            return Ok(new { items = data.Users.Values.Where(u => u.TenantId == c.Tid && u.ManagerId == id && u.DeletedAt is null).Select(UserJson), nextCursor = (string?)null });
        });

        d.MapGet("/users/{id}/memberOf", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            return Ok(new { items = data.Groups.Values.Where(g => g.TenantId == c.Tid && Sees(c, g) && g.Members.Any(m => m.Id == id)).Select(GroupJson), nextCursor = (string?)null });
        });

        d.MapGet("/users/{id}/transitiveMemberOf", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var found = data.Groups.Values.Where(g => g.TenantId == c.Tid && Sees(c, g) && g.Members.Any(m => m.Id == id)).ToList();
            for (var i = 0; i < found.Count; i++) found.AddRange(data.Groups.Values.Where(g => g.TenantId == c.Tid && !found.Contains(g) && g.Members.Any(m => m.Id == found[i].Id)).ToList());
            return Ok(new { items = found.Select(GroupJson), nextCursor = (string?)null });
        });

        d.MapGet("/users/{id}/licenses", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var u = Find(data, c.Tid, id);
            return u is null ? Fail(404, "user_not_found") : Ok(Licenses(data, u));
        });

        d.MapPost("/users/{id}/licenses", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, LicenseRoles)) return Fail(403, "forbidden");
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var sku = body.GetProperty("sku").GetString()!;
            var tenant = data.Tenants[c.Tid];
            if (!tenant.Seats.TryGetValue(sku, out var seats)) return Fail(400, "license_sku_unknown", "sku");
            if (u.AccountType == "RESOURCE") return Fail(422, "resource_account_unlicensed");
            if (u.Licenses.Contains(sku)) return Fail(409, "license_already_assigned");
            if (data.SeatsUsed(c.Tid, sku) >= seats) return Fail(409, "license_seats_in_use");
            if (data.DisabledPlans(c.Tid, sku, body) is not { } off) return Fail(400, "service_plan_unknown", "disabledPlans");
            u.Licenses.Add(sku);
            u.DisabledPlans[sku] = off;
            blueId.RaiseLicenseChanged(u, sku, true);
            return Ok(Licenses(data, u));
        });

        d.MapPut("/users/{id}/licenses/{sku}", async (HttpContext ctx, string id, string sku) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, LicenseRoles)) return Fail(403, "forbidden");
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            if (!u.Licenses.Contains(sku)) return Fail(404, "license_not_assigned");
            if (data.DisabledPlans(c.Tid, sku, await ctx.Request.ReadFromJsonAsync<JsonElement>()) is not { } off) return Fail(400, "service_plan_unknown", "disabledPlans");
            u.DisabledPlans[sku] = off;
            return Ok(Licenses(data, u));
        });

        d.MapDelete("/users/{id}/licenses/{sku}", async (HttpContext ctx, string id, string sku) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, LicenseRoles)) return Fail(403, "forbidden");
            var u = Find(data, c.Tid, id);
            if (u is null) return Fail(404, "user_not_found");
            u.Licenses.Remove(sku);
            u.DisabledPlans.Remove(sku);
            blueId.RaiseLicenseChanged(u, sku, false);
            return Ok(Licenses(data, u));
        });

        d.MapGet("/groups", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var top = int.TryParse(ctx.Request.Query["top"], out var t) ? t : 100;
            var filter = GroupFilter(ctx.Request.Query["filter"]);
            if (filter is null) return Fail(400, "filter_invalid");
            var all = data.Groups.Values.Where(g => g.TenantId == c.Tid && Sees(c, g)).Where(filter).OrderBy(g => g.DisplayName, StringComparer.Ordinal).ThenBy(g => g.Id, StringComparer.Ordinal).ToList();
            var (page, next) = Paginate(all, top, ctx.Request.Query["cursor"], data.EndlessLists);
            return Ok(new { items = page.Select(GroupJson), nextCursor = next });
        });

        d.MapGet("/groups/{id}", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            return data.Groups.TryGetValue(id, out var g) && g.TenantId == c.Tid && Sees(c, g) ? Ok(GroupJson(g)) : Fail(404, "group_not_found");
        });

        d.MapGet("/groups/{id}/members", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            if (!data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !Sees(c, g)) return Fail(404, "group_not_found");
            return Ok(new { items = g.Members.Select(m => Member(data, m.Type, m.Id)), nextCursor = (string?)null });
        });

        d.MapGet("/groups/{id}/owners", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            if (!data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid || !Sees(c, g)) return Fail(404, "group_not_found");
            return Ok(new { items = g.Owners.Select(o => Member(data, "user", o)), nextCursor = (string?)null });
        });

        // Contract 1.53: BlueAdmin's own application, with a scope that covers only this.
        d.MapPost("/groups/{id}/ownerClaims", async (HttpContext ctx, string id) =>
        {
            if (!data.OwnerClaimsSupported) return Results.NotFound();
            var jwt = await blueId.ValidateAccessTokenAsync(ctx.Request.Headers.Authorization, blueId.DirectoryResource);
            if (jwt is null) return Fail(401, "unauthorized");
            if (!jwt.GetClaim("scp").Value.Split(' ').Contains("directory.groups.owner_claims")) return Fail(403, "insufficient_scope");
            if (!data.Groups.TryGetValue(id, out var g) || g.TenantId != jwt.GetClaim("tid").Value) return Fail(404, "group_not_found");
            return data.IssueOwnerClaims(blueId.Issuer, g, await ctx.Request.ReadFromJsonAsync<JsonElement>());
        });

        d.MapPost("/groups/{id}/members", async (HttpContext ctx, string id) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, GroupRoles)) return Fail(403, "forbidden");
            if (!data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid) return Fail(404, "group_not_found");
            if (g.Membership == "DYNAMIC") return Fail(422, "group_is_dynamic");
            var body = await ctx.Request.ReadFromJsonAsync<JsonElement>();
            var memberId = body.GetProperty("id").GetString()!;
            if (g.Members.Any(m => m.Id == memberId)) return Fail(409, "member_exists");
            g.Members.Add((body.GetProperty("type").GetString()!, memberId));
            return Results.NoContent();
        });

        d.MapDelete("/groups/{id}/members/{memberId}", async (HttpContext ctx, string id, string memberId) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, true);
            if (c is null) return err!;
            if (!HasRole(c, GroupRoles)) return Fail(403, "forbidden");
            if (!data.Groups.TryGetValue(id, out var g) || g.TenantId != c.Tid) return Fail(404, "group_not_found");
            g.Members.RemoveAll(m => m.Id == memberId);
            return Results.NoContent();
        });

        d.MapGet("/domains", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            if (blueId.TakeDomainReadFailure()) return Fail(503, "unavailable");
            if (blueId.DomainReadDelay > TimeSpan.Zero) await Task.Delay(blueId.DomainReadDelay);
            // As BlueID dev answers (checked on the wire 2026-12-06): data is a bare array here, not { items, nextCursor }.
            return Ok(data.Tenants[c.Tid].Domains.Select(x => new { name = x.Name, unicodeName = x.Name, verified = true, verifiedAt = DateTimeOffset.UtcNow.AddDays(-10), isDefault = x.IsDefault, federated = false, supportedServices = x.Services }));
        });

        d.MapGet("/tenant", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            var t = data.Tenants[c.Tid];
            return Ok(new { id = t.Id, name = t.Name, defaultLocale = t.DefaultLocale, defaultTimeZone = "Asia/Ho_Chi_Minh", dataRegion = "VN", status = "ACTIVE" });
        });

        d.MapGet("/orgUnits", async (HttpContext ctx) =>
        {
            var (c, err) = await AuthAsync(ctx, blueId, false);
            if (c is null) return err!;
            return Ok(new { items = data.OrgUnits.Values.Where(o => o.TenantId == c.Tid).Select(o => new { id = o.Id, parentId = o.ParentId, name = o.Name }), nextCursor = (string?)null });
        });
    }

    private static object Licenses(FakeDirectoryData data, FakeUser u) => new
    {
        items = u.Licenses.Select(s => data.LicenseJson(u, s, "https://api." + s.Split('.')[0] + ".blue.test")),
        nextCursor = (string?)null,
    };

    /// <summary>A person's token sees public groups and the private ones they are in or own (contract 8.4), admin or not.</summary>
    private static bool Sees(Caller c, FakeGroup g) =>
        g.Visibility != "PRIVATE" || c.Scopes.Contains("directory.read.all") || g.Owners.Contains(c.User.Id) || g.Members.Any(m => m.Id == c.User.Id);

    internal static Func<FakeGroup, bool>? GroupFilter(string? text) => FakeFilter<FakeGroup>.Parse(text, attr => attr switch
    {
        "id" => g => g.Id,
        "displayName" => g => g.DisplayName,
        "mail" => g => g.Mail,
        "type" => g => g.Type,
        "membership" => g => g.Membership,
        "visibility" => g => g.Visibility,
        "orgUnitId" => g => g.OrgUnitId,
        "isAssignableToRole" => g => g.RoleAssignable ? "true" : "false",
        _ => null,
    });

    internal static object Member(FakeDirectoryData data, string type, string id) => type == "user" && data.Users.TryGetValue(id, out var u)
        ? new { type, id, displayName = u.DisplayName, mail = (string?)u.Upn }
        : data.Groups.TryGetValue(id, out var g) ? new { type, id, displayName = g.DisplayName, mail = g.Mail } : new { type, id, displayName = id, mail = (string?)null };

    /// <summary>Another tenant's object does not exist for the caller.</summary>
    private static FakeUser? Find(FakeDirectoryData data, string tid, string id)
    {
        var key = id.StartsWith("upn:", StringComparison.Ordinal) ? data.Users.Values.FirstOrDefault(u => u.Upn == id[4..])?.Id : id;
        return key is not null && data.Users.TryGetValue(key, out var u) && u.TenantId == tid && u.DeletedAt is null ? u : null;
    }

    internal static string[] Scopes(JsonWebToken jwt) => jwt.GetClaim("scp").Value.Split(' ');
}
