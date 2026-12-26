using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Add-ins of the organisation at BlueOffice (docs/11 M-203, M-204; P-OFFICE-15, docs/05 5.6) and its active users by platform (P-OFFICE-16).</summary>
[Collection(OfficeCollection.Name)]
public sealed class Phase11AddinsTests(OfficeFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();
    private static async Task<string?> CodeAsync(HttpResponseMessage r) => (await Json(r)).GetProperty("code").GetString();

    internal static Dictionary<string, object?> Manifest(string id, string version = "1.0.0", string name = "Contract lookup") => new()
    {
        ["id"] = id, ["name"] = new { en = name, vi = "Tra cứu hợp đồng" }, ["description"] = new { en = "Puts a contract number in", vi = "Chèn số hợp đồng" }, ["publisher"] = "Acme IT", ["version"] = version,
        ["startUrl"] = "https://addins.acme.test/x.html", ["allowedOrigins"] = new[] { "https://addins.acme.test" }, ["permissions"] = new[] { "selection", "write-document" }, ["apps"] = new[] { "doc", "sheet" },
    };

    private static readonly object Everyone = new { mode = "AVAILABLE", scope = "EVERYONE" };

    private async Task<T> ExtendedAsync<T>(Func<Task<T>> work)
    {
        fx.Office.Extended = true;
        try { return await work(); }
        finally { fx.Office.Extended = false; }
    }

    [Fact]
    public async Task An_add_in_is_checked_deployed_assigned_updated_and_removed_with_one_audit_row_each()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        (await b.GetJsonAsync<JsonElement>("/api/me")).ToString().Should().Contain("settings.addins");
        (await b.GetJsonAsync<JsonElement>("/api/addins")).GetProperty("addins").GetProperty("state").GetString().Should().Be("Unsupported", "today's BlueOffice has no such address");

        await ExtendedAsync(async () =>
        {
            var id = "test.acme." + Unique("a");
            var address = $"https://addins.acme.test/{id}.json";
            fx.Office.Manifests[address] = JsonSerializer.Serialize(Manifest(id));
            var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("p") + "@acme.test", "Add-in Person");
            var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Sales"));

            var check = await b.SendAsync(HttpMethod.Post, "/api/addins/check", new { manifestUrl = address });
            check.StatusCode.Should().Be(HttpStatusCode.OK, await check.Content.ReadAsStringAsync());
            (await Json(check)).GetProperty("permissions").EnumerateArray().Select(p => p.GetProperty("label").GetString()).Should().Contain("Change the document");
            fx.Office.Addins.Should().NotContainKey(BlueAdminFixture.TenantA + "/" + id, "checking keeps nothing");
            (await fx.AuditCountAsync("addin.check", address)).Should().Be(1);

            var deployed = await b.SendAsync(HttpMethod.Post, "/api/addins",
                new { manifestUrl = address, trusted = true, assignment = new { mode = "DEPLOYED", scope = "SPECIFIC", users = new[] { person.Id }, groups = new[] { group.Id } } });
            deployed.StatusCode.Should().Be(HttpStatusCode.OK, await deployed.Content.ReadAsStringAsync());
            var addin = await Json(deployed);
            addin.GetProperty("assignment").GetProperty("users")[0].GetProperty("displayName").GetString().Should().Be("Add-in Person");
            (await fx.AuditCountAsync("addin.deploy", address)).Should().Be(1);
            (await fx.AuditRowsAsync("addin.deploy", address)).Should().Contain("DEPLOYED").And.Contain(group.Id);
            (await CodeAsync(await b.SendAsync(HttpMethod.Post, "/api/addins", new { manifestUrl = address, assignment = Everyone }))).Should().Be("addin_exists");

            var url = "/api/addins/" + id;
            var etag = addin.GetProperty("etag").GetString();
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { enabled = false }))).Should().Be("if_match_required");
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { manifest = Manifest("test.other") }, etag))).Should().Be("addin_id_mismatch");
            var newer = await Json(await b.SendAsync(HttpMethod.Post, url + "/check", new { manifest = Manifest(id, "1.1.0") }, etag));
            newer.GetProperty("version").GetString().Should().Be("1.1.0");
            (await b.GetJsonAsync<JsonElement>(url)).GetProperty("version").GetString().Should().Be("1.0.0", "checking a new version changes nothing");
            (await fx.AuditCountAsync("addin.check", id)).Should().Be(1);
            var updated = await Json(await b.SendAsync(HttpMethod.Patch, url, new { manifest = Manifest(id, "1.1.0"), enabled = false, assignment = Everyone }, etag));
            (updated.GetProperty("version").GetString(), updated.GetProperty("enabled").GetBoolean(), updated.GetProperty("source").GetString()).Should().Be(("1.1.0", false, "FILE"));
            updated.GetProperty("trusted").GetBoolean().Should().BeTrue("what is not sent stays");
            (await CodeAsync(await b.SendAsync(HttpMethod.Patch, url, new { enabled = true }, etag))).Should().Be("etag_mismatch");

            (await b.GetJsonAsync<JsonElement>("/api/addins?search=contract")).GetProperty("addins").GetProperty("value").EnumerateArray().Should().Contain(a => a.GetProperty("id").GetString() == id);
            (await b.SendAsync(HttpMethod.Delete, url)).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await fx.AuditRowsAsync("addin.remove", id)).Should().Contain("Contract lookup");
            (await b.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.NotFound);
            return true;
        });
    }

    [Fact]
    public async Task What_cannot_be_deployed_says_why()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        await ExtendedAsync(async () =>
        {
            Task<HttpResponseMessage> Check(object body) => b.SendAsync(HttpMethod.Post, "/api/addins/check", body);
            (await CodeAsync(await Check(new { }))).Should().Be("field_required");
            (await CodeAsync(await Check(new { manifestUrl = "http://addins.acme.test/a.json" }))).Should().Be("manifest_url_invalid");
            (await CodeAsync(await Check(new { manifestUrl = "https://nobody.test/a.json", manifest = new { } }))).Should().Be("addin_one_source");
            (await CodeAsync(await Check(new { manifestUrl = "https://nobody.test/a.json" }))).Should().Be("manifest_unreachable");
            (await CodeAsync(await Check(new { manifest = "text" }))).Should().Be("manifest_invalid");
            (await CodeAsync(await Check(new { manifest = new { id = new string('x', 66_000) } }))).Should().Be("manifest_too_large");
            var broken = Manifest("test.broken");
            broken.Remove("publisher");
            var refused = await Json(await Check(new { manifest = broken }));
            (refused.GetProperty("code").GetString(), refused.GetProperty("field").GetString()).Should().Be(("manifest_invalid", "publisher"));

            Task<HttpResponseMessage> Deploy(object assignment) => b.SendAsync(HttpMethod.Post, "/api/addins", new { manifest = Manifest("test.who"), assignment });
            (await CodeAsync(await Deploy(new { mode = "DEPLOYED", scope = "SPECIFIC" }))).Should().Be("addin_nobody_assigned");
            (await CodeAsync(await Deploy(new { mode = "ALWAYS", scope = "EVERYONE" }))).Should().Be("field_invalid");
            (await CodeAsync(await Deploy(new { mode = "DEPLOYED", scope = "SPECIFIC", users = Enumerable.Range(0, 501).Select(i => "u" + i) }))).Should().Be("addin_too_many_assigned");
            var stranger = await Json(await Deploy(new { mode = "DEPLOYED", scope = "SPECIFIC", users = new[] { fx.OtherTenantAdmin.Id } }));
            stranger.GetProperty("field").GetString().Should().Be("assignment.users");

            fx.Office.AddinsOff = true;
            try
            {
                var off = (await b.GetJsonAsync<JsonElement>("/api/addins")).GetProperty("addins");
                (off.GetProperty("state").GetString(), off.GetProperty("code").GetString()).Should().Be(("Rejected", "addins_disabled"));
            }
            finally { fx.Office.AddinsOff = false; }
            return true;
        });
    }

    [Fact]
    public async Task Only_those_who_run_BlueOffice_manage_its_add_ins()
    {
        var office = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("oa") + "@acme.test", "Office Admin", "OFFICE_ADMIN");
        var mail = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("ma") + "@acme.test", "Mail Admin", "MAIL_ADMIN");
        await ExtendedAsync(async () =>
        {
            using var o = await fx.SignInAsync(office);
            (await o.GetJsonAsync<JsonElement>("/api/addins")).GetProperty("addins").GetProperty("state").GetString().Should().Be("Ok");
            using var m = await fx.SignInAsync(mail);
            (await m.GetAsync("/api/addins")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await m.SendAsync(HttpMethod.Delete, "/api/addins/test.x")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            (await m.GetJsonAsync<JsonElement>("/api/me")).ToString().Should().NotContain("settings.addins");
            return true;
        });
    }

    [Fact]
    public async Task Active_users_by_platform_appear_with_the_columns_of_the_product()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        const string url = "/api/reports/OFFICE/activeUsers?period=D7";
        (await b.GetJsonAsync<JsonElement>(url)).ToString().Should().NotContain("activeUsersWeb");
        await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA, "OFFICE");
        await ExtendedAsync(async () =>
        {
            (await b.GetJsonAsync<JsonElement>(url)).ToString().Should().Contain("\"activeUsersWeb\":9").And.Contain("\"activeUsersDesktop\":null");
            return true;
        });
        await fx.ForgetAnswersAsync(BlueAdminFixture.TenantA, "OFFICE");
    }
}
