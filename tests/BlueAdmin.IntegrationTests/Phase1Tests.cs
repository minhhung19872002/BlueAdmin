using System.Net;
using System.Text.Json;
using BlueAdmin.Infrastructure.Audit;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase1Tests(BlueAdminFixture fx)
{
    [Fact]
    public async Task Anonymous_api_call_is_401_with_stable_code()
    {
        using var b = fx.Anonymous();
        var r = await b.GetAsync("/api/me");
        r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await r.Content.ReadAsStringAsync()).Should().Contain("unauthenticated");
    }

    [Fact]
    public async Task Sign_in_uses_pkce_resource_and_private_key_jwt()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var authorize = fx.BlueId.AuthorizeRequests.Last();
        authorize.Should().Contain("code_challenge_method=S256").And.Contain("resource=").And.Contain("offline_access");
        b.LastCallback!.Headers.Location!.ToString().Should().Be("/users");
        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("sub").GetString().Should().Be(fx.GlobalAdmin.Id);
        me.GetProperty("tenantId").GetString().Should().Be(BlueAdminFixture.TenantA);
        me.GetProperty("roles").EnumerateArray().Select(x => x.GetString()).Should().Contain("GLOBAL_ADMIN");
    }

    [Fact]
    public async Task Navigation_is_pruned_by_role_on_the_server()
    {
        using var global = await fx.SignInAsync(fx.GlobalAdmin);
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        using var plain = await fx.SignInAsync(fx.PlainUser);
        using var op = await fx.SignInAsync(fx.Operator);

        static List<string> Keys(JsonElement me) => me.GetProperty("navigation").EnumerateArray().Select(x => x.GetProperty("key").GetString()!).ToList();

        var g = Keys(await global.GetJsonAsync<JsonElement>("/api/me"));
        g.Should().Contain(["home", "users", "billing", "settings", "reports"]).And.NotContain("operator");

        var bl = Keys(await billing.GetJsonAsync<JsonElement>("/api/me"));
        bl.Should().Contain("billing").And.NotContain("users").And.NotContain("roles");

        var p = await plain.GetJsonAsync<JsonElement>("/api/me");
        Keys(p).Should().BeEmpty();
        p.GetProperty("isTenantAdmin").GetBoolean().Should().BeFalse();

        Keys(await op.GetJsonAsync<JsonElement>("/api/me")).Should().Contain("operator").And.NotContain("users");
    }

    [Fact]
    public async Task Permission_is_checked_on_the_server_not_only_hidden()
    {
        using var billing = await fx.SignInAsync(fx.BillingAdmin);
        var r = await billing.GetAsync("/api/audit/actions");
        r.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await r.Content.ReadAsStringAsync()).Should().Contain("forbidden");
    }

    [Fact]
    public async Task Writes_need_the_csrf_header()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var body = new { homeLayout = Array.Empty<object>(), pinnedNav = new[] { "users" }, simplifiedView = true, locale = "vi", timeZone = "Asia/Ho_Chi_Minh" };
        var without = await b.SendAsync(HttpMethod.Put, "/api/me/prefs", body, csrf: false);
        without.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await without.Content.ReadAsStringAsync()).Should().Contain("csrf_failed");

        var with = await b.SendAsync(HttpMethod.Put, "/api/me/prefs", body);
        with.StatusCode.Should().Be(HttpStatusCode.OK, await with.Content.ReadAsStringAsync());
        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("locale").GetString().Should().Be("vi");
        me.GetProperty("prefs").GetProperty("simplifiedView").GetBoolean().Should().BeTrue();
        me.GetProperty("prefs").GetProperty("pinnedNav").EnumerateArray().Select(x => x.GetString()).Should().Equal("users");
    }

    [Fact]
    public async Task Invalid_prefs_are_rejected_with_field()
    {
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        var r = await b.SendAsync(HttpMethod.Put, "/api/me/prefs", new { homeLayout = Array.Empty<object>(), pinnedNav = Array.Empty<string>(), simplifiedView = false, locale = "xx", timeZone = "UTC" });
        r.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await r.Content.ReadAsStringAsync()).Should().Contain("locale");
    }

    [Fact]
    public async Task Security_headers_are_present()
    {
        using var b = fx.Anonymous();
        var r = await b.GetAsync("/healthz");
        r.Headers.Should().ContainKey("Content-Security-Policy");
        r.Headers.Should().ContainKey("X-Content-Type-Options");
    }

    [Fact]
    public async Task Signout_ends_the_server_session()
    {
        using var b = await fx.SignInAsync(fx.UserAdmin);
        (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK);
        var r = await b.SendAsync(HttpMethod.Post, "/api/session/signout");
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        (await r.Content.ReadAsStringAsync()).Should().Contain("connect/logout");
        (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Admin_action_log_is_append_only_and_chained()
    {
        await using var scope = fx.App.Services.CreateAsyncScope();
        var scoped = scope.ServiceProvider.GetRequiredService<IAdminActionLog>();
        await scoped.AppendAsync(new Domain.Audit.AdminAction { TenantId = "tenant-chain", ActorSub = "s1", Action = "test.one", Result = Domain.Audit.ActionResult.Success }, default);
        await scoped.AppendAsync(new Domain.Audit.AdminAction { TenantId = "tenant-chain", ActorSub = "s1", Action = "test.two", Result = Domain.Audit.ActionResult.Success }, default);
        (await scoped.VerifyAsync("tenant-chain", default)).Should().BeNull();

        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        await using var update = new NpgsqlCommand("UPDATE audit.admin_actions SET action = 'x' WHERE tenant_id = 'tenant-chain'", conn);
        var act = () => update.ExecuteNonQueryAsync();
        await act.Should().ThrowAsync<PostgresException>().WithMessage("*append-only*");
        await using var delete = new NpgsqlCommand("DELETE FROM audit.admin_actions WHERE tenant_id = 'tenant-chain'", conn);
        await ((Func<Task>)(() => delete.ExecuteNonQueryAsync())).Should().ThrowAsync<PostgresException>();
    }

    [Fact]
    public async Task Audit_verify_endpoint_reports_intact_chain()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var r = await b.GetJsonAsync<JsonElement>("/api/audit/verify");
        r.GetProperty("intact").GetBoolean().Should().BeTrue();
    }
}
