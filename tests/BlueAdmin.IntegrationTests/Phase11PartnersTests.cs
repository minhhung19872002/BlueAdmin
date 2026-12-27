using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Partner relationships (docs/11 M-206 to M-208, BlueID contract 1.87): the partner is tenant A, the customer tenant B.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11PartnersTests(BlueAdminFixture fx)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();

    private static async Task<string?> Code(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    private async Task<FakePartnership> InviteAsync(AdminBrowser partner, string name, params string[] roles)
    {
        var made = await partner.SendAsync(HttpMethod.Post, "/api/partners/customers/invitations", new { name, roles, days = 90 });
        made.StatusCode.Should().Be(HttpStatusCode.OK, await made.Content.ReadAsStringAsync());
        var body = await Json(made);
        var p = fx.BlueId.Partners.All[body.GetProperty("id").GetString()!];
        body.GetProperty("link").GetString().Should().EndWith("/settings/partners/accept#" + Uri.EscapeDataString(p.Code));
        return p;
    }

    [Fact]
    public async Task A_partner_is_invited_accepted_with_fewer_roles_given_people_and_ended()
    {
        using var partner = await fx.SignInAsync(fx.GlobalAdmin);
        using var customer = await fx.SignInAsync(fx.OtherTenantAdmin);
        var name = "Care " + Guid.NewGuid().ToString("N")[..6];
        (await Code(await partner.SendAsync(HttpMethod.Post, "/api/partners/customers/invitations", new { name, roles = new[] { "USER_ADMIN" }, days = 731 }))).Should().Be("field_invalid");
        (await Code(await partner.SendAsync(HttpMethod.Post, "/api/partners/customers/invitations", new { name, roles = new[] { "GLOBAL_ADMIN" }, days = 30 }))).Should().Be("partner_role_not_delegable");
        var p = await InviteAsync(partner, name, "USER_ADMIN", "GROUPS_ADMIN", "HELPDESK_ADMIN");

        (await Code(await partner.SendAsync(HttpMethod.Post, "/api/partners/invitations/look", new { code = p.Code }))).Should().Be("partner_invitation_own");
        (await Code(await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/look", new { code = "no-such" }))).Should().Be("partner_invitation_not_found");
        var seen = await Json(await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/look", new { code = p.Code }));
        seen.GetProperty("partnerName").GetString().Should().Be(FakePartners.NameOf(BlueAdminFixture.TenantA));

        fx.BlueId.Partners.NeedsMfa = true;
        try
        {
            (await Code(await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/accept", new { code = p.Code, roles = new[] { "USER_ADMIN" } }))).Should().Be("partner_mfa_required");
        }
        finally
        {
            fx.BlueId.Partners.NeedsMfa = false;
        }
        (await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/accept", new { code = p.Code, roles = new[] { "USER_ADMIN", "GROUPS_ADMIN" }, partnerName = "A" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Code(await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/accept", new { code = p.Code, roles = new[] { "USER_ADMIN" } }))).Should().Be("partner_invitation_used");

        // Each side sees its own half.
        var ofCustomer = (await customer.GetJsonAsync<JsonElement>("/api/partners")).GetProperty("partners").GetProperty("value").EnumerateArray().Single(x => x.GetProperty("id").GetString() == p.Id);
        ofCustomer.GetProperty("roles").EnumerateArray().Select(r => r.GetString()).Should().Equal("USER_ADMIN", "GROUPS_ADMIN");
        (await partner.SendAsync(HttpMethod.Post, $"/api/partners/{p.Id}/end")).StatusCode.Should().Be(HttpStatusCode.NotFound, "the partner ends it as a customer of its own, not as the customer");

        object People(params string[] roles) => new { people = new[] { new { userId = fx.GlobalAdmin.Id, roles } } };
        (await Code(await partner.SendAsync(HttpMethod.Put, $"/api/partners/customers/{p.Id}/people", People()))).Should().Be("partner_people_invalid");
        (await partner.SendAsync(HttpMethod.Put, $"/api/partners/customers/{p.Id}/people", People("USER_ADMIN"))).StatusCode.Should().Be(HttpStatusCode.OK);
        (await partner.GetJsonAsync<JsonElement>("/api/partners")).GetProperty("mine").EnumerateArray().Select(x => x.GetString()).Should().Contain(p.Id);

        (await customer.SendAsync(HttpMethod.Delete, $"/api/partners/{p.Id}/roles/GROUPS_ADMIN")).StatusCode.Should().Be(HttpStatusCode.OK);
        p.Roles.Should().Equal("USER_ADMIN");
        var ended = await customer.SendAsync(HttpMethod.Post, $"/api/partners/{p.Id}/end");
        (await Json(ended)).GetProperty("endedBy").GetString().Should().Be("CUSTOMER");
        (await Code(await partner.SendAsync(HttpMethod.Post, $"/api/partners/customers/{p.Id}/end"))).Should().Be("partner_relationship_ended");

        (await fx.AuditCountAsync("customer.invite", name)).Should().Be(2, "the refused one was asked of BlueID too");
        (await fx.AuditCountAsync("customer.people.update", p.Id)).Should().Be(1);
        (await fx.AuditCountAsync("partner.role.remove", p.Id)).Should().Be(1);
        (await fx.AuditCountAsync("partner.end", p.Id)).Should().Be(2, "with the one the partner was refused");
    }

    [Fact]
    public async Task An_invitation_is_declined_or_withdrawn()
    {
        using var partner = await fx.SignInAsync(fx.GlobalAdmin);
        using var customer = await fx.SignInAsync(fx.OtherTenantAdmin);
        var declined = await InviteAsync(partner, "Declined", "USER_ADMIN");
        (await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/decline", new { code = declined.Code })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var withdrawn = await InviteAsync(partner, "Withdrawn", "USER_ADMIN");
        (await partner.SendAsync(HttpMethod.Delete, "/api/partners/customers/invitations/" + withdrawn.Id)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await Code(await customer.SendAsync(HttpMethod.Post, "/api/partners/invitations/look", new { code = withdrawn.Code }))).Should().Be("partner_invitation_withdrawn");
        var list = (await partner.GetJsonAsync<JsonElement>("/api/partners")).GetProperty("invitations").GetProperty("value").EnumerateArray().ToDictionary(i => i.GetProperty("id").GetString()!, i => i.GetProperty("status").GetString());
        list[declined.Id].Should().Be("DECLINED");
        list[withdrawn.Id].Should().Be("WITHDRAWN");
    }

    [Fact]
    public async Task An_older_BlueID_leaves_the_page_waiting()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.BlueId.Partners.Missing = true;
        try
        {
            var d = await b.GetJsonAsync<JsonElement>("/api/partners");
            foreach (var part in new[] { "partners", "customers", "invitations", "delegableRoles" })
                d.GetProperty(part).GetProperty("state").GetString().Should().Be("AwaitingBlueId", part);
        }
        finally
        {
            fx.BlueId.Partners.Missing = false;
        }
    }

    [Fact]
    public async Task Someone_of_a_partner_works_in_the_customers_organization_through_the_admin_api_only()
    {
        var tag = "pt" + Guid.NewGuid().ToString("N")[..6];
        var home = Guid.NewGuid().ToString("D");
        var worker = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Partner Person", "USER_ADMIN");
        worker.Partner = ("rel-" + tag, home, "Care Company");
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "p@acme.test", "Customer Person");
        person.ManagerId = fx.GlobalAdmin.Id;
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Group " + tag);
        using var b = await fx.SignInAsync(worker);

        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("partner").GetProperty("name").GetString().Should().Be("Care Company");
        (await b.GetJsonAsync<JsonElement>("/api/users?view=active&search=" + tag)).GetProperty("users").GetProperty("state").GetString().Should().Be("Ok");
        var detail = await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id);
        detail.GetProperty("licenses").GetProperty("state").GetString().Should().Be("Ok");
        detail.GetProperty("groups").GetProperty("state").GetString().Should().Be("Ok");
        detail.GetProperty("manager").GetProperty("value").GetProperty("id").GetString().Should().Be(fx.GlobalAdmin.Id);
        detail.GetProperty("products").GetArrayLength().Should().Be(0, "products give partners no token");
        (await b.GetJsonAsync<JsonElement>("/api/users/" + fx.GlobalAdmin.Id)).GetProperty("directReports").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("id").GetString()).Should().Contain(person.Id);
        person.ManagerId = Guid.NewGuid().ToString("D");
        (await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id)).GetProperty("manager").GetProperty("code").GetString().Should().Be("manager_not_found", "BlueID's own answer is kept");
        fx.BlueId.NoManagersInAdminApi = true;
        try
        {
            (await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id)).GetProperty("manager").GetProperty("code").GetString().Should().Be("partner_session", "a BlueID before contract 1.88");
        }
        finally
        {
            fx.BlueId.NoManagersInAdminApi = false;
        }
        (await b.GetJsonAsync<JsonElement>("/api/home")).GetProperty("products").EnumerateArray().Select(x => x.GetProperty("product").GetString()).Should().Equal("ID");
        (await b.GetJsonAsync<JsonElement>("/api/groups/" + group.Id)).GetProperty("group").GetProperty("displayName").GetString().Should().Be("Group " + tag);
        // Products give partners no token; nothing is asked of them.
        (await b.GetAsync($"/api/users/{person.Id}/products/MAIL")).StatusCode.Should().NotBe(HttpStatusCode.InternalServerError);

        // They hand over nothing themselves.
        (await b.SendAsync(HttpMethod.Post, "/api/partners/customers/invitations", new { name = "x", roles = new[] { "USER_ADMIN" }, days = 1 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.GetJsonAsync<JsonElement>("/api/partners")).GetProperty("canEdit").GetBoolean().Should().BeFalse();

        var left = await b.SendAsync(HttpMethod.Post, "/api/session/leave-partner");
        left.StatusCode.Should().Be(HttpStatusCode.OK);
        (await Json(left)).GetProperty("url").GetString().Should().Contain("/switch?tenant=" + home + "&ReturnUrl=");
        (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task A_fresh_sign_in_stays_in_the_organization_the_change_is_for()
    {
        var tag = "ra" + Guid.NewGuid().ToString("N")[..6];
        var worker = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Partner Person", "USER_ADMIN");
        worker.Partner = ("rel-" + tag, Guid.NewGuid().ToString("D"), "Care Company");
        using var b = await fx.SignInAsync(worker);
        await b.SignInAsync(fx.BlueId, worker.Upn, reauth: true);
        var asked = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(fx.BlueId.AuthorizeRequests.Last());
        asked["prompt"].ToString().Should().Be("login");
        asked["bid_tenant"].ToString().Should().Be(BlueAdminFixture.TenantA, "BlueID signs partners in at home and brings them back");
        asked["acr_values"].ToString().Should().Be("urn:blueid:acr:mfa");

        // Came back from another organization: refused, and the session they had goes on.
        await b.SignInAsync(fx.BlueId, fx.OtherTenantAdmin.Upn, reauth: true);
        b.LastCallback!.Headers.Location!.ToString().Should().Contain("reauth_other_organization");
        (await b.GetJsonAsync<JsonElement>("/api/me")).GetProperty("partner").GetProperty("name").GetString().Should().Be("Care Company");

        // Everyone else is not sent anywhere.
        using var own = await fx.SignInAsync(fx.GlobalAdmin, reauth: true);
        fx.BlueId.AuthorizeRequests.Last().Should().NotContain("bid_tenant");
    }

    [Fact]
    public async Task The_link_into_a_customer_goes_to_BlueID_and_comes_back_to_the_sign_in()
    {
        using var b = fx.Anonymous();
        var id = Guid.NewGuid();
        var r = await b.GetAsync("/partner/" + id);
        r.StatusCode.Should().Be(HttpStatusCode.Redirect);
        r.Headers.Location!.ToString().Should().Contain($"/partner/{id}/start?returnUrl=").And.EndWith(Uri.EscapeDataString("/signin"));
        (await b.GetAsync("/partner/not-an-id")).Headers.Location.Should().BeNull();
        using var own = await fx.SignInAsync(fx.GlobalAdmin);
        (await own.SendAsync(HttpMethod.Post, "/api/session/leave-partner")).StatusCode.Should().Be(HttpStatusCode.NotFound, "only a partner's session has somewhere to go back to");
    }
}
