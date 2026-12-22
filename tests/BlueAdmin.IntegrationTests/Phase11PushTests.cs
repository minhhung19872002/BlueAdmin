using System.Net;
using System.Text.Json;
using BlueAdmin.Application.Abstractions;
using BlueAdmin.Application.Features.Home;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using BlueID.AspNetCore;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>The bell's notifications on the admin's devices (docs/11 M-021).</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11PushTests(BlueAdminFixture fx)
{
    private const string Url = "/api/notifications/push";

    private async Task<int> SendDueAsync(DateTimeOffset? now = null)
    {
        using var scope = fx.App.Services.CreateScope();
        var sp = scope.ServiceProvider;
        return await PushNotifications.SendDueAsync(sp.GetRequiredService<IBlueAdminDb>(), sp.GetRequiredService<IPushSender>(), sp.GetRequiredService<ITextResources>(), now ?? DateTimeOffset.UtcNow, CancellationToken.None);
    }

    private async Task<int> RowsAsync(string endpoint)
    {
        using var scope = fx.App.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().PushSubscriptions.CountAsync(p => p.Endpoint == endpoint);
    }

    private static async Task<string> PublishAsync(AdminBrowser op, string title, string[]? audience = null)
    {
        var r = await op.SendAsync(HttpMethod.Post, "/api/operator/posts", new
        {
            title = new Dictionary<string, string> { ["en"] = title }, body = new Dictionary<string, string> { ["en"] = "Body" }, category = "StayInformed", audience,
        });
        r.IsSuccessStatusCode.Should().BeTrue(await r.Content.ReadAsStringAsync());
        return JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
    }

    [Fact]
    public async Task A_subscribed_device_gets_new_posts_and_finished_tasks_once_and_only_its_own()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var other = await fx.SignInAsync(fx.OtherTenantAdmin);
        using var op = await fx.SignInAsync(fx.Operator);
        using var mine = new FakePushBrowser();
        using var theirs = new FakePushBrowser();
        try
        {
            var state = await a.GetJsonAsync<JsonElement>(Url);
            state.GetProperty("publicKey").GetString().Should().HaveLength(87, "an uncompressed P-256 point");
            var on = await a.SendAsync(HttpMethod.Post, Url, mine.Subscription);
            on.StatusCode.Should().Be(HttpStatusCode.OK, await on.Content.ReadAsStringAsync());
            (await a.GetJsonAsync<JsonElement>(Url)).GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).Should().Contain(mine.Endpoint);
            (await other.SendAsync(HttpMethod.Post, Url, theirs.Subscription)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await other.GetJsonAsync<JsonElement>(Url)).GetProperty("endpoints").EnumerateArray().Select(e => e.GetString()).Should().Equal(theirs.Endpoint);
            (await fx.AuditCountAsync("notifications.push.enable", fx.GlobalAdmin.Id)).Should().BeGreaterThan(0);

            var post = await PublishAsync(op, "Push " + tag, [BlueAdminFixture.TenantA]);
            var bulk = await a.SendAsync(HttpMethod.Post, "/api/users/bulk", new { action = "assignLicense", sku = "chat.standard", userIds = new[] { "missing-" + tag } });
            var id = JsonDocument.Parse(await bulk.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetString()!;
            for (var i = 0; i < 100 && (await a.GetJsonAsync<JsonElement>("/api/operations/" + id)).GetProperty("state").GetString() is "Queued" or "Running"; i++) await Task.Delay(100);

            await SendDueAsync();
            await SendDueAsync();
            var got = mine.Received(fx.PushService);
            var message = got.Should().ContainSingle(m => m.GetProperty("tag").GetString() == "post-" + post).Subject;
            message.GetProperty("title").GetString().Should().Be("Message center");
            message.GetProperty("body").GetString().Should().Be("Push " + tag);
            message.GetProperty("url").GetString().Should().Be("/messages/" + post);
            var task = got.Should().ContainSingle(m => m.GetProperty("tag").GetString() == "op-" + id).Subject;
            task.GetProperty("title").GetString().Should().Be("Assign a license");
            task.GetProperty("body").GetString().Should().Contain("1 failed");
            theirs.Received(fx.PushService).Should().NotContain(m => m.GetProperty("tag").GetString() == "post-" + post || m.GetProperty("tag").GetString() == "op-" + id);
            var sent = fx.PushService.Deliveries.First(d => d.Endpoint == mine.Endpoint);
            sent.Encoding.Should().Be("aes128gcm");
            sent.Authorization.Should().StartWith("vapid t=").And.EndWith("k=" + state.GetProperty("publicKey").GetString());

            // Many posts at once are one message; one already read is not sent.
            var read = await PublishAsync(op, "Read " + tag, [BlueAdminFixture.TenantA]);
            (await a.GetAsync("/api/messages/" + read)).StatusCode.Should().Be(HttpStatusCode.OK);
            for (var i = 0; i < 4; i++) await PublishAsync(op, $"Many {tag} {i}", [BlueAdminFixture.TenantA]);
            await SendDueAsync();
            mine.Received(fx.PushService).Last().GetProperty("body").GetString().Should().Be("4 new posts");

            // Off: nothing more, and another admin cannot turn it off.
            (await other.SendAsync(HttpMethod.Post, Url + "/remove", new { endpoint = mine.Endpoint })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await RowsAsync(mine.Endpoint)).Should().Be(1);
            (await a.SendAsync(HttpMethod.Post, Url + "/remove", new { endpoint = mine.Endpoint })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await RowsAsync(mine.Endpoint)).Should().Be(0);
            (await fx.AuditCountAsync("notifications.push.disable", fx.GlobalAdmin.Id)).Should().BeGreaterThan(0);
        }
        finally
        {
            await a.SendAsync(HttpMethod.Post, Url + "/remove", new { endpoint = mine.Endpoint });
            await other.SendAsync(HttpMethod.Post, Url + "/remove", new { endpoint = theirs.Endpoint });
        }
    }

    [Fact]
    public async Task Subscriptions_end_when_the_browser_is_gone_the_admin_stays_away_or_BlueID_ends_the_sessions()
    {
        using var op = await fx.SignInAsync(fx.Operator);
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "push" + Guid.NewGuid().ToString("N")[..6] + "@acme.test", "Push Admin", "GLOBAL_ADMIN");
        using var a = await fx.SignInAsync(person);
        using var gone = new FakePushBrowser();
        using var away = new FakePushBrowser();
        using var disabled = new FakePushBrowser();
        (await a.SendAsync(HttpMethod.Post, Url, gone.Subscription)).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.PushService.Gone[gone.Endpoint] = true;
        await PublishAsync(op, "Gone", [BlueAdminFixture.TenantA]);
        await SendDueAsync();
        (await RowsAsync(gone.Endpoint)).Should().Be(0, "the push service answered 410");

        (await a.SendAsync(HttpMethod.Post, Url, away.Subscription)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = fx.App.Services.CreateScope())
        {
            var past = DateTimeOffset.UtcNow.AddDays(-31);
            await scope.ServiceProvider.GetRequiredService<BlueAdminDbContext>().PushSubscriptions.Where(p => p.Endpoint == away.Endpoint)
                .ExecuteUpdateAsync(s => s.SetProperty(p => p.LastSeenAt, past));
        }
        await SendDueAsync();
        (await RowsAsync(away.Endpoint)).Should().Be(0);

        (await a.SendAsync(HttpMethod.Post, Url, disabled.Subscription)).StatusCode.Should().Be(HttpStatusCode.OK);
        await RaiseAsync("user.disabled", person.Id);
        (await RowsAsync(disabled.Endpoint)).Should().Be(0);
    }

    [Fact]
    public async Task Only_real_push_services_with_valid_keys_are_accepted()
    {
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        using var browser = new FakePushBrowser();
        var valid = JsonSerializer.SerializeToElement(browser.Subscription);
        var p256dh = valid.GetProperty("p256dh").GetString();
        var auth = valid.GetProperty("auth").GetString();
        var internalUrl = await a.SendAsync(HttpMethod.Post, Url, new { endpoint = "https://postgres/x", p256dh, auth });
        internalUrl.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await internalUrl.Content.ReadAsStringAsync()).Should().Contain("push_endpoint_invalid");
        var badKey = await a.SendAsync(HttpMethod.Post, Url, new { endpoint = browser.Endpoint, p256dh = "AAAA", auth });
        badKey.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badKey.Content.ReadAsStringAsync()).Should().Contain("push_keys_invalid");
        using var user = await fx.SignInAsync(fx.PlainUser);
        (await user.GetAsync(Url)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    private async Task RaiseAsync(string type, string sub)
    {
        using var scope = fx.App.Services.CreateScope();
        var e = new BlueIdEvent(Guid.NewGuid().ToString("N"), type, 1, "user", sub, BlueAdminFixture.TenantA, 1, DateTimeOffset.UtcNow, null, JsonSerializer.SerializeToElement(new { }));
        foreach (var handler in scope.ServiceProvider.GetServices<IBlueIdEventHandler>()) await handler.HandleAsync(e, CancellationToken.None);
    }
}
