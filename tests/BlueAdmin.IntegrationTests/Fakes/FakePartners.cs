using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using static BlueAdmin.IntegrationTests.Fakes.FakeDirectoryApi;

namespace BlueAdmin.IntegrationTests.Fakes;

public sealed class FakePartnership
{
    public string Id { get; } = Guid.NewGuid().ToString("D");
    public string Code { get; } = "code+" + Guid.NewGuid().ToString("N") + "/x";
    public required string Name { get; init; }
    public required string PartnerTenant { get; init; }
    public string? CustomerTenant { get; set; }
    public required List<string> Roles { get; set; }
    public int Days { get; init; }
    public string Status { get; set; } = "INVITED";
    public DateTimeOffset CreatedAt { get; } = DateTimeOffset.UtcNow;
    public DateTimeOffset InvitationEnds { get; set; } = DateTimeOffset.UtcNow.AddDays(30);
    public DateTimeOffset? AcceptedAt { get; set; }
    public DateTimeOffset? EndedAt { get; set; }
    public string? EndedBy { get; set; }
    public List<(string UserId, string[] Roles)> People { get; set; } = [];
}

/// <summary>Test-only /admin/v1/partners and /admin/v1/customers (contract 1.87).</summary>
public sealed class FakePartners
{
    private static readonly string[] Readers = ["GLOBAL_ADMIN", "GLOBAL_READER", "PRIVILEGED_ROLE_ADMIN", "USER_ADMIN", "HELPDESK_ADMIN", "SECURITY_READER"];
    private static readonly string[] Writers = ["GLOBAL_ADMIN", "PRIVILEGED_ROLE_ADMIN"];
    public static readonly string[] Delegable = ["GLOBAL_READER", "USER_ADMIN", "HELPDESK_ADMIN", "GROUPS_ADMIN", "LICENSE_ADMIN"];

    public ConcurrentDictionary<string, FakePartnership> All { get; } = new();

    /// <summary>A BlueID before contract 1.87: none of the addresses exist.</summary>
    public bool Missing { get; set; }

    /// <summary>The session has no MFA.</summary>
    public bool NeedsMfa { get; set; }

    public static string NameOf(string tenant) => "Org " + tenant;

    internal static void Map(IEndpointRouteBuilder a, FakeBlueId blueId)
    {
        var all = blueId.Partners.All;
        object People(FakePartnership p, bool ids) => p.People.Select(x => new
        {
            userId = ids ? x.UserId : null, displayName = blueId.Data.Users[x.UserId].DisplayName, userPrincipalName = blueId.Data.Users[x.UserId].Upn, roles = x.Roles, lastSignInAt = (DateTimeOffset?)null,
        }).ToList();
        object Partner(FakePartnership p) => new
        {
            id = p.Id, name = p.Name, partnerTenantId = p.PartnerTenant, partnerName = NameOf(p.PartnerTenant), partnerDomain = "partner.test", status = p.Status, roles = p.Roles, days = p.Days, people = People(p, false),
            acceptedAt = p.AcceptedAt, endsAt = p.AcceptedAt!.Value.AddDays(p.Days), endedAt = p.EndedAt, endedBy = p.EndedBy,
        };
        object Customer(FakePartnership p) => new
        {
            id = p.Id, name = p.Name, customerTenantId = p.CustomerTenant, customerName = NameOf(p.CustomerTenant!), customerDomain = (string?)null, status = p.Status, roles = p.Roles, days = p.Days, people = People(p, true),
            acceptedAt = p.AcceptedAt, endsAt = p.AcceptedAt!.Value.AddDays(p.Days), endedAt = p.EndedAt, endedBy = p.EndedBy,
        };
        RouteHandlerBuilder On(string method, string path, string[] roles, Func<FakeAdminApi.Caller, HttpContext, JsonElement, IResult> act) => a.MapMethods(path, [method], async (HttpContext ctx) =>
        {
            if (blueId.Partners.Missing) return Results.StatusCode(404);
            var (c, err) = await FakeAdminApi.AuthAsync(ctx, blueId, roles);
            if (c is null) return err!;
            return act(c, ctx, ctx.Request.ContentLength > 0 || ctx.Request.HasJsonContentType() ? await ctx.Request.ReadFromJsonAsync<JsonElement>() : default);
        });
        static List<string> Roles(JsonElement b) => b.GetProperty("roles").EnumerateArray().Select(r => r.GetString()!).ToList();
        static IResult End(FakePartnership p, string by, Func<FakePartnership, object> show)
        {
            if (p.Status != "ACTIVE") return Fail(409, "partner_relationship_ended");
            (p.Status, p.EndedAt, p.EndedBy, p.People) = ("ENDED", DateTimeOffset.UtcNow, by, []);
            return Ok(show(p));
        }
        FakePartnership? OfCustomer(FakeAdminApi.Caller c, HttpContext ctx) => all.GetValueOrDefault((string)ctx.Request.RouteValues["id"]!) is { AcceptedAt: not null } p && p.CustomerTenant == c.Tid ? p : null;
        FakePartnership? OfPartner(FakeAdminApi.Caller c, HttpContext ctx) => all.GetValueOrDefault((string)ctx.Request.RouteValues["id"]!) is { AcceptedAt: not null } p && p.PartnerTenant == c.Tid ? p : null;
        (FakePartnership? Found, IResult? Error) Invited(FakeAdminApi.Caller c, JsonElement b)
        {
            var p = all.Values.FirstOrDefault(x => x.Code == b.GetProperty("code").GetString());
            if (p is null) return (null, Fail(404, "partner_invitation_not_found"));
            if (p.PartnerTenant == c.Tid) return (null, Fail(409, "partner_invitation_own"));
            if (p.Status == "WITHDRAWN") return (null, Fail(409, "partner_invitation_withdrawn"));
            if (p.Status != "INVITED") return (null, Fail(409, "partner_invitation_used"));
            return p.InvitationEnds < DateTimeOffset.UtcNow ? (null, Fail(409, "partner_invitation_expired")) : (p, null);
        }

        On("GET", "/partners", Readers, (c, _, _) => Ok(all.Values.Where(p => p.CustomerTenant == c.Tid && p.AcceptedAt is not null).Select(Partner).ToList()));
        On("POST", "/partners/invitations/look", Writers, (c, _, b) => Invited(c, b) is { Found: { } p } ? Ok(new { name = p.Name, partnerName = NameOf(p.PartnerTenant), partnerDomain = "partner.test", roles = p.Roles, days = p.Days, expiresAt = p.InvitationEnds }) : Invited(c, b).Error!);
        On("POST", "/partners/invitations/accept", Writers, (c, _, b) =>
        {
            var (p, err) = Invited(c, b);
            if (p is null) return err!;
            if (blueId.Partners.NeedsMfa) return Fail(403, "partner_mfa_required");
            var roles = Roles(b);
            if (roles.Count == 0 || roles.Except(p.Roles).Any()) return Fail(400, "partner_role_not_delegable", "roles");
            (p.CustomerTenant, p.Roles, p.Status, p.AcceptedAt) = (c.Tid, roles, "ACTIVE", DateTimeOffset.UtcNow);
            return Ok(Partner(p));
        });
        On("POST", "/partners/invitations/decline", Writers, (c, _, b) =>
        {
            var (p, err) = Invited(c, b);
            if (p is null) return err!;
            p.Status = "DECLINED";
            return Ok(new { });
        });
        On("DELETE", "/partners/{id}/roles/{role}", Writers, (c, ctx, _) =>
        {
            if (OfCustomer(c, ctx) is not { } p) return Fail(404, "partner_relationship_not_found");
            if (p.Status != "ACTIVE") return Fail(409, "partner_relationship_ended");
            var role = (string)ctx.Request.RouteValues["role"]!;
            if (p.Roles.Count == 1) return End(p, "CUSTOMER", Partner);
            p.Roles.Remove(role);
            return Ok(Partner(p));
        });
        On("POST", "/partners/{id}/end", Writers, (c, ctx, _) => OfCustomer(c, ctx) is { } p ? End(p, "CUSTOMER", Partner) : Fail(404, "partner_relationship_not_found"));

        On("GET", "/customers", Readers, (c, _, _) => Ok(all.Values.Where(p => p.PartnerTenant == c.Tid && p.AcceptedAt is not null).Select(Customer).ToList()));
        On("GET", "/customers/delegable-roles", Readers, (_, _, _) => Ok(Delegable));
        On("GET", "/customers/invitations", Readers, (c, _, _) => Ok(all.Values.Where(p => p.PartnerTenant == c.Tid && p.AcceptedAt is null).Select(p => new
        {
            id = p.Id, name = p.Name, roles = p.Roles, days = p.Days, status = p.Status == "INVITED" ? p.InvitationEnds < DateTimeOffset.UtcNow ? "EXPIRED" : "PENDING" : p.Status, createdAt = p.CreatedAt, expiresAt = p.InvitationEnds,
        }).ToList()));
        On("POST", "/customers/invitations", Writers, (c, _, b) =>
        {
            var roles = Roles(b);
            if (roles.Except(Delegable).Any()) return Fail(400, "partner_role_not_delegable", "roles");
            var p = new FakePartnership { Name = b.GetProperty("name").GetString()!, PartnerTenant = c.Tid, Roles = roles, Days = b.GetProperty("days").GetInt32() };
            all[p.Id] = p;
            return Ok(new { id = p.Id, code = p.Code, expiresAt = p.InvitationEnds });
        });
        On("DELETE", "/customers/invitations/{id}", Writers, (c, ctx, _) =>
        {
            if (all.GetValueOrDefault((string)ctx.Request.RouteValues["id"]!) is not { AcceptedAt: null } p || p.PartnerTenant != c.Tid) return Fail(404, "partner_invitation_not_found");
            p.Status = "WITHDRAWN";
            return Ok(new { });
        });
        On("PUT", "/customers/{id}/people", Writers, (c, ctx, b) =>
        {
            if (OfPartner(c, ctx) is not { } p) return Fail(404, "partner_relationship_not_found");
            if (p.Status != "ACTIVE") return Fail(409, "partner_relationship_ended");
            var people = b.GetProperty("people").EnumerateArray().Select(x => (UserId: x.GetProperty("userId").GetString()!, Roles: Roles(x).ToArray())).ToList();
            if (people.Any(x => !blueId.Data.Users.TryGetValue(x.UserId, out var u) || u.TenantId != c.Tid || x.Roles.Except(p.Roles).Any())) return Fail(400, "partner_people_invalid", "people");
            p.People = people;
            return Ok(Customer(p));
        });
        On("POST", "/customers/{id}/end", Writers, (c, ctx, _) => OfPartner(c, ctx) is { } p ? End(p, "PARTNER", Customer) : Fail(404, "partner_relationship_not_found"));
    }
}
