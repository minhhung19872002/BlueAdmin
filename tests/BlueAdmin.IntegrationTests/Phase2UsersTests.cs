using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Npgsql;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase2UsersTests(BlueAdminFixture fx)
{
    private static string Unique(string prefix) => prefix + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync();
        return text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
    }

    private async Task<JsonElement> WaitOperationAsync(AdminBrowser b, string id)
    {
        for (var i = 0; i < 100; i++)
        {
            var op = await b.GetJsonAsync<JsonElement>("/api/operations/" + id);
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) return op;
            await Task.Delay(100);
        }
        throw new TimeoutException("operation did not finish");
    }

    [Fact]
    public async Task List_shows_licenses_and_sign_in_state_with_cursor_paging_and_count()
    {
        var tag = Unique("Paging");
        for (var i = 0; i < 5; i++) fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, $"{tag.ToLowerInvariant()}{i}@acme.test", $"{tag} {i}").Licenses.Add("mail.standard");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var first = await b.GetJsonAsync<JsonElement>($"/api/users?search={tag}&top=2&count=true");
        first.GetProperty("users").GetProperty("state").GetString().Should().Be("Ok");
        first.GetProperty("count").GetInt64().Should().Be(5);
        var rows = first.GetProperty("users").GetProperty("value");
        rows.GetArrayLength().Should().Be(2);
        rows[0].GetProperty("licenses")[0].GetString().Should().Be("mail.standard");
        rows[0].GetProperty("accountEnabled").GetBoolean().Should().BeTrue();

        var seen = rows.EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        var cursor = first.GetProperty("nextCursor").GetString();
        while (cursor is not null)
        {
            var page = await b.GetJsonAsync<JsonElement>($"/api/users?search={tag}&top=2&cursor={Uri.EscapeDataString(cursor)}");
            seen.AddRange(page.GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()));
            cursor = page.GetProperty("nextCursor").ValueKind == JsonValueKind.Null ? null : page.GetProperty("nextCursor").GetString();
        }
        seen.Should().HaveCount(5).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public async Task Views_filter_at_BlueID_and_unavailable_views_say_which_request()
    {
        var room = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("room") + "@acme.test", Unique("Room"));
        room.AccountType = "RESOURCE";
        room.ResourceKind = "ROOM";
        var blocked = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("blk") + "@acme.test", Unique("Blocked"));
        blocked.AccountEnabled = false;
        using var b = await fx.SignInAsync(fx.UserAdmin);

        var active = await b.GetJsonAsync<JsonElement>("/api/users?view=active&top=200");
        active.GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()).Should().NotContain(room.Id);
        var resources = await b.GetJsonAsync<JsonElement>("/api/users?view=resources&top=200");
        resources.GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()).Should().Contain(room.Id);
        // Shared mailboxes and rooms have their own pages (A-025, A-026), filtered by resourceKind at BlueID (contract 1.19).
        var shared = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("shared") + "@acme.test", Unique("Shared"));
        shared.AccountType = "RESOURCE";
        shared.ResourceKind = "SHARED_MAILBOX";
        var sharedIds = (await b.GetJsonAsync<JsonElement>("/api/users?view=sharedMailboxes&top=200")).GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        sharedIds.Should().Contain(shared.Id).And.NotContain(room.Id);
        var roomIds = (await b.GetJsonAsync<JsonElement>("/api/users?view=rooms&top=200")).GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        roomIds.Should().Contain(room.Id).And.NotContain(shared.Id);
        var blockedView = await b.GetJsonAsync<JsonElement>("/api/users?view=blocked&top=200");
        var blockedIds = blockedView.GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
        blockedIds.Should().Contain(blocked.Id).And.OnlyContain(id => !fx.BlueId.Data.Users[id].AccountEnabled);

        // Roles and licences are filtered by BlueID's /admin/v1/users (isAdmin, licensed — contract 1.23, B-03).
        async Task<List<string>> Ids(string view) => (await b.GetJsonAsync<JsonElement>($"/api/users?view={view}&top=200"))
            .GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
        (await Ids("admins")).Should().Contain(fx.GlobalAdmin.Id).And.OnlyContain(id => fx.BlueId.Data.Users[id].AdminRoles.Count > 0);
        var licensedUser = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("lic") + "@acme.test", "Licensed Person");
        licensedUser.Licenses.Add("mail.standard");
        var licensed = await Ids("licensed");
        licensed.Should().Contain(licensedUser.Id).And.OnlyContain(id => fx.BlueId.Data.Users[id].Licenses.Count > 0);
        (await Ids("unlicensed")).Should().NotContain(licensedUser.Id).And.Contain(blocked.Id);
        var csv = await (await b.GetAsync("/api/users/export?view=licensed")).Content.ReadAsStringAsync();
        csv.Should().Contain(licensedUser.Upn);
    }

    /// <summary>docs/11 M-154: "Export users" of a product.</summary>
    [Fact]
    public async Task Exports_the_people_who_hold_one_license()
    {
        var tag = Unique("sku");
        var mail = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "a@acme.test", "Mail " + tag);
        mail.Licenses.Add("mail.standard");
        var chat = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "b@acme.test", "Chat " + tag);
        chat.Licenses.Add("chat.standard");
        var elsewhere = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantB, tag + "c@globex.test", "Mail elsewhere " + tag);
        elsewhere.Licenses.Add("mail.standard");
        await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA);
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.GetAsync("/api/users/export?view=licensed&sku=mail.standard");
        r.Content.Headers.ContentDisposition!.FileName.Should().StartWith("users-mail.standard-");
        (await r.Content.ReadAsStringAsync()).Should().Contain(mail.Upn).And.NotContain(chat.Upn).And.NotContain(elsewhere.Upn);

        var unknown = await b.GetAsync("/api/users/export?view=licensed&sku=nothing.here");
        unknown.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unknown.Content.ReadAsStringAsync()).Should().Contain("license_sku_unknown");
    }

    [Fact]
    public async Task Domain_and_location_filters_narrow_the_list_and_the_export_at_BlueID()
    {
        var tag = Unique("Loc");
        var here = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "a@acme.test", tag + " Here");
        var abroad = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "b@acme.test", tag + " Abroad");
        abroad.UsageLocation = "SG";
        var otherDomain = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "c@other.test", tag + " Other");
        using var b = await fx.SignInAsync(fx.UserAdmin);

        async Task<List<string>> Ids(string query) => (await b.GetJsonAsync<JsonElement>($"/api/users?search={tag}&top=200&{query}"))
            .GetProperty("users").GetProperty("value").EnumerateArray().Select(r => r.GetProperty("id").GetString()!).ToList();
        (await Ids("domain=acme.test")).Should().BeEquivalentTo([here.Id, abroad.Id]);
        (await Ids("location=sg")).Should().BeEquivalentTo([abroad.Id]);
        (await Ids("domain=ACME.test&location=VN")).Should().BeEquivalentTo([here.Id]);
        (await Ids("domain=other.test")).Should().BeEquivalentTo([otherDomain.Id]);

        var csv = await (await b.GetAsync($"/api/users/export?search={tag}&location=SG&columns=userPrincipalName,usageLocation")).Content.ReadAsStringAsync();
        csv.Should().Contain(abroad.Upn + ",SG").And.NotContain(here.Upn);

        (await b.GetAsync("/api/users?domain=not a domain")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.GetAsync("/api/users?location=VNM")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Passwords_of_several_people_are_reset_at_once_and_shown_only_in_the_answer()
    {
        var tag = Unique("pw");
        var people = Enumerable.Range(0, 3).Select(i => fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, $"{tag}{i}@acme.test", $"{tag} {i}")).ToList();
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        var ids = people.Select(p => p.Id).Append(fx.HelpdeskAdmin.Id).Append("no-such-user").ToArray();
        var r = await b.SendAsync(HttpMethod.Post, "/api/users/reset-passwords", new { userIds = ids, mustChange = true });
        r.StatusCode.Should().Be(HttpStatusCode.OK, await r.Content.ReadAsStringAsync());
        r.Headers.CacheControl!.NoStore.Should().BeTrue();
        var items = (await Json(r)).EnumerateArray().ToDictionary(x => x.GetProperty("id").GetString()!);
        foreach (var p in people)
        {
            items[p.Id].GetProperty("password").GetString().Should().NotBeNullOrEmpty().And.Be(p.AdminSetPassword);
            items[p.Id].GetProperty("displayName").GetString().Should().Be(p.DisplayName);
            p.MustChangePassword.Should().BeTrue();
            (await fx.AuditRowsAsync("user.password.reset", p.Id)).Should().NotContain(p.AdminSetPassword!);
        }
        items[fx.HelpdeskAdmin.Id].GetProperty("code").GetString().Should().Be("cannot_act_on_self");
        items["no-such-user"].GetProperty("password").ValueKind.Should().Be(JsonValueKind.Null);
        items["no-such-user"].GetProperty("code").GetString().Should().NotBeNullOrEmpty();

        var tooMany = Enumerable.Range(0, 41).Select(i => "u" + i).ToArray();
        (await b.SendAsync(HttpMethod.Post, "/api/users/reset-passwords", new { userIds = tooMany })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.SendAsync(HttpMethod.Post, "/api/users/reset-passwords", new { userIds = ids })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task User_templates_are_saved_edited_and_deleted_with_audit()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var name = Unique("Sales ");
        var created = await b.SendAsync(HttpMethod.Post, "/api/users/templates", new
        {
            name, description = "New sales staff", domain = "ACME.test", licenses = new[] { "mail.standard", "mail.standard" },
            usageLocation = "vn", jobTitle = "Sales", department = "Sales", office = (string?)null,
        });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var t = await Json(created);
        var id = t.GetProperty("id").GetString()!;
        t.GetProperty("domain").GetString().Should().Be("acme.test");
        t.GetProperty("usageLocation").GetString().Should().Be("VN");
        t.GetProperty("licenses").EnumerateArray().Select(x => x.GetString()).Should().Equal("mail.standard");

        (await b.SendAsync(HttpMethod.Post, "/api/users/templates", new { name = name.ToUpperInvariant() })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await b.SendAsync(HttpMethod.Post, "/api/users/templates", new { name = Unique("x"), licenses = new[] { "nope.sku" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/users/templates", new { name = Unique("x"), usageLocation = "VNM" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/users/templates", new { name = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var updated = await b.SendAsync(HttpMethod.Put, $"/api/users/templates/{id}", new { name, jobTitle = "Account manager", licenses = Array.Empty<string>() });
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());
        var list = await b.GetJsonAsync<JsonElement>("/api/users/templates");
        var row = list.EnumerateArray().Single(x => x.GetProperty("id").GetString() == id);
        row.GetProperty("jobTitle").GetString().Should().Be("Account manager");
        row.GetProperty("domain").ValueKind.Should().Be(JsonValueKind.Null);

        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.GetAsync("/api/users/templates")).StatusCode.Should().Be(HttpStatusCode.OK);
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/users/templates/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/templates/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/templates/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await b.GetJsonAsync<JsonElement>("/api/users/templates")).EnumerateArray().Should().NotContain(x => x.GetProperty("id").GetString() == id);
        (await fx.AuditCountAsync("user.template.create", id)).Should().Be(1);
        (await fx.AuditCountAsync("user.template.update", id)).Should().Be(1);
        (await fx.AuditCountAsync("user.template.delete", id)).Should().Be(1);
    }

    [Fact]
    public async Task Add_user_with_license_end_to_end_and_products_provision()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var local = Unique("lan");
        var r = await b.SendAsync(HttpMethod.Post, "/api/users", new
        {
            userNameLocalPart = local, domain = "acme.test", displayName = "Nguyễn Thị Lan", givenName = "Lan", familyName = "Nguyễn",
            jobTitle = "Kế toán", department = "Tài chính", licenses = new[] { "mail.standard" },
            password = new { mode = "auto", forceChange = true },
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        var created = await Json(r);
        var id = created.GetProperty("user").GetProperty("id").GetString()!;
        var steps = created.GetProperty("steps").EnumerateArray().ToDictionary(s => s.GetProperty("step").GetString()!, s => s);
        steps["account"].GetProperty("state").GetString().Should().Be("Ok");
        steps["license:mail.standard"].GetProperty("state").GetString().Should().Be("Ok");
        // The first password goes through BlueID (contract 1.23 8.7): generated, shown once in this answer, changed at first sign-in.
        steps["password"].GetProperty("state").GetString().Should().Be("Ok");
        var generated = created.GetProperty("password").GetString();
        generated.Should().NotBeNullOrEmpty().And.Be(fx.BlueId.Data.Users[created.GetProperty("user").GetProperty("id").GetString()!].AdminSetPassword);
        fx.BlueId.Data.Users[created.GetProperty("user").GetProperty("id").GetString()!].MustChangePassword.Should().BeTrue();
        created.GetProperty("provisioningProducts").EnumerateArray().Select(x => x.GetString()).Should().Equal("MAIL");

        fx.BlueId.Data.Users[id].Licenses.Should().Contain("mail.standard");
        fx.BlueId.Data.Users[id].Department.Should().Be("Tài chính");

        // "Sent" is not "done": poll each product until provisioning is reported (lesson 4).
        JsonElement mail = default;
        for (var i = 0; i < 50; i++)
        {
            var states = await b.GetJsonAsync<JsonElement>($"/api/users/{id}/provisioning");
            mail = states.EnumerateArray().Single(x => x.GetProperty("product").GetString() == "MAIL");
            if (mail.GetProperty("state").GetProperty("value").GetProperty("state").GetString() == "PROVISIONED") break;
            await Task.Delay(100);
        }
        mail.GetProperty("state").GetProperty("value").GetProperty("state").GetString().Should().Be("PROVISIONED");

        var detail = await b.GetJsonAsync<JsonElement>($"/api/users/{id}");
        detail.GetProperty("licenses").GetProperty("value")[0].GetProperty("sku").GetString().Should().Be("mail.standard");
        detail.GetProperty("roles").GetProperty("value").GetArrayLength().Should().Be(0, "a new person holds no admin role (admin-role-assignments, contract 1.23)");
        detail.GetProperty("products").GetArrayLength().Should().Be(3);

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT action FROM audit.admin_actions WHERE actor_sub = @a AND (target = @upn OR target = @id) ORDER BY seq", conn);
        cmd.Parameters.AddWithValue("a", fx.GlobalAdmin.Id);
        cmd.Parameters.AddWithValue("upn", local + "@acme.test");
        cmd.Parameters.AddWithValue("id", id);
        var actions = new List<string>();
        await using (var reader = await cmd.ExecuteReaderAsync()) while (await reader.ReadAsync()) actions.Add(reader.GetString(0));
        actions.Should().Contain(["user.create", "license.assign"]);
    }

    [Fact]
    public async Task Add_user_refuses_unverified_domain_and_unknown_sku_before_calling_BlueID()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var bad = await b.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = Unique("x"), domain = "other.test", displayName = "X" });
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(bad)).GetProperty("code").GetString().Should().Be("domain_not_verified");
        var sku = await b.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = Unique("x"), domain = "acme.test", displayName = "X", licenses = new[] { "nope.sku" } });
        (await Json(sku)).GetProperty("code").GetString().Should().Be("license_sku_unknown");
        var name = await b.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = "bad name", domain = "acme.test", displayName = "X" });
        (await Json(name)).GetProperty("field").GetString().Should().Be("userNameLocalPart");
    }

    [Fact]
    public async Task Edit_uses_etag_and_reports_conflicts()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("edit") + "@acme.test", "Edit Me");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var detail = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}");
        var etag = detail.GetProperty("eTag").GetString()!;

        var missing = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { jobTitle = "A" });
        missing.StatusCode.Should().Be((HttpStatusCode)428);

        var ok = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { jobTitle = "Lead", department = "Ops" }, etag);
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        u.JobTitle.Should().Be("Lead");

        var stale = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { jobTitle = "Other" }, etag);
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        (await Json(stale)).GetProperty("code").GetString().Should().Be("etag_mismatch");

        var notEditable = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}", new { accountType = "GUEST" }, u.ETag);
        (await Json(notEditable)).GetProperty("field").GetString().Should().Be("accountType");
    }

    [Fact]
    public async Task Seat_limit_comes_back_as_stable_code()
    {
        fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats["drive.standard"] = fx.BlueId.Data.SeatsUsed(BlueAdminFixture.TenantA, "drive.standard");
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("seat") + "@acme.test", "Seat");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.SendAsync(HttpMethod.Post, $"/api/users/{u.Id}/licenses", new { sku = "drive.standard" });
        r.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await Json(r)).GetProperty("code").GetString().Should().Be("license_seats_in_use");
        fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats["drive.standard"] = 1000;
    }

    [Fact]
    public async Task Roles_are_enforced_on_the_server()
    {
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = "x", domain = "acme.test", displayName = "X" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        (await billing.GetAsync("/api/users")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await billing.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "delete", userIds = new[] { fx.PlainUser.Id } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Other_tenant_user_does_not_exist()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var r = await b.GetAsync($"/api/users/{fx.OtherTenantAdmin.Id}");
        r.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Bulk_license_runs_in_background_with_per_user_results_and_audit()
    {
        var users = Enumerable.Range(0, 3).Select(i => fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("bulk") + "@acme.test", "Bulk " + i)).ToList();
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "assignLicense", sku = "chat.standard", userIds = users.Select(u => u.Id).Append("missing-user").ToArray() });
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync());
        var op = await WaitOperationAsync(b, (await Json(r)).GetProperty("id").GetString()!);
        op.GetProperty("state").GetString().Should().Be("PartiallySucceeded");
        op.GetProperty("done").GetInt32().Should().Be(4);
        op.GetProperty("failed").GetInt32().Should().Be(1);
        users.Should().OnlyContain(u => u.Licenses.Contains("chat.standard"));
        var failed = op.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("state").GetString() == "Failed");
        failed.GetProperty("code").GetString().Should().Be("user_not_found");

        var csv = await (await b.GetAsync($"/api/operations/{op.GetProperty("id").GetString()}/results.csv")).Content.ReadAsStringAsync();
        csv.Should().Contain("user_not_found");

        // The bell of the top bar lists the admin's own background operations (A-005); another admin does not see them.
        var bell = await b.GetJsonAsync<JsonElement>("/api/notifications");
        bell.GetProperty("operations").EnumerateArray().Should().Contain(o => o.GetProperty("id").GetString() == op.GetProperty("id").GetString() && o.GetProperty("state").GetString() == "PartiallySucceeded");
        using (var other = await fx.SignInAsync(fx.GlobalAdmin))
            (await other.GetJsonAsync<JsonElement>("/api/notifications")).GetProperty("operations").EnumerateArray().Should().NotContain(o => o.GetProperty("id").GetString() == op.GetProperty("id").GetString());

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM audit.admin_actions WHERE actor_sub = @a AND action = 'license.assign' AND details->>'sku' = 'chat.standard'", conn);
        cmd.Parameters.AddWithValue("a", fx.UserAdmin.Id);
        ((long)(await cmd.ExecuteScalarAsync())!).Should().BeGreaterThanOrEqualTo(4);
    }

    [Fact]
    public async Task Admins_view_lists_the_holders_of_one_role()
    {
        // "Billing admins", "Global admins"… filters of Active users in the Microsoft 365 admin center (docs/11 M-054).
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var ids = (await b.GetJsonAsync<JsonElement>("/api/users?view=admins&role=BILLING_ADMIN")).GetProperty("users").GetProperty("value").EnumerateArray()
            .Select(r => r.GetProperty("id").GetString()).ToList();
        ids.Should().Contain(fx.BillingAdmin.Id).And.NotContain(fx.GlobalAdmin.Id).And.NotContain(fx.PlainUser.Id);
        (await b.GetJsonAsync<JsonElement>("/api/users?view=admins&role=GLOBAL_ADMIN")).GetProperty("users").GetProperty("value").EnumerateArray()
            .Select(r => r.GetProperty("id").GetString()).Should().Contain(fx.GlobalAdmin.Id).And.NotContain(fx.BillingAdmin.Id);
        (await b.GetAsync("/api/users?view=active&role=BILLING_ADMIN")).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a role filter belongs to the admins view");
        (await b.GetAsync("/api/users?view=admins&role=bad%20role")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        // The export holds the same people as the list on screen (BUG-019).
        (await b.Client.GetStringAsync("/api/users/export?view=admins&role=BILLING_ADMIN&columns=userPrincipalName")).Should()
            .Contain(fx.BillingAdmin.Upn).And.NotContain(fx.GlobalAdmin.Upn);
        (await b.GetAsync("/api/users/export?view=active&role=BILLING_ADMIN")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Bulk_replace_license_gives_the_new_one_before_taking_the_old_one()
    {
        // "Replace" of Manage product licenses in the Microsoft 365 admin center (docs/11 M-071).
        var users = Enumerable.Range(0, 2).Select(i => fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("swap") + "@acme.test", "Swap " + i)).ToList();
        users.ForEach(u => u.Licenses.Add("mail.standard"));
        users[1].Licenses.Add("chat.standard"); // already has the new one: only the old one goes
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "replaceLicense", sku = "mail.standard", fromSku = "mail.standard", userIds = users.Select(u => u.Id).ToArray() }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var r = await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "replaceLicense", sku = "chat.standard", fromSku = "mail.standard", userIds = users.Select(u => u.Id).Append("missing-user").ToArray() });
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync());
        var op = await WaitOperationAsync(b, (await Json(r)).GetProperty("id").GetString()!);
        op.GetProperty("kind").GetString().Should().Be("users.bulk.replaceLicense");
        op.GetProperty("failed").GetInt32().Should().Be(1, "the missing user fails and keeps nothing changed");
        users.Should().OnlyContain(u => u.Licenses.Contains("chat.standard") && !u.Licenses.Contains("mail.standard"));

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM audit.admin_actions WHERE actor_sub = @a AND action = 'license.remove' AND details->>'sku' = 'mail.standard' AND target = ANY(@ids)", conn);
        cmd.Parameters.AddWithValue("a", fx.UserAdmin.Id);
        cmd.Parameters.AddWithValue("ids", users.Select(u => u.Id).ToArray());
        ((long)(await cmd.ExecuteScalarAsync())!).Should().Be(2, "every removal is audited");
    }

    [Fact]
    public async Task Bulk_change_domain_keeps_user_names_and_moves_them_to_the_new_domain()
    {
        // "Change domains" for selected people in the Microsoft 365 admin center (docs/11 M-072).
        var newDomain = Unique("move") + ".test";
        fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Domains.Add((newDomain, false, ["email"]));
        await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA);
        var locals = Enumerable.Range(0, 2).Select(_ => Unique("dom")).ToList();
        var users = locals.Select(l => fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, l + "@acme.test", "Domain " + l)).ToList();
        var already = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("dom") + "@" + newDomain, "Already there");

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "changeDomain", domain = newDomain, userIds = new[] { users[0].Id } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "changeDomain", domain = "other.test", userIds = new[] { users[0].Id } })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "only a verified domain of the tenant");
        var r = await b.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "changeDomain", domain = newDomain.ToUpperInvariant(), userIds = users.Select(u => u.Id).Append(already.Id).ToArray() });
        r.StatusCode.Should().Be(HttpStatusCode.Accepted, await r.Content.ReadAsStringAsync());
        var op = await WaitOperationAsync(b, (await Json(r)).GetProperty("id").GetString()!);
        op.GetProperty("kind").GetString().Should().Be("users.bulk.changeDomain");
        op.GetProperty("failed").GetInt32().Should().Be(0);
        users.Select(u => u.Upn).Should().Equal(locals.Select(l => l + "@" + newDomain));
        users.Should().OnlyContain(u => u.Aliases.Contains(u.Upn.Split('@')[0] + "@acme.test"), "the old name keeps receiving mail");
        (await fx.AuditCountAsync("user.rename", users[0].Id)).Should().Be(1);
        (await fx.AuditCountAsync("user.rename", already.Id)).Should().Be(0, "someone already on the domain is left as they are");
    }

    [Fact]
    public async Task Office_sign_in_and_license_narrow_the_list_and_the_export()
    {
        // More conditions of a custom filter in the Microsoft 365 admin center (docs/11 M-055).
        var tag = Unique("flo");
        Fakes.FakeUser Add(string suffix, string sku, bool enabled, string office)
        {
            var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + suffix + "@acme.test", "Narrow " + tag + " " + suffix);
            u.Licenses.Add(sku);
            (u.AccountEnabled, u.Office) = (enabled, office);
            return u;
        }
        var a = Add("a", "mail.standard", true, "HN-" + tag);
        var c = Add("c", "drive.standard", false, "HN-" + tag);
        var d = Add("d", "mail.standard", false, "SG-" + tag);
        using var b = await fx.SignInAsync(fx.UserAdmin);
        async Task<List<string?>> IdsAsync(string query) =>
            (await b.GetJsonAsync<JsonElement>("/api/users?view=active&top=200&search=" + Uri.EscapeDataString("Narrow " + tag) + "&" + query)).GetProperty("users").GetProperty("value")
                .EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        (await IdsAsync("office=hn-" + tag)).Should().BeEquivalentTo([a.Id, c.Id]);
        (await IdsAsync("signIn=blocked")).Should().BeEquivalentTo([c.Id, d.Id]);
        (await IdsAsync("signIn=allowed")).Should().Equal(a.Id);
        (await IdsAsync("sku=mail.standard")).Should().BeEquivalentTo([a.Id, d.Id]);
        (await IdsAsync("sku=mail.standard&signIn=blocked")).Should().Equal(d.Id);
        (await b.GetAsync("/api/users?view=active&signIn=maybe")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.GetAsync("/api/users?view=active&sku=nope")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var csv = await (await b.GetAsync($"/api/users/export?view=active&columns=displayName&sku=mail.standard&signIn=blocked&office=SG-{tag}")).Content.ReadAsStringAsync();
        csv.Should().Contain(d.DisplayName).And.NotContain(a.DisplayName).And.NotContain(c.DisplayName);

        (await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name = tag + "x", view = "active", sku = "nope" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var saved = await Json(await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name = tag, view = "active", office = "HN-" + tag, signIn = "blocked", sku = "drive.standard" }));
        (saved.GetProperty("office").GetString(), saved.GetProperty("signIn").GetString(), saved.GetProperty("sku").GetString()).Should().Be(("HN-" + tag, "blocked", "drive.standard"));
        (await b.SendAsync(HttpMethod.Delete, "/api/users/filters/" + saved.GetProperty("id").GetString())).EnsureSuccessStatusCode();
        // The tests share a few seats: give these back.
        foreach (var u in new[] { a, c, d }) u.Licenses.Clear();
    }

    [Fact]
    public async Task Department_job_title_and_source_filter_the_list_and_filters_are_saved_for_the_organization()
    {
        // "Filter set > New filter" of Active users in the Microsoft 365 admin center (docs/11 M-055, M-056, M-057).
        var tag = Unique("flt");
        var sales = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "a@acme.test", "Filter A " + tag);
        sales.Department = "Sales " + tag;
        sales.JobTitle = "Rep";
        var synced = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "b@acme.test", "Filter B " + tag);
        synced.Department = "Sales " + tag;
        synced.JobTitle = "Lead";
        synced.Source = "SCIM";
        fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "c@acme.test", "Filter C " + tag).Department = "Ops " + tag;

        using var b = await fx.SignInAsync(fx.UserAdmin);
        async Task<List<string?>> IdsAsync(string query) =>
            (await b.GetJsonAsync<JsonElement>("/api/users?view=active&top=200&search=" + Uri.EscapeDataString("Filter ") + "&" + query)).GetProperty("users").GetProperty("value")
                .EnumerateArray().Select(r => r.GetProperty("id").GetString()).ToList();
        (await IdsAsync("department=" + Uri.EscapeDataString("sales " + tag))).Should().BeEquivalentTo([sales.Id, synced.Id], "department matches whatever the case");
        (await IdsAsync("department=" + Uri.EscapeDataString("Sales " + tag) + "&jobTitle=Lead")).Should().Equal(synced.Id);
        (await IdsAsync("department=" + Uri.EscapeDataString("Sales " + tag) + "&source=SCIM")).Should().Equal(synced.Id);
        (await b.GetAsync("/api/users?view=active&source=ldap")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var csv = await (await b.GetAsync("/api/users/export?view=active&columns=displayName&department=" + Uri.EscapeDataString("Ops " + tag))).Content.ReadAsStringAsync();
        csv.Should().Contain("Filter C " + tag).And.NotContain("Filter A " + tag);

        var name = "Sales " + tag;
        var created = await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name, view = "active", department = "Sales " + tag, source = "SCIM" });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var id = (await Json(created)).GetProperty("id").GetString()!;
        (await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name = name.ToUpperInvariant(), view = "active" })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name = tag + "x", view = "nope" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/users/filters", new { name = tag + "y", view = "active", role = "GLOBAL_ADMIN" })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a role belongs to the admins view");
        var updated = await b.SendAsync(HttpMethod.Put, $"/api/users/filters/{id}", new { name, view = "active", department = "Sales " + tag, jobTitle = "Rep" });
        updated.StatusCode.Should().Be(HttpStatusCode.OK, await updated.Content.ReadAsStringAsync());

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        var seen = (await helpdesk.GetJsonAsync<JsonElement>("/api/users/filters")).EnumerateArray().Single(f => f.GetProperty("id").GetString() == id);
        seen.GetProperty("jobTitle").GetString().Should().Be("Rep", "every admin of the organization sees the saved filter");
        seen.GetProperty("source").ValueKind.Should().Be(JsonValueKind.Null);
        (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/users/filters/{id}")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using (var other = await fx.SignInAsync(fx.OtherTenantAdmin))
        {
            (await other.GetJsonAsync<JsonElement>("/api/users/filters")).EnumerateArray().Should().NotContain(f => f.GetProperty("id").GetString() == id);
        }

        (await b.SendAsync(HttpMethod.Delete, $"/api/users/filters/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await fx.AuditCountAsync("user.filter.create", id)).Should().Be(1);
        (await fx.AuditCountAsync("user.filter.update", id)).Should().Be(1);
        (await fx.AuditCountAsync("user.filter.delete", id)).Should().Be(1);
    }

    [Fact]
    public async Task Csv_import_validates_rows_then_creates_in_background()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var template = await (await b.GetAsync("/api/users/import/template")).Content.ReadAsByteArrayAsync();
        template.Take(3).Should().Equal((byte)0xEF, (byte)0xBB, (byte)0xBF);
        System.Text.Encoding.UTF8.GetString(template, 3, template.Length - 3).Should().StartWith("userPrincipalName,displayName");

        var a = Unique("imp") + "@acme.test";
        var csv = "userPrincipalName,displayName,licenses,password\r\n" + a + ",Imported A,mail.standard, Spaced first pass\r\nbad@other.test,Bad,,\r\n" + a + ",Dup,,\r\nz@acme.test,,nope,   \r\n";
        var v = await Json(await b.SendAsync(HttpMethod.Post, "/api/users/import/validate", new { csv }));
        var issues = v.GetProperty("issues").EnumerateArray().Select(i => (i.GetProperty("row").GetInt32(), i.GetProperty("code").GetString())).ToList();
        issues.Should().Contain([(3, "domain_not_verified"), (4, "duplicate_in_file"), (5, "display_name_invalid"), (5, "license_sku_unknown"), (5, "password_invalid")]);

        var refused = await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows = v.GetProperty("rows") });
        (await Json(refused)).GetProperty("code").GetString().Should().Be("import_has_issues");

        // A seat of its own, whatever the tests before it used.
        var seats = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA].Seats;
        seats["mail.standard"] = Math.Max(seats["mail.standard"], fx.BlueId.Data.SeatsUsed(BlueAdminFixture.TenantA, "mail.standard") + 1);
        var fixedRows = v.GetProperty("rows").EnumerateArray().Take(1).ToArray();
        var started = await b.SendAsync(HttpMethod.Post, "/api/users/import", new { rows = fixedRows });
        started.StatusCode.Should().Be(HttpStatusCode.Accepted, await started.Content.ReadAsStringAsync());
        var op = await WaitOperationAsync(b, (await Json(started)).GetProperty("id").GetString()!);
        op.GetProperty("state").GetString().Should().Be("Succeeded", op.GetRawText());
        var created = fx.BlueId.Data.ByUpn(a);
        created.Licenses.Should().Contain("mail.standard");
        created.AdminSetPassword.Should().Be(" Spaced first pass", "the typed password is set as is through BlueID (B-15)");
        created.MustChangePassword.Should().BeTrue();
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM ops.operations o WHERE o::text LIKE '%Spaced first pass%'", conn);
        ((long)(await cmd.ExecuteScalarAsync())!).Should().Be(0, "BlueAdmin keeps no password");
    }

    [Fact]
    public async Task Export_is_csv_with_bom_and_neutralised_formulas()
    {
        var tag = Unique("Exp");
        fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag.ToLowerInvariant() + "@acme.test", tag + " Person").JobTitle = "=HYPERLINK(\"x\")";
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var r = await b.GetAsync($"/api/users/export?search={tag}&columns=displayName,jobTitle");
        r.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var bytes = await r.Content.ReadAsByteArrayAsync();
        bytes.Take(3).Should().Equal((byte)0xEF, (byte)0xBB, (byte)0xBF);
        var text = System.Text.Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        text.Should().StartWith("displayName,jobTitle\r\n");
        text.Should().Contain("\"'=HYPERLINK(\"\"x\"\")\"");
    }

    [Fact]
    public async Task Delete_is_soft_and_audited_and_self_delete_is_refused()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("del") + "@acme.test", "Delete Me");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{u.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        u.DeletedAt.Should().NotBeNull();
        (await b.GetAsync($"/api/users/{u.Id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var self = await b.SendAsync(HttpMethod.Delete, $"/api/users/{fx.UserAdmin.Id}");
        (await Json(self)).GetProperty("code").GetString().Should().Be("cannot_delete_self");
    }

    [Fact]
    public async Task Block_signs_the_person_out_through_BlueID_admin_api()
    {
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("blocked") + "@acme.test", "Blocked");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var caps = await b.GetJsonAsync<JsonElement>("/api/users/capabilities");
        caps.GetProperty("block").GetProperty("available").GetBoolean().Should().BeTrue("contract 1.23: /admin/v1 with admin.readwrite");
        var r = await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/block");
        r.IsSuccessStatusCode.Should().BeTrue(await r.Content.ReadAsStringAsync());
        person.AccountEnabled.Should().BeFalse();
        (await fx.AuditCountAsync("user.signin.block", person.Id)).Should().Be(1);

        // The person's own admin roles still decide (contract 8.7): a plain user gets BlueID's 403, not a silent success.
        using var plain = await fx.SignInAsync(fx.HelpdeskAdmin);
        var denied = await plain.SendAsync(HttpMethod.Post, $"/api/users/{fx.PlainUser.Id}/block");
        denied.IsSuccessStatusCode.Should().BeFalse();
        fx.PlainUser.AccountEnabled.Should().BeTrue();
    }

    [Fact]
    public async Task Unblock_sign_out_MFA_and_password_reset_go_through_BlueID_admin_api()
    {
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("helped") + "@acme.test", "Helped");
        person.AccountEnabled = false;
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        var caps = await b.GetJsonAsync<JsonElement>("/api/users/capabilities");
        foreach (var c in new[] { "resetPassword", "revokeSessions", "resetMfa" }) caps.GetProperty(c).GetProperty("available").GetBoolean().Should().BeTrue(c);
        caps.GetProperty("unblock").GetProperty("available").GetBoolean().Should().BeFalse("unblocking is users.write, not helpdesk");

        using var admin = await fx.SignInAsync(fx.UserAdmin);
        (await admin.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/unblock")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.AccountEnabled.Should().BeTrue();

        var revoked = await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/revoke-sessions");
        revoked.StatusCode.Should().Be(HttpStatusCode.OK, await revoked.Content.ReadAsStringAsync());
        (await Json(revoked)).GetProperty("sessions").GetInt32().Should().BeGreaterThanOrEqualTo(0);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/reset-mfa")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.MfaResets.Should().Be(1);

        // Generated: BlueID answers it once; BlueAdmin passes it on (no-store) and the audit row keeps only that it was generated.
        var reset = await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/reset-password", new { mustChange = true });
        reset.StatusCode.Should().Be(HttpStatusCode.OK, await reset.Content.ReadAsStringAsync());
        reset.Headers.CacheControl!.NoStore.Should().BeTrue();
        var generated = (await Json(reset)).GetProperty("password").GetString();
        generated.Should().NotBeNullOrEmpty().And.Be(person.AdminSetPassword);
        person.MustChangePassword.Should().BeTrue();
        var typed = "Typed-" + Guid.NewGuid().ToString("N");
        var own = await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/reset-password", new { password = typed, mustChange = false });
        (await Json(own)).GetProperty("password").ValueKind.Should().Be(JsonValueKind.Null, "a typed password is not echoed");
        person.AdminSetPassword.Should().Be(typed);
        var rows = await fx.AuditRowsAsync("user.password.reset", person.Id);
        rows.Should().Contain("\"generated\": \"true\"").And.NotContain(generated!).And.NotContain(typed);
        (await fx.AuditCountAsync("user.mfa.reset", person.Id)).Should().Be(1);
        (await fx.AuditCountAsync("user.signin.unblock", person.Id)).Should().Be(1);

        // Sensitive actions need a recent sign-in (spec 8).
        fx.BlueId.AuthAge = TimeSpan.FromHours(2);
        try
        {
            using var stale = await fx.SignInAsync(fx.HelpdeskAdmin);
            var refused = await stale.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/reset-password", new { mustChange = true });
            refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await Json(refused)).GetProperty("code").GetString().Should().Be("reauth_required");
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
        person.AdminSetPassword.Should().Be(typed);
    }

    [Fact]
    public async Task Deleted_users_are_listed_restored_and_deleted_for_good_through_BlueID()
    {
        var back = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("back") + "@acme.test", "Coming Back");
        var gone = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("gone") + "@acme.test", "Gone For Good");
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{back.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{gone.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var list = await b.GetJsonAsync<JsonElement>("/api/users/deleted");
        list.GetProperty("state").GetString().Should().Be("Ok");
        var rows = list.GetProperty("value").EnumerateArray().ToList();
        rows.Select(r => r.GetProperty("id").GetString()).Should().Contain([back.Id, gone.Id]);
        rows.Single(r => r.GetProperty("id").GetString() == back.Id).GetProperty("restoreUntil").ValueKind.Should().Be(JsonValueKind.String);

        var restored = await b.SendAsync(HttpMethod.Post, $"/api/users/{back.Id}/restore");
        restored.StatusCode.Should().Be(HttpStatusCode.OK, await restored.Content.ReadAsStringAsync());
        back.DeletedAt.Should().BeNull();
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{gone.Id}/permanent")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.Data.Users.Should().NotContainKey(gone.Id);
        (await fx.AuditCountAsync("user.restore", back.Id)).Should().Be(1);
        (await fx.AuditCountAsync("user.delete.permanent", gone.Id)).Should().Be(1);

        // Admin center "Export deleted users": one CSV row per deleted person, with the restore deadline.
        var exported = await (await b.GetAsync("/api/users/deleted/export")).Content.ReadAsStringAsync();
        exported.Should().StartWith("displayName,userPrincipalName,accountType,licenses,deletedAt,restoreUntil,id\r\n");
        var deletedNow = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("csv") + "@acme.test", "Deleted For Csv");
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{deletedNow.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        exported = await (await b.GetAsync("/api/users/deleted/export")).Content.ReadAsStringAsync();
        exported.Should().Contain(deletedNow.Upn).And.NotContain(back.Upn);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/users/deleted")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await helpdesk.GetAsync("/api/users/deleted/export")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    /// <summary>docs/11 M-101, M-102 (BlueID contract 1.43): restoring never meets a taken name, because the name stays reserved.</summary>
    [Fact]
    public async Task A_deleted_persons_name_stays_reserved_until_they_are_deleted_for_good()
    {
        var local = Unique("held");
        var held = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, local + "@acme.test", "Held Name");
        var late = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("late") + "@acme.test", "Too Late");
        late.DeletedAt = DateTimeOffset.UtcNow.AddDays(-31);
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{held.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var again = new { userNameLocalPart = local, domain = "acme.test", displayName = "Same Name" };

        var taken = await b.SendAsync(HttpMethod.Post, "/api/users", again);
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await taken.Content.ReadAsStringAsync()).Should().Contain("upn_taken");

        var closed = await b.SendAsync(HttpMethod.Post, $"/api/users/{late.Id}/restore");
        closed.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await closed.Content.ReadAsStringAsync()).Should().Contain("user_restore_window_passed");

        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{held.Id}/permanent")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await b.SendAsync(HttpMethod.Post, "/api/users", again)).StatusCode.Should().Be(HttpStatusCode.Created);
    }

    [Fact]
    public async Task One_broken_product_does_not_break_the_provisioning_view()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.Chat.Mode = FakeProductMode.Broken;
        fx.Drive.Mode = FakeProductMode.NotImplemented;
        try
        {
            var states = await b.GetJsonAsync<JsonElement>($"/api/users/{fx.PlainUser.Id}/provisioning");
            var byKey = states.EnumerateArray().ToDictionary(x => x.GetProperty("product").GetString()!, x => x.GetProperty("state"));
            byKey["MAIL"].GetProperty("state").GetString().Should().Be("Ok");
            byKey["CHAT"].GetProperty("state").GetString().Should().Be("Unavailable");
            byKey["DRIVE"].GetProperty("state").GetString().Should().Be("Unsupported");
            byKey["DRIVE"].GetProperty("adminUrl").GetString().Should().EndWith("/admin");
        }
        finally
        {
            fx.Chat.Mode = FakeProductMode.Normal;
            fx.Drive.Mode = FakeProductMode.Normal;
        }
    }
    [Fact]
    public async Task A_user_admin_gives_a_first_password_but_does_not_reset_one()
    {
        // BlueID contract 1.46: directory.users.security (passwords, MFA, sessions) is not part of USER_ADMIN.
        using var b = await fx.SignInAsync(fx.UserAdmin);
        var local = Unique("first");
        object Body(object password) => new { userNameLocalPart = local, domain = "acme.test", displayName = "First Password", password };
        var refused = await b.SendAsync(HttpMethod.Post, "/api/users", Body(new { mode = "manual", value = "short", forceChange = true }));
        (await Json(refused)).GetProperty("code").GetString().Should().Be("password_too_short");
        fx.BlueId.Data.Users.Values.Should().NotContain(u => u.Upn == local + "@acme.test", "a refused password leaves no account behind");

        var made = await b.SendAsync(HttpMethod.Post, "/api/users", Body(new { mode = "auto", forceChange = true }));
        made.StatusCode.Should().Be(HttpStatusCode.Created, await made.Content.ReadAsStringAsync());
        var person = fx.BlueId.Data.ByUpn(local + "@acme.test");
        var shown = (await Json(made)).GetProperty("password").GetString()!;
        shown.Should().Be(person.AdminSetPassword).And.MatchRegex("^([A-Za-z2-9]{4}-){4}[A-Za-z2-9]{4}$");
        person.MustChangePassword.Should().BeTrue();
        (await fx.AuditRowsAsync("user.create", person.Upn)).Should().NotContain(shown);

        var caps = await b.GetJsonAsync<JsonElement>("/api/users/capabilities");
        foreach (var c in new[] { "resetPassword", "revokeSessions", "resetMfa" }) caps.GetProperty(c).GetProperty("available").GetBoolean().Should().BeFalse(c);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/reset-password", new { mustChange = true })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var plan = await b.GetJsonAsync<JsonElement>($"/api/users/{person.Id}/offboarding");
        plan.GetProperty("directory").EnumerateArray().Where(x => !x.GetProperty("capability").GetProperty("available").GetBoolean()).Select(x => x.GetProperty("id").GetString())
            .Should().Equal("revokeSessions");
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/offboarding", new { directory = new[] { "revokeSessions" } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_typed_first_password_is_set_and_a_user_is_renamed_on_a_verified_domain()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var local = Unique("pw");
        (await b.SendAsync(HttpMethod.Post, "/api/users", new { userNameLocalPart = local, domain = "acme.test", displayName = "Typed", password = new { mode = "manual", forceChange = false } }))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a typed password must be given");
        var r = await b.SendAsync(HttpMethod.Post, "/api/users", new
        {
            userNameLocalPart = local, domain = "acme.test", displayName = "Typed Password", password = new { mode = "manual", value = "Correct-Horse-9", forceChange = false },
        });
        r.StatusCode.Should().Be(HttpStatusCode.Created, await r.Content.ReadAsStringAsync());
        var created = await Json(r);
        created.GetProperty("password").ValueKind.Should().Be(JsonValueKind.Null, "a typed password is never sent back");
        var id = created.GetProperty("user").GetProperty("id").GetString()!;
        fx.BlueId.Data.Users[id].AdminSetPassword.Should().Be("Correct-Horse-9");
        fx.BlueId.Data.Users[id].MustChangePassword.Should().BeFalse();

        (await b.SendAsync(HttpMethod.Post, $"/api/users/{id}/rename", new { userNameLocalPart = "x..y", domain = "acme.test" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{id}/rename", new { userNameLocalPart = local + "2", domain = "other.test" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var renamed = await b.SendAsync(HttpMethod.Post, $"/api/users/{id}/rename", new { userNameLocalPart = local + "2", domain = "ACME.test" });
        renamed.StatusCode.Should().Be(HttpStatusCode.OK, await renamed.Content.ReadAsStringAsync());
        (await Json(renamed)).GetProperty("userPrincipalName").GetString().Should().Be(local + "2@acme.test");
        fx.BlueId.Data.Users[id].Aliases.Should().Contain(local + "@acme.test");
        (await fx.AuditCountAsync("user.rename", id)).Should().Be(1);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, $"/api/users/{id}/rename", new { userNameLocalPart = local + "3", domain = "acme.test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
    [Fact]
    public async Task Extra_addresses_are_added_and_removed_for_people_and_shared_mailboxes()
    {
        // docs/11 M-079 and M-124: BlueID holds the aliases (contract 8.7).
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var tag = Unique("al");
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "@acme.test", "Alias Person");
        var shared = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, tag + "box@acme.test", "Alias Box");
        shared.AccountType = "RESOURCE";
        shared.ResourceKind = "SHARED_MAILBOX";
        foreach (var u in new[] { person, shared })
        {
            var alias = $"{u.Upn.Split('@')[0]}.sales@acme.test";
            (await b.SendAsync(HttpMethod.Post, $"/api/users/{u.Id}/aliases", new { userNameLocalPart = alias.Split('@')[0], domain = "ACME.test" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            var addresses = (await b.GetJsonAsync<JsonElement>("/api/users/" + u.Id)).GetProperty("user").GetProperty("addresses").EnumerateArray()
                .Select(a => a.GetProperty("type").GetString() + ":" + a.GetProperty("address").GetString());
            addresses.Should().Equal("PRIMARY:" + u.Upn, "ALIAS:" + alias);
            (await fx.AuditCountAsync("user.alias.add", u.Id)).Should().Be(1);
        }

        var taken = await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/aliases", new { userNameLocalPart = tag + "box", domain = "acme.test" });
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await taken.Content.ReadAsStringAsync()).Should().Contain("address_taken");
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/aliases", new { userNameLocalPart = "x", domain = "other.test" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/{person.Id}/aliases", new { userNameLocalPart = "x..y", domain = "acme.test" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var primary = await b.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/aliases/{Uri.EscapeDataString(person.Upn)}");
        primary.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await primary.Content.ReadAsStringAsync()).Should().Contain("primary_address_kept");
        using (var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin))
        {
            (await helpdesk.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/aliases/{tag}.sales%40acme.test")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/aliases/{tag}.sales%40acme.test")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        person.Aliases.Should().BeEmpty();
        (await fx.AuditCountAsync("user.alias.remove", person.Id)).Should().Be(1);
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{person.Id}/aliases/{tag}.sales%40acme.test")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }
    [Fact]
    public async Task Guests_are_invited_reviewed_and_removed_through_BlueID()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var email = Unique("partner") + "@partner.example";
        (await b.SendAsync(HttpMethod.Post, "/api/users/guests/invitations", new { email = "not mail", expiresInDays = 30 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/users/guests/invitations", new { email, expiresInDays = 0 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var invited = await b.SendAsync(HttpMethod.Post, "/api/users/guests/invitations", new { email, displayName = "Partner Person", expiresInDays = 30 });
        invited.StatusCode.Should().Be(HttpStatusCode.OK, await invited.Content.ReadAsStringAsync());
        var guest = await Json(invited);
        guest.GetProperty("invitationState").GetString().Should().Be("PENDING");
        var id = guest.GetProperty("id").GetString()!;
        (await b.SendAsync(HttpMethod.Post, "/api/users/guests/invitations", new { email, expiresInDays = 30 })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var list = await b.GetJsonAsync<JsonElement>("/api/users/guests");
        list.GetProperty("state").GetString().Should().Be("Ok");
        list.GetProperty("value").EnumerateArray().Select(g => g.GetProperty("id").GetString()).Should().Contain(id);

        (await b.SendAsync(HttpMethod.Post, $"/api/users/guests/{id}/review", new { expiresInDays = 400 })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/users/guests/{id}/review", new { expiresInDays = 90 })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.Data.Users[id].GuestExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddDays(90), TimeSpan.FromMinutes(1));
        (await b.SendAsync(HttpMethod.Delete, $"/api/users/{id}")).IsSuccessStatusCode.Should().BeTrue("removing a guest is deleting the user");

        (await fx.AuditCountAsync("guest.invite", email)).Should().Be(2, "the refused second invitation is recorded too");
        (await fx.AuditCountAsync("guest.review", id)).Should().Be(1);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Post, "/api/users/guests/invitations", new { email = "x" + email, expiresInDays = 30 })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
