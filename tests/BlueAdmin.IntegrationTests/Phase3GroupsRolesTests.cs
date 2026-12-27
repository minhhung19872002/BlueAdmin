using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase3GroupsRolesTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Ownerless_filter_lists_only_groups_nobody_owns()
    {
        // "Ownerless groups" in the Microsoft 365 admin center (docs/11 M-108): BlueAdmin reads each group's owners.
        var tag = "Orphan" + Guid.NewGuid().ToString("N")[..6];
        var owned = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " owned");
        owned.Owners.Add(fx.UserAdmin.Id);
        var orphan = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " orphan");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var list = await b.GetJsonAsync<JsonElement>($"/api/groups?ownerless=true&search={tag}");
        list.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(orphan.Id);
        list.GetProperty("nextCursor").ValueKind.Should().Be(JsonValueKind.Null);
        (await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}")).GetProperty("groups").GetProperty("value").GetArrayLength().Should().Be(2);

        // The export follows the filter on screen.
        var csv = await (await b.GetAsync($"/api/groups/export?ownerless=true&search={tag}")).Content.ReadAsStringAsync();
        csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1).Should().ContainSingle().Which.Should().Contain(orphan.Id);
        csv.Should().NotContain(owned.Id);

        // Owners that cannot be read are said so, never taken for "has an owner".
        orphan.OwnersBroken = true;
        try
        {
            var broken = (await b.GetJsonAsync<JsonElement>($"/api/groups?ownerless=true&search={tag}")).GetProperty("groups");
            broken.GetProperty("state").GetString().Should().Be("Unavailable");
            (await b.GetAsync($"/api/groups/export?ownerless=true&search={tag}")).StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        }
        finally
        {
            orphan.OwnersBroken = false;
        }
    }

    [Fact]
    public async Task Ownerless_policy_is_saved_and_emails_members_of_groups_nobody_owns()
    {
        // docs/11 M-133: how many members to ask is BlueAdmin's; "notify" emails that many members of each ownerless group.
        var tag = "NoOwner" + Guid.NewGuid().ToString("N")[..6];
        var orphan = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " orphan");
        var first = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "1@acme.test", tag + " One");
        var second = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "2@acme.test", tag + " Two");
        orphan.Members.Add(("user", first.Id));
        orphan.Members.Add(("user", second.Id));
        var owned = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " owned");
        owned.Owners.Add(fx.UserAdmin.Id);
        owned.Members.Add(("user", second.Id));
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            var policy = await b.GetJsonAsync<JsonElement>("/api/groups/ownerless-policy");
            policy.GetProperty("membersToNotify").GetInt32().Should().Be(2);
            (await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 0 })).StatusCode.Should().Be(System.Net.HttpStatusCode.BadRequest);
            var saved = await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 1, note = "Thanks from IT " + tag });
            saved.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);

            var started = await b.SendAsync(HttpMethod.Post, "/api/groups/ownerless-policy/notify");
            started.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
            var id = JsonDocument.Parse(await started.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            JsonElement op = default;
            for (var i = 0; i < 200; i++)
            {
                op = await b.GetJsonAsync<JsonElement>("/api/operations/" + id);
                if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
                await Task.Delay(100);
            }
            op.GetProperty("kind").GetString().Should().Be("groups.ownerless.notify");
            var items = op.GetProperty("items").EnumerateArray().ToList();
            items.Should().Contain(x => x.GetProperty("key").GetString() == orphan.Id && x.GetProperty("state").GetString() == "Succeeded");
            items.Should().NotContain(x => x.GetProperty("key").GetString() == owned.Id);
            fx.Emails.To(first.Upn).Should().Contain(m => m.Body.Contains(orphan.DisplayName, StringComparison.Ordinal) && m.Body.Contains("Thanks from IT " + tag, StringComparison.Ordinal)
                && m.Body.Contains($"owner-claim?code={orphan.Id}.{first.Id}", StringComparison.Ordinal));
            fx.Emails.To(second.Upn).Should().BeEmpty("one member per group was asked");

            var after = await b.GetJsonAsync<JsonElement>("/api/groups/ownerless-policy");
            after.GetProperty("lastNotifiedAt").ValueKind.Should().Be(JsonValueKind.String);
            after.GetProperty("membersToNotify").GetInt32().Should().Be(1);
            (await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=group.ownerless.notify")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);
            (await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=group.ownerlessPolicy.update")).GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);
        }
        finally
        {
            orphan.Owners.Add(fx.UserAdmin.Id);
            await b.SendAsync(HttpMethod.Put, "/api/groups/ownerless-policy", new { membersToNotify = 2 });
        }
    }

    [Fact]
    public async Task Groups_list_filters_by_type_at_BlueID_and_names_pending_requests()
    {
        var tag = Unique("Grp");
        var sec = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Security");
        var dist = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Distribution", "DISTRIBUTION");
        var dyn = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " Dynamic", membership: "DYNAMIC");
        fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantB, tag + " Other tenant");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var all = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}");
        all.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().BeEquivalentTo([sec.Id, dist.Id, dyn.Id]);
        var onlyDist = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}&type=DISTRIBUTION");
        onlyDist.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(dist.Id);
        var onlyDyn = await b.GetJsonAsync<JsonElement>($"/api/groups?search={tag}&type=DYNAMIC");
        onlyDyn.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Equal(dyn.Id);
        all.GetProperty("capabilities").GetProperty("create").GetProperty("available").GetBoolean().Should().BeTrue("POST /admin/v1/groups (contract 1.23, B-14)");
        all.GetProperty("capabilities").GetProperty("restore").GetProperty("available").GetBoolean().Should().BeTrue("POST /admin/v1/groups/{id}/restore (contract 1.25, B-19)");
        all.GetProperty("capabilities").GetProperty("members").GetProperty("available").GetBoolean().Should().BeTrue();

        // Export (A-022): the same type and search, as CSV, paged through BlueID; one audit row.
        var csv = await b.GetAsync($"/api/groups/export?search={tag}&type=DISTRIBUTION");
        csv.StatusCode.Should().Be(System.Net.HttpStatusCode.OK);
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var text = await csv.Content.ReadAsStringAsync();
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("displayName,mail,type,membership,visibility,description,createdAt,id");
        lines.Skip(1).Should().ContainSingle().Which.Should().Contain(dist.Id).And.Contain("DISTRIBUTION");
        text.Should().NotContain(sec.Id);
        (await fx.AuditCountAsync("group.export", "DISTRIBUTION")).Should().BeGreaterThanOrEqualTo(1);
    }

    [Fact]
    public async Task Groups_are_created_edited_given_owners_and_licences_and_deleted_through_BlueID_admin_api()
    {
        var name = Unique("Sales ");
        var owner = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("own") + "@acme.test", "Group Owner");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var bad = await b.SendAsync(HttpMethod.Post, "/api/groups", new { displayName = name, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = "sales", domain = "unknown.test" });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(bad)).GetProperty("code").GetString().Should().Be("domain_not_verified");
        var local = Unique("sales");
        var created = await b.SendAsync(HttpMethod.Post, "/api/groups",
            new { displayName = name, type = "DISTRIBUTION", membership = "ASSIGNED", mailLocalPart = local, domain = "acme.test", description = "Sales team", visibility = "PRIVATE" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var id = (await Json(created)).GetProperty("id").GetString()!;
        var g = fx.BlueId.Data.Groups[id];
        g.Mail.Should().Be(local + "@acme.test");
        g.Visibility.Should().Be("PRIVATE");

        (await b.SendAsync(HttpMethod.Patch, $"/api/groups/{id}", new { displayName = name + " EU", description = "" })).StatusCode.Should().Be(HttpStatusCode.OK);
        g.DisplayName.Should().Be(name + " EU");
        g.Description.Should().BeNull();
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/owners", new { userId = owner.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        g.Owners.Should().Equal(owner.Id);

        var assigned = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/licenses", new { sku = "mail.standard" });
        assigned.StatusCode.Should().Be(HttpStatusCode.OK, await assigned.Content.ReadAsStringAsync());
        (await Json(assigned)).EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.standard");
        var detail = await b.GetJsonAsync<JsonElement>($"/api/groups/{id}");
        detail.GetProperty("licenses").GetProperty("value").EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.standard");
        detail.GetProperty("owners").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("id").GetString()).Should().Equal(owner.Id);
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}/licenses/mail.standard")).StatusCode.Should().Be(HttpStatusCode.OK);
        g.Licenses.Should().BeEmpty();
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}/owners/{owner.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/groups/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.Data.Groups.Should().NotContainKey(id);

        // Contract 1.25 (B-19): BlueID keeps the group 30 days; restore brings it back, or delete it for good.
        var deleted = await b.GetJsonAsync<JsonElement>("/api/groups/deleted");
        deleted.GetProperty("state").GetString().Should().Be("Ok");
        var row = deleted.GetProperty("value").EnumerateArray().Single(g => g.GetProperty("id").GetString() == id);
        row.GetProperty("restoreUntil").GetDateTimeOffset().Should().BeAfter(DateTimeOffset.UtcNow.AddDays(29));
        (await helpdesk.GetAsync("/api/groups/deleted")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var restored = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/restore");
        restored.StatusCode.Should().Be(HttpStatusCode.OK, await restored.Content.ReadAsStringAsync());
        (await Json(restored)).GetProperty("group").GetProperty("id").GetString().Should().Be(id);
        fx.BlueId.Data.Groups.Should().ContainKey(id);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/restore")).StatusCode.Should().Be(HttpStatusCode.NotFound, "it is no longer deleted");

        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        // Someone took the address meanwhile: BlueID restores nothing (409 group_mail_taken).
        var squatter = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Squatter"));
        squatter.Mail = local + "@acme.test";
        var taken = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/restore");
        (await Json(taken)).GetProperty("code").GetString().Should().Be("group_mail_taken");
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{id}/permanent")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.GetJsonAsync<JsonElement>("/api/groups/deleted")).GetProperty("value").EnumerateArray().Should().NotContain(g => g.GetProperty("id").GetString() == id);

        foreach (var action in new[] { "group.update", "group.owner.add", "group.owner.remove", "group.license.assign", "group.license.remove", "group.delete.permanent" })
            (await fx.AuditCountAsync(action, id)).Should().Be(1, action);
        (await fx.AuditCountAsync("group.delete", id)).Should().Be(2);
        (await fx.AuditCountAsync("group.restore", id)).Should().Be(3, "the two refused restores are audited too");
        (await fx.AuditCountAsync("group.create", local + "@acme.test")).Should().Be(1);
    }

    [Fact]
    public async Task Private_groups_are_managed_by_admins_who_are_not_in_them()
    {
        var tag = Unique("priv");
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "p@acme.test", "Private member");
        var other = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "o@acme.test", "Joins later");
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, tag + " board");
        g.Visibility = "PRIVATE";
        g.Members.Add(("user", person.Id));
        using var b = await fx.SignInAsync(fx.UserAdmin);

        (await b.GetJsonAsync<JsonElement>("/api/groups?search=" + tag)).GetProperty("groups").GetProperty("value").EnumerateArray()
            .Select(x => x.GetProperty("id").GetString()).Should().Equal(g.Id);
        var detail = await b.GetJsonAsync<JsonElement>("/api/groups/" + g.Id);
        detail.GetProperty("members").GetProperty("value").EnumerateArray().Select(x => x.GetProperty("id").GetString()).Should().Equal(person.Id);
        (await b.GetJsonAsync<JsonElement>("/api/users/" + person.Id)).GetProperty("groups").GetProperty("value").EnumerateArray()
            .Select(x => x.GetProperty("id").GetString()).Should().Equal([g.Id], "leaving someone out of a private group on offboarding would go unseen");
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = other.Id })).IsSuccessStatusCode.Should().BeTrue();
        g.Members.Select(m => m.Id).Should().Equal(person.Id, other.Id);
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{g.Id}/members/{person.Id}")).IsSuccessStatusCode.Should().BeTrue();
        g.Members.Select(m => m.Id).Should().Equal(other.Id);

        // BlueID's /admin/v1 refuses the helpdesk role groups: it still gets what the directory shows everyone.
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        var list = await helpdesk.GetJsonAsync<JsonElement>("/api/groups?search=" + tag);
        list.GetProperty("groups").GetProperty("state").GetString().Should().Be("Ok");
        list.GetProperty("groups").GetProperty("value").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task A_group_gets_another_address_on_a_verified_domain()
    {
        var tag = Unique("addr");
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "p@acme.test", "Has the address");
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "List " + tag, "DISTRIBUTION");
        g.Mail = tag + "@acme.test";
        var security = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Security " + tag);
        using var b = await fx.SignInAsync(fx.UserAdmin);

        async Task<string?> CodeAsync(string id, object body)
        {
            var r = await b.SendAsync(HttpMethod.Patch, "/api/groups/" + id, body);
            return r.IsSuccessStatusCode ? null : (await Json(r)).GetProperty("code").GetString();
        }

        (await CodeAsync(g.Id, new { mailLocalPart = "has space", domain = "acme.test" })).Should().Be("mail_invalid");
        (await CodeAsync(g.Id, new { mailLocalPart = tag, domain = "unknown.test" })).Should().Be("domain_not_verified");
        (await CodeAsync(security.Id, new { mailLocalPart = tag + "x", domain = "acme.test" })).Should().Be("group_without_mail");
        (await CodeAsync(g.Id, new { mailLocalPart = person.Upn.Split('@')[0], domain = "acme.test" })).Should().Be("group_mail_taken");
        g.Mail.Should().Be(tag + "@acme.test");

        (await CodeAsync(g.Id, new { mailLocalPart = tag, domain = "acme.test", displayName = g.DisplayName })).Should().BeNull();
        (await fx.AuditCountAsync("group.update", g.Id)).Should().Be(1, "only the refused change reached BlueID: the same address is no change");
        (await CodeAsync(g.Id, new { mailLocalPart = tag + "new", domain = "acme.test" })).Should().BeNull();
        g.Mail.Should().Be(tag + "new@acme.test");
        (await fx.AuditCountAsync("group.update", g.Id)).Should().Be(2);
    }

    [Fact]
    public async Task A_group_has_extra_addresses()
    {
        // BlueID contract 1.44 (B-36).
        var tag = Unique("galias");
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "p@acme.test", "Has the address");
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "List " + tag, "DISTRIBUTION");
        g.Mail = tag + "@acme.test";
        var security = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, "Security " + tag);
        using var b = await fx.SignInAsync(fx.UserAdmin);

        async Task<string?> AddAsync(string id, string local, string domain = "acme.test")
        {
            var r = await b.SendAsync(HttpMethod.Post, $"/api/groups/{id}/aliases", new { mailLocalPart = local, domain });
            return r.IsSuccessStatusCode ? null : (await Json(r)).GetProperty("code").GetString();
        }

        (await AddAsync(g.Id, "has space")).Should().Be("mail_invalid");
        (await AddAsync(g.Id, tag, "unknown.test")).Should().Be("domain_not_verified");
        (await AddAsync(security.Id, tag + "x")).Should().Be("group_without_mail");
        (await AddAsync(g.Id, person.Upn.Split('@')[0])).Should().Be("address_taken");
        (await AddAsync(g.Id, tag + "b")).Should().BeNull();
        var addresses = (await b.GetJsonAsync<JsonElement>("/api/groups/" + g.Id)).GetProperty("group").GetProperty("addresses");
        addresses.EnumerateArray().Select(a => a.GetProperty("type").GetString() + " " + a.GetProperty("address").GetString())
            .Should().Equal("PRIMARY " + g.Mail, $"ALIAS {tag}b@acme.test");

        var primary = await b.SendAsync(HttpMethod.Delete, $"/api/groups/{g.Id}/aliases/{Uri.EscapeDataString(g.Mail)}");
        (await Json(primary)).GetProperty("code").GetString().Should().Be("address_is_primary");
        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{g.Id}/aliases/{tag}b%40acme.test")).IsSuccessStatusCode.Should().BeTrue();
        g.Aliases.Should().BeEmpty();
        (await fx.AuditCountAsync("group.alias.add", g.Id)).Should().Be(2, "the address already in use was asked of BlueID too");
        (await fx.AuditCountAsync("group.alias.remove", g.Id)).Should().Be(2);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/aliases", new { mailLocalPart = tag + "c", domain = "acme.test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Admin_and_product_roles_are_assigned_and_removed_through_BlueID_and_audited()
    {
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("role") + "@acme.test", "Role Person");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var unknown = await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "NO_SUCH_ROLE", userId = person.Id });
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "HELPDESK_ADMIN", userId = person.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.AdminRoles.Should().Equal("HELPDESK_ADMIN");
        var detail = await b.GetJsonAsync<JsonElement>($"/api/users/{person.Id}");
        var assignment = detail.GetProperty("roles").GetProperty("value").EnumerateArray().Single();
        assignment.GetProperty("role").GetString().Should().Be("HELPDESK_ADMIN");
        (await b.SendAsync(HttpMethod.Delete, $"/api/roles/assignments/{assignment.GetProperty("id").GetString()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.AdminRoles.Should().BeEmpty();

        var roles = await b.GetJsonAsync<JsonElement>("/api/roles");
        var mailAdmin = roles.GetProperty("productRoles").GetProperty("value").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "Admin" && r.GetProperty("product").GetString() == "MAIL");
        var resourceId = mailAdmin.GetProperty("resourceId").GetString();
        (await b.SendAsync(HttpMethod.Post, "/api/roles/product-assignments", new { resourceId, role = "Admin", userId = person.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.AppRoles[mailAdmin.GetProperty("resource").GetString()!].Should().Equal("Admin");

        // Export admin list (A-031): BlueID and product roles with their holders.
        var export = await b.GetAsync("/api/roles/export");
        export.StatusCode.Should().Be(HttpStatusCode.OK);
        var csv = await export.Content.ReadAsStringAsync();
        csv.Should().StartWith("source,product,role,roleName,holderType,holder,holderId,scope,viaGroup");
        csv.Should().Contain("blueid,,GLOBAL_ADMIN").And.Contain(fx.GlobalAdmin.Id).And.Contain("product,MAIL,Admin").And.Contain(person.Id);
        (await fx.AuditCountAsync("role.export", "all")).Should().BeGreaterThanOrEqualTo(1);
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Mail admins"));
        var reader = await b.SendAsync(HttpMethod.Post, "/api/roles/product-assignments", new { resourceId, role = "Reader", groupId = group.Id });
        reader.StatusCode.Should().Be(HttpStatusCode.BadRequest, "the product's Reader role is for people only");
        (await Json(reader)).GetProperty("code").GetString().Should().Be("role_not_for_groups");
        (await b.SendAsync(HttpMethod.Post, "/api/roles/product-assignments/remove", new { resourceId, role = "Admin", userId = person.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await fx.AuditCountAsync("role.assign", person.Id)).Should().Be(1);
        (await fx.AuditCountAsync("role.remove", person.Id)).Should().Be(1);
        (await fx.AuditCountAsync("product_role.assign", person.Id)).Should().Be(1);
        (await fx.AuditCountAsync("product_role.remove", person.Id)).Should().Be(1);

        using var userAdmin = await fx.SignInAsync(fx.UserAdmin);
        (await userAdmin.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "GLOBAL_ADMIN", userId = person.Id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_group_made_for_it_holds_an_admin_role_and_gives_it_to_its_members()
    {
        var member = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("via") + "@acme.test", "Via Person");
        var plain = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Plain"));
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var name = Unique("Role holders");
        object Body(string type, string membership) => new { displayName = name, type, membership, dynamicRule = membership == "DYNAMIC" ? "department eq \"x\"" : null, mailLocalPart = "rh", domain = "acme.test", isAssignableToRole = true };
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/groups", Body("DISTRIBUTION", "ASSIGNED")))).GetProperty("code").GetString().Should().Be("group_role_assignable_invalid");
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/groups", Body("SECURITY", "DYNAMIC")))).GetProperty("code").GetString().Should().Be("group_role_assignable_invalid");
        using (var userAdmin = await fx.SignInAsync(fx.UserAdmin))
        {
            (await userAdmin.SendAsync(HttpMethod.Post, "/api/groups", Body("SECURITY", "ASSIGNED"))).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        var made = await b.SendAsync(HttpMethod.Post, "/api/groups", Body("SECURITY", "ASSIGNED"));
        made.IsSuccessStatusCode.Should().BeTrue(await made.Content.ReadAsStringAsync());
        var id = (await Json(made)).GetProperty("id").GetString()!;
        (await b.GetJsonAsync<JsonElement>("/api/groups/" + id)).GetProperty("group").GetProperty("isAssignableToRole").GetBoolean().Should().BeTrue();
        var offered = await b.GetJsonAsync<JsonElement>("/api/groups?top=200&roleAssignable=true");
        var ids = offered.GetProperty("groups").GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).ToList();
        ids.Should().Contain(id).And.NotContain(plain.Id);
        fx.BlueId.Data.Groups[id].Members.Add(("user", member.Id));

        (await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "GROUPS_ADMIN", groupId = id, userId = member.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "GROUPS_ADMIN", groupId = plain.Id }))).GetProperty("code").GetString().Should().Be("group_not_role_assignable");
        (await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "GROUPS_ADMIN", groupId = id })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var roles = await b.GetJsonAsync<JsonElement>("/api/roles");
        roles.GetProperty("assignToGroups").GetProperty("available").GetBoolean().Should().BeTrue();
        var holders = roles.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "GROUPS_ADMIN").GetProperty("holders").GetProperty("value").EnumerateArray().ToList();
        var group = holders.Single(h => h.GetProperty("id").GetString() == id);
        (group.GetProperty("type").GetString(), group.GetProperty("name").GetString()).Should().Be(("group", name));
        var through = holders.Single(h => h.GetProperty("id").GetString() == member.Id);
        through.GetProperty("via").GetString().Should().Be(name);

        var refused = await b.SendAsync(HttpMethod.Delete, "/api/roles/assignments/" + through.GetProperty("assignmentId").GetString());
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(refused)).GetProperty("code").GetString().Should().Be("role_from_group");
        (await b.SendAsync(HttpMethod.Delete, "/api/roles/assignments/" + group.GetProperty("assignmentId").GetString())).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.Data.Groups[id].AdminRoles.Should().BeEmpty();
        (await fx.AuditCountAsync("role.assign", id)).Should().Be(1);
        (await fx.AuditCountAsync("role.remove", id)).Should().Be(1);

        fx.BlueId.NoRoleGroups = true;
        try
        {
            (await b.SendAsync(HttpMethod.Post, "/api/groups", Body("SECURITY", "ASSIGNED"))).StatusCode.Should().Be(HttpStatusCode.NotImplemented, "an older BlueID would make an ordinary group");
            (await b.SendAsync(HttpMethod.Post, "/api/roles/assignments", new { role = "GROUPS_ADMIN", groupId = id })).StatusCode.Should().Be(HttpStatusCode.NotImplemented);
        }
        finally
        {
            fx.BlueId.NoRoleGroups = false;
        }
    }

    [Fact]
    public async Task The_last_global_admin_keeps_the_role()
    {
        using var b = await fx.SignInAsync(fx.OtherTenantAdmin);
        var roles = await b.GetJsonAsync<JsonElement>("/api/roles");
        var holders = roles.GetProperty("globalAdmins").GetProperty("value").EnumerateArray().ToList();
        if (holders.Count != 1) return; // another test gave tenant B a second global admin
        var r = await b.SendAsync(HttpMethod.Delete, $"/api/roles/assignments/{holders[0].GetProperty("assignmentId").GetString()}");
        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(r)).GetProperty("code").GetString().Should().Be("last_global_admin");
    }

    [Fact]
    public async Task Members_are_added_and_removed_through_BlueID_and_audited()
    {
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Members"));
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("m") + "@acme.test", "Member");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = u.Id })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var detail = await b.GetJsonAsync<JsonElement>($"/api/groups/{g.Id}");
        detail.GetProperty("members").GetProperty("value").EnumerateArray().Select(m => m.GetProperty("id").GetString()).Should().Equal(u.Id);

        var again = await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = u.Id });
        again.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(again)).GetProperty("code").GetString().Should().Be("member_exists");

        (await b.SendAsync(HttpMethod.Delete, $"/api/groups/{g.Id}/members/{u.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        g.Members.Should().BeEmpty();
    }

    [Fact]
    public async Task Dynamic_group_membership_cannot_be_edited()
    {
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Dyn"), membership: "DYNAMIC");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.SendAsync(HttpMethod.Post, $"/api/groups/{g.Id}/members", new { type = "user", id = fx.PlainUser.Id });
        r.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        (await Json(r)).GetProperty("code").GetString().Should().Be("group_is_dynamic");
    }

    [Fact]
    public async Task Group_of_other_tenant_is_not_found_and_readers_cannot_write()
    {
        var other = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantB, Unique("Foreign"));
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await b.GetAsync($"/api/groups/{other.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var mine = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Mine"));
        (await b.SendAsync(HttpMethod.Post, $"/api/groups/{mine.Id}/members", new { type = "user", id = fx.PlainUser.Id })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Resource_accounts_are_created_through_BlueID_admin_api()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var local = Unique("room");
        var r = await b.SendAsync(HttpMethod.Post, "/api/resources", new { kind = "ROOM", userNameLocalPart = local, domain = "acme.test", displayName = "Room 5", capacity = 12 });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        fx.BlueId.Data.Users.Values.Should().ContainSingle(u => u.Upn == local + "@acme.test" && u.AccountType == "RESOURCE" && u.ResourceKind == "ROOM");
        (await fx.AuditCountAsync("resource.create", local + "@acme.test")).Should().Be(1);
        var bad = await b.SendAsync(HttpMethod.Post, "/api/resources", new { kind = "ROOM", userNameLocalPart = "x", domain = "acme.test", displayName = "R", capacity = 0 });
        (await Json(bad)).GetProperty("code").GetString().Should().Be("capacity_invalid");
    }

    /// <summary>docs/11 M-123, M-149: a resource account's name, room size, place and phone are edited like a user (contract 8.6 PATCH with capacity, location).</summary>
    [Fact]
    public async Task Resource_accounts_change_name_capacity_and_location()
    {
        var data = fx.BlueId.Data;
        var room = data.AddUser(BlueAdminFixture.TenantA, Unique("room") + "@acme.test", "Room 6");
        room.AccountType = "RESOURCE";
        room.ResourceKind = "ROOM";
        var mailbox = data.AddUser(BlueAdminFixture.TenantA, Unique("sm") + "@acme.test", "Sales");
        mailbox.AccountType = "RESOURCE";
        mailbox.ResourceKind = "SHARED_MAILBOX";
        using var b = await fx.SignInAsync(fx.UserAdmin);
        async Task<string> ETag(string id) => (await b.GetJsonAsync<JsonElement>($"/api/users/{id}")).GetProperty("eTag").GetString()!;

        var ok = await b.SendAsync(HttpMethod.Patch, $"/api/users/{room.Id}", new { displayName = "Room 6 (big)", capacity = 20, location = "Floor 3" }, ifMatch: await ETag(room.Id));
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        (room.DisplayName, room.Capacity, room.Location).Should().Be(("Room 6 (big)", 20, "Floor 3"));
        var resource = (await Json(ok)).GetProperty("user").GetProperty("resource");
        resource.GetProperty("capacity").GetInt32().Should().Be(20);
        resource.GetProperty("location").GetString().Should().Be("Floor 3");

        // Contract 8.6: the capacity cannot be removed.
        foreach (var capacity in new object?[] { 0, 100_001, "ten", 2.5, null })
        {
            var bad = await b.SendAsync(HttpMethod.Patch, $"/api/users/{room.Id}", new { capacity }, ifMatch: await ETag(room.Id));
            (await Json(bad)).GetProperty("code").GetString().Should().Be("capacity_invalid", $"capacity {capacity}");
        }
        room.Capacity.Should().Be(20);

        // "" removes the place (contract 8.6); the phone is a user field (docs/11 M-149).
        var cleared = await b.SendAsync(HttpMethod.Patch, $"/api/users/{room.Id}", new { location = "", businessPhone = "+84 24 1234 5678" }, ifMatch: await ETag(room.Id));
        cleared.StatusCode.Should().Be(HttpStatusCode.OK, await cleared.Content.ReadAsStringAsync());
        (room.Location, room.BusinessPhone).Should().Be(((string?)null, "+84 24 1234 5678"));

        // Only rooms have a size: BlueID refuses it on a shared mailbox, and the name still changes.
        var sized = await b.SendAsync(HttpMethod.Patch, $"/api/users/{mailbox.Id}", new { capacity = 5 }, ifMatch: await ETag(mailbox.Id));
        sized.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(sized)).GetProperty("code").GetString().Should().Be("resource_capacity_invalid");
        (await b.SendAsync(HttpMethod.Patch, $"/api/users/{mailbox.Id}", new { displayName = "Sales team" }, ifMatch: await ETag(mailbox.Id))).StatusCode.Should().Be(HttpStatusCode.OK);
        mailbox.DisplayName.Should().Be("Sales team");
        (await fx.AuditCountAsync("user.update", room.Id)).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Roles_page_lists_catalog_holders_and_product_roles_from_BlueID()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var roles = await b.GetJsonAsync<JsonElement>("/api/roles");
        roles.GetProperty("myRoles").EnumerateArray().Select(x => x.GetString()).Should().Equal("GLOBAL_ADMIN");
        var global = roles.GetProperty("roles").EnumerateArray().Single(r => r.GetProperty("code").GetString() == "GLOBAL_ADMIN");
        global.GetProperty("privileged").GetBoolean().Should().BeTrue();
        global.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Contain("UsersWrite");
        global.GetProperty("displayName").GetString().Should().Be("BlueID GLOBAL_ADMIN", "names and descriptions come from GET /admin/v1/admin-roles (contract 1.23, B-10)");
        global.GetProperty("holders").GetProperty("value").EnumerateArray().Select(h => h.GetProperty("id").GetString()).Should().Contain(fx.GlobalAdmin.Id);
        roles.GetProperty("globalAdmins").GetProperty("value").EnumerateArray().Select(h => h.GetProperty("id").GetString()).Should().Contain(fx.GlobalAdmin.Id);
        roles.GetProperty("assign").GetProperty("available").GetBoolean().Should().BeTrue();
        roles.GetProperty("productRoles").GetProperty("value").EnumerateArray().Should().Contain(r => r.GetProperty("code").GetString() == "Admin" && r.GetProperty("product").GetString() == "MAIL");

        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.GetAsync("/api/roles")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
