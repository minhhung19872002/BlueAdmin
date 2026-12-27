using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

[Collection(BlueAdminCollection.Name)]
public sealed class Phase5ProductsTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + Guid.NewGuid().ToString("N")[..8];

    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [Fact]
    public async Task Release_preferences_are_BlueIDs_and_take_groups_only_with_the_selected_track()
    {
        // docs/11 M-239, BlueID contract 1.83 (B-60).
        const string path = "/api/settings/security/blueid/release-track";
        var tid = BlueAdminFixture.TenantA;
        var group = fx.BlueId.Data.AddGroup(tid, "Early " + Guid.NewGuid().ToString("N")[..6]);
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            async Task<JsonElement> Track() => (await b.GetJsonAsync<JsonElement>("/api/settings/profile")).GetProperty("releaseTrack").GetProperty("value");
            (await Track()).GetProperty("track").GetString().Should().Be("STANDARD");
            (await b.SendAsync(HttpMethod.Put, path, new { values = new { track = "TARGETED_SELECTED", groupIds = Array.Empty<string>() } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, path, new { values = new { track = "TARGETED_SELECTED", groupIds = new[] { group.Id } } })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Track()).GetProperty("groupIds").EnumerateArray().Select(g => g.GetString()).Should().Equal(group.Id);
            (await b.SendAsync(HttpMethod.Put, path, new { values = new { track = "TARGETED_ALL", groupIds = Array.Empty<string>() } })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await Track()).GetProperty("track").GetString().Should().Be("TARGETED_ALL");
            (await fx.AuditCountAsync("policy.release-track.update", "release-track")).Should().BeGreaterThan(0);
        }
        finally
        {
            fx.BlueId.Policies.TryRemove(tid + "/release-track", out _);
        }
    }

    [Fact]
    public async Task Product_card_is_read_and_edited_with_etag_and_a_broken_product_only_loses_its_card()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("card") + "@acme.test", "Card User");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var card = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/MAIL");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", card.ToString());
        card.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var doc = card.GetProperty("card").GetProperty("value");
        var etag = doc.GetProperty("etag").GetString();
        doc.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()).Should().Contain(["quotaGb", "forwardTo", "future"]);

        var noEtag = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { quotaGb = 80 } });
        noEtag.StatusCode.Should().Be((HttpStatusCode)428);

        var ok = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { quotaGb = 80 } }, etag);
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await Json(ok);
        updated.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("key").GetString() == "quotaGb").GetProperty("value").GetInt32().Should().Be(80);

        var stale = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { quotaGb = 90 } }, etag);
        stale.StatusCode.Should().Be(HttpStatusCode.PreconditionFailed);
        (await Json(stale)).GetProperty("code").GetString().Should().Be("etag_mismatch");

        var readOnly = await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { usedBytes = 1 } }, updated.GetProperty("etag").GetString());
        readOnly.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await Json(readOnly)).GetProperty("field").GetString().Should().Be("usedBytes");

        fx.Chat.Mode = FakeProductMode.Broken;
        fx.Drive.Mode = FakeProductMode.NotImplemented;
        try
        {
            var chat = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/CHAT");
            chat.GetProperty("card").GetProperty("state").GetString().Should().Be("Unavailable");
            var drive = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/DRIVE");
            drive.GetProperty("card").GetProperty("state").GetString().Should().Be("Unsupported");
            drive.GetProperty("card").GetProperty("adminUrl").GetString().Should().EndWith("/admin");
        }
        finally
        {
            fx.Chat.Mode = FakeProductMode.Normal;
            fx.Drive.Mode = FakeProductMode.Normal;
        }

        // A read refused with 429 and a short Retry-After waits once and asks again.
        fx.Chat.Mode = FakeProductMode.RateLimitedOnce;
        try
        {
            var calls = fx.Chat.Calls;
            var limited = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/CHAT");
            limited.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok");
            fx.Chat.Calls.Should().BeGreaterThanOrEqualTo(calls + 2);
        }
        finally
        {
            fx.Chat.Mode = FakeProductMode.Normal;
        }

        var audit = await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=product.card.update");
        audit.GetProperty("items").EnumerateArray().Should().Contain(a => a.GetProperty("target").GetString() == u.Id);
    }

    [Fact]
    public async Task Sensitive_card_field_needs_a_recent_sign_in()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("hold") + "@acme.test", "Hold User");
        fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
        HttpResponseMessage r;
        string? etag;
        try
        {
            using var old = await fx.SignInAsync(fx.GlobalAdmin);
            etag = (await old.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/MAIL")).GetProperty("card").GetProperty("value").GetProperty("etag").GetString();
            r = await old.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { litigationHold = true } }, etag);
            r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await Json(r)).GetProperty("code").GetString().Should().Be("reauth_required");
            (await old.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { quotaGb = 70 } }, etag)).StatusCode.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
        using var fresh = await fx.SignInAsync(fx.GlobalAdmin);
        etag = (await fresh.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/MAIL")).GetProperty("card").GetProperty("value").GetProperty("etag").GetString();
        (await fresh.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { litigationHold = true } }, etag)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Helpdesk_is_refused_by_the_product_and_cannot_edit_or_offboard()
    {
        var u = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("hd") + "@acme.test", "HD User");
        using var b = await fx.SignInAsync(fx.HelpdeskAdmin);
        var card = await b.GetJsonAsync<JsonElement>($"/api/users/{u.Id}/cards/MAIL");
        // The product decides who reads its card (contract 2.3): helpdesk is not a mail admin.
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Forbidden");
        card.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await b.SendAsync(HttpMethod.Patch, $"/api/users/{u.Id}/cards/MAIL", new { values = new { quotaGb = 60 } }, "\"x\"")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await b.GetAsync($"/api/users/{u.Id}/offboarding")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task A_request_the_browser_drops_mid_refresh_does_not_end_the_session()
    {
        // The browser leaves a page while BlueAdmin refreshes a product token: BlueID has already rotated the refresh token, so the
        // new one must still be kept, or the next refresh reuses the old one and BlueID revokes the whole chain (contract 4).
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("drop") + "@acme.test", "Dropped Call");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.BlueId.ProductTokenDelay = TimeSpan.FromSeconds(1);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            var dropped = async () => await b.Client.GetAsync($"/api/users/{person.Id}/cards/MAIL", cts.Token);
            await dropped.Should().ThrowAsync<OperationCanceledException>();
            await Task.Delay(TimeSpan.FromSeconds(1.5));
        }
        finally
        {
            fx.BlueId.ProductTokenDelay = TimeSpan.Zero;
        }
        var card = await b.GetJsonAsync<JsonElement>($"/api/users/{person.Id}/cards/CHAT");
        card.GetProperty("card").GetProperty("state").GetString().Should().Be("Ok", card.GetRawText());
        (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_write_the_browser_drops_is_still_audited()
    {
        // BlueID has made the change when the browser leaves: the write still gets its audit row (spec 8).
        var person = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("gone") + "@acme.test", "Left Early");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        await b.GetAsync("/api/me");
        fx.BlueId.UserActionDelay = TimeSpan.FromSeconds(1);
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
            using var message = new HttpRequestMessage(HttpMethod.Post, $"/api/users/{person.Id}/block");
            message.Headers.Add("X-BA-CSRF", b.Csrf);
            var dropped = async () => await b.Client.SendAsync(message, cts.Token);
            await dropped.Should().ThrowAsync<OperationCanceledException>();
            await Task.Delay(TimeSpan.FromSeconds(1.5));
        }
        finally
        {
            fx.BlueId.UserActionDelay = TimeSpan.Zero;
        }
        person.AccountEnabled.Should().BeFalse();
        (await fx.AuditCountAsync("user.signin.block", person.Id)).Should().Be(1);
    }

    [Fact]
    public async Task A_skipped_product_step_keeps_the_products_own_sentence()
    {
        // BlueChat answers SKIPPED with its own code (admin_center.off.no_teams) and sentence: the operation shows the sentence.
        var leaver = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("empty") + "@acme.test", "Nothing Here");
        fx.Mail.NothingToWipe.Add(leaver.Id);
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var input = new { directory = Array.Empty<string>(), products = new[] { new { product = "MAIL", steps = new[] { new { id = "wipeData", parameters = new Dictionary<string, object>() } } } } };
        var run = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding", input);
        run.StatusCode.Should().Be(HttpStatusCode.Accepted, await run.Content.ReadAsStringAsync());
        var opId = (await Json(run)).GetProperty("id").GetString();
        JsonElement op = default;
        for (var i = 0; i < 100; i++)
        {
            op = await b.GetJsonAsync<JsonElement>($"/api/operations/{opId}");
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
            await Task.Delay(100);
        }
        var item = op.GetProperty("items").EnumerateArray().Single();
        item.GetProperty("state").GetString().Should().Be("Skipped");
        item.GetProperty("code").GetString().Should().EndWith(".off.nothingToWipe");
        item.GetProperty("message").GetString().Should().Be("Nothing to wipe");
    }

    [Fact]
    public async Task Offboarding_previews_then_runs_product_and_directory_steps_in_background()
    {
        var leaver = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("leaver") + "@acme.test", "Leaver");
        leaver.Licenses.Add("mail.standard");
        var g = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Team"));
        g.Members.Add(("user", leaver.Id));
        var manager = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("boss") + "@acme.test", "Boss");
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        var plan = await b.GetJsonAsync<JsonElement>($"/api/users/{leaver.Id}/offboarding");
        var dir = plan.GetProperty("directory").EnumerateArray().ToDictionary(d => d.GetProperty("id").GetString()!);
        dir["removeGroups"].GetProperty("count").GetInt32().Should().Be(1);
        dir["removeLicenses"].GetProperty("count").GetInt32().Should().Be(1);
        dir["blockSignIn"].GetProperty("capability").GetProperty("available").GetBoolean().Should().BeTrue("POST /admin/v1/users/{id}/disable (contract 1.23)");
        plan.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL")
            .GetProperty("steps").GetProperty("value").EnumerateArray().Select(s => s.GetProperty("id").GetString()).Should().Equal("keepData", "wipeData");

        var input = new
        {
            directory = new[] { "removeGroups", "removeLicenses", "revokeSessions", "blockSignIn" },
            products = new object[]
            {
                new { product = "MAIL", steps = new[] { new { id = "keepData", parameters = new Dictionary<string, object> { ["grantTo"] = manager.Id } } } },
                new { product = "CHAT", steps = new[] { new { id = "keepData", parameters = new Dictionary<string, object>() } } },
            },
        };
        var preview = await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", input));
        var pv = preview.EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x.GetProperty("status").GetString());
        pv["MAIL:keepData"].Should().Be("WOULD_SUCCEED");
        pv["CHAT:keepData"].Should().Be("WOULD_FAIL");
        pv["ID:blockSignIn"].Should().Be("WOULD_SUCCEED");
        pv["ID:revokeSessions"].Should().Be("WOULD_SUCCEED");
        fx.Mail.ExecutedSteps.Should().NotContain(x => x.Sub == leaver.Id);
        var toSelf = new { input.directory, products = new object[] { new { product = "MAIL", steps = new[] { new { id = "keepData", parameters = new Dictionary<string, object> { ["grantTo"] = leaver.Id } } } } } };
        var refused = (await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", toSelf))).EnumerateArray().Single(x => x.GetProperty("key").GetString() == "MAIL:keepData");
        refused.GetProperty("status").GetString().Should().Be("WOULD_FAIL");
        refused.GetProperty("code").GetString().Should().Be("validation_failed");
        refused.GetProperty("field").GetString().Should().Be("keepData.grantTo");
        var refusedRun = await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding", toSelf with { directory = Array.Empty<string>() }));
        JsonElement refusedOp = default;
        for (var i = 0; i < 100; i++)
        {
            refusedOp = await b.GetJsonAsync<JsonElement>($"/api/operations/{refusedRun.GetProperty("id").GetString()}");
            if (refusedOp.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
            await Task.Delay(100);
        }
        var refusedItem = refusedOp.GetProperty("items").EnumerateArray().Single();
        refusedItem.GetProperty("code").GetString().Should().Be("validation_failed");
        refusedItem.GetProperty("field").GetString().Should().Be("keepData.grantTo");
        (await (await b.GetAsync($"/api/operations/{refusedRun.GetProperty("id").GetString()}/results.csv")).Content.ReadAsStringAsync())
            .Should().Contain("validation_failed,,,keepData.grantTo");
        g.Members.Should().Contain(("user", leaver.Id));

        // Product steps run while the user still holds the license and can sign in (removing the mail license locks the mailbox).
        var heldAtStep = new List<(bool Licensed, bool Enabled)>();
        fx.Mail.OnStepExecuted = (sub, _) => { if (sub == leaver.Id) heldAtStep.Add((leaver.Licenses.Contains("mail.standard"), leaver.AccountEnabled)); };
        var run = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding", input);
        run.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var opId = (await Json(run)).GetProperty("id").GetString();
        JsonElement op = default;
        for (var i = 0; i < 100; i++)
        {
            op = await b.GetJsonAsync<JsonElement>($"/api/operations/{opId}");
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
            await Task.Delay(100);
        }
        op.GetProperty("state").GetString().Should().Be("PartiallySucceeded");
        var items = op.GetProperty("items").EnumerateArray().ToDictionary(x => x.GetProperty("key").GetString()!, x => x);
        items["MAIL:keepData"].GetProperty("state").GetString().Should().Be("Succeeded");
        items["CHAT:keepData"].GetProperty("state").GetString().Should().Be("Failed");
        items["ID:removeGroups"].GetProperty("state").GetString().Should().Be("Succeeded");
        items["ID:removeLicenses"].GetProperty("state").GetString().Should().Be("Succeeded");
        items["ID:blockSignIn"].GetProperty("state").GetString().Should().Be("Succeeded");
        items["ID:revokeSessions"].GetProperty("state").GetString().Should().Be("Succeeded");
        (await fx.AuditCountAsync("user.sessions.revoke", leaver.Id)).Should().Be(1);
        leaver.AccountEnabled.Should().BeFalse();
        fx.Mail.ExecutedSteps.Should().ContainSingle(x => x.Sub == leaver.Id && x.Step == "keepData");
        fx.Mail.OnStepExecuted = null;
        heldAtStep.Should().Equal((true, true));
        g.Members.Should().NotContain(("user", leaver.Id));
        leaver.Licenses.Should().BeEmpty();

        var self = await b.SendAsync(HttpMethod.Post, $"/api/users/{fx.GlobalAdmin.Id}/offboarding/preview", input);
        (await Json(self)).GetProperty("code").GetString().Should().Be("cannot_offboard_self");
    }

    [Fact]
    public async Task Offboarding_converts_the_leaver_to_a_shared_mailbox_after_the_product_steps()
    {
        var leaver = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("shared") + "@acme.test", "Shared Leaver");
        leaver.Licenses.Add("mail.standard");
        var owner = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("owner") + "@acme.test", "Owner");
        var lead = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("lead") + "@acme.test", "Lead");
        fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, Unique("report") + "@acme.test", "Report").ManagerId = lead.Id;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);

        var plan = await b.GetJsonAsync<JsonElement>($"/api/users/{leaver.Id}/offboarding");
        var convert = plan.GetProperty("directory").EnumerateArray().Single(d => d.GetProperty("id").GetString() == "convertToShared");
        convert.GetProperty("defaultSelected").GetBoolean().Should().BeFalse();
        convert.GetProperty("destructive").GetBoolean().Should().BeTrue("BlueID 1.24: the conversion can't be undone");
        convert.GetProperty("conflicts").EnumerateArray().Select(c => c.GetString()).Should().BeEquivalentTo(["removeLicenses", "revokeSessions", "blockSignIn"]);

        var mail = new object[] { new { product = "MAIL", steps = new[] { new { id = "keepData", parameters = new Dictionary<string, object> { ["grantTo"] = owner.Id } } } } };
        var conflict = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", new { directory = new[] { "convertToShared", "removeLicenses" }, products = mail });
        (await Json(conflict)).GetProperty("code").GetString().Should().Be("step_conflict");
        var toSelf = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", new { directory = new[] { "convertToShared" }, products = mail, sharedMailboxOwner = leaver.Id });
        (await Json(toSelf)).GetProperty("code").GetString().Should().Be("owner_invalid");

        var leadPreview = await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{lead.Id}/offboarding/preview", new { directory = new[] { "convertToShared" } }));
        var leadItem = leadPreview.EnumerateArray().Single();
        leadItem.GetProperty("status").GetString().Should().Be("WOULD_FAIL");
        leadItem.GetProperty("code").GetString().Should().Be("user_has_direct_reports");

        var input = new { directory = new[] { "removeGroups", "convertToShared" }, products = mail, sharedMailboxOwner = owner.Id };
        var preview = await Json(await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding/preview", input));
        preview.EnumerateArray().Single(x => x.GetProperty("key").GetString() == "ID:convertToShared").GetProperty("status").GetString().Should().Be("WOULD_SUCCEED");
        leaver.AccountType.Should().Be("MEMBER");

        // The mailbox steps run while the license is still there; the conversion then ends it.
        var licensedAtStep = new List<bool>();
        fx.Mail.OnStepExecuted = (sub, _) => { if (sub == leaver.Id) licensedAtStep.Add(leaver.Licenses.Contains("mail.standard") && leaver.AccountType == "MEMBER"); };
        var run = await b.SendAsync(HttpMethod.Post, $"/api/users/{leaver.Id}/offboarding", input);
        run.StatusCode.Should().Be(HttpStatusCode.Accepted);
        var opId = (await Json(run)).GetProperty("id").GetString();
        JsonElement op = default;
        for (var i = 0; i < 100; i++)
        {
            op = await b.GetJsonAsync<JsonElement>($"/api/operations/{opId}");
            if (op.GetProperty("state").GetString() is not ("Queued" or "Running")) break;
            await Task.Delay(100);
        }
        fx.Mail.OnStepExecuted = null;
        op.GetProperty("state").GetString().Should().Be("Succeeded");
        licensedAtStep.Should().Equal(true);
        leaver.AccountType.Should().Be("RESOURCE");
        leaver.ResourceKind.Should().Be("SHARED_MAILBOX");
        leaver.ManagerId.Should().Be(owner.Id);
        leaver.Licenses.Should().BeEmpty();
        (await fx.AuditCountAsync("user.convertToShared", leaver.Id)).Should().Be(1);
    }

    [Fact]
    public async Task Service_settings_are_drawn_by_descriptor_and_written_with_etag()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var services = await b.GetJsonAsync<JsonElement>("/api/settings/services");
        services.EnumerateArray().Select(s => s.GetProperty("key").GetString()).Should().BeEquivalentTo(["MAIL", "CHAT", "DRIVE"]);
        var drive = await b.GetJsonAsync<JsonElement>("/api/settings/services/DRIVE");
        var etag = drive.GetProperty("settings").GetProperty("value").GetProperty("etag").GetString();
        var r = await b.SendAsync(HttpMethod.Patch, "/api/settings/services/DRIVE", new { values = new { quotaGb = 100 } }, etag);
        r.StatusCode.Should().Be(HttpStatusCode.OK);
        fx.Drive.Settings["quotaGb"].GetInt32().Should().Be(100);
        var bad = await b.SendAsync(HttpMethod.Patch, "/api/settings/services/DRIVE", new { values = new { quotaGb = 5000 } }, (await Json(r)).GetProperty("etag").GetString());
        bad.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.GetAsync("/api/settings/services/NOPE")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var security = await b.GetJsonAsync<JsonElement>("/api/settings/security");
        security.GetProperty("tokenPolicy").GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/tokens with admin.readwrite (contract 1.23)");
        security.GetProperty("tokenPolicy").GetProperty("value").GetProperty("defaultAccessTokenMinutes").GetInt32().Should().Be(15);
        security.GetProperty("passwordPolicy").GetProperty("value").GetProperty("minLength").GetInt32().Should().Be(12, "GET /admin/v1/policies/password (contract 1.23)");
        security.GetProperty("defaultMfa").GetProperty("value").GetProperty("required").GetBoolean().Should().BeFalse();
        var sspr = security.GetProperty("selfServiceReset");
        sspr.GetProperty("state").GetString().Should().Be("Ok", "GET /admin/v1/policies/self-service-reset (contract 1.25, B-20)");
        sspr.GetProperty("value").GetProperty("enabled").GetBoolean().Should().BeTrue("the default keeps the behaviour before 1.25");
        var mailSec = security.GetProperty("products").EnumerateArray().Single(p => p.GetProperty("product").GetString() == "MAIL");
        mailSec.GetProperty("settings").GetProperty("value").GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("key").GetString()).Should().Equal("externalSharing");
    }

    [Fact]
    public async Task A_refused_product_token_never_signs_the_admin_out()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.BlueId.ProductTokenRefusal = "invalid_grant";
        try
        {
            var drive = await b.GetJsonAsync<JsonElement>("/api/settings/services/DRIVE");
            drive.GetProperty("settings").GetProperty("state").GetString().Should().Be("Unavailable");
            drive.GetProperty("settings").GetProperty("code").GetString().Should().Be("product_token_refused");

            // A write: before, this answered 401 "unauthenticated" and the browser went to sign-in, where the same refusal waited.
            var r = await b.SendAsync(HttpMethod.Patch, "/api/settings/services/DRIVE", new { values = new { quotaGb = 100 } }, "\"x\"");
            var body = await r.Content.ReadAsStringAsync();
            r.StatusCode.Should().NotBe(HttpStatusCode.Unauthorized, body);
            r.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable, body);
        }
        finally
        {
            fx.BlueId.ProductTokenRefusal = null;
        }
        (await b.GetAsync("/api/me")).StatusCode.Should().Be(HttpStatusCode.OK, "the admin's session is untouched");
    }

    [Fact]
    public async Task A_product_token_for_another_audience_is_never_sent_to_the_product()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        fx.BlueId.ProductRefreshGivesDirectoryToken = true;
        var refused = fx.Chat.RefusedTokens;
        try
        {
            var chat = await b.GetJsonAsync<JsonElement>("/api/settings/services/CHAT");
            chat.GetProperty("settings").GetProperty("state").GetString().Should().Be("Unavailable");
            chat.GetProperty("settings").GetProperty("code").GetString().Should().Be("token_audience");
        }
        finally
        {
            fx.BlueId.ProductRefreshGivesDirectoryToken = false;
        }
        fx.Chat.RefusedTokens.Should().Be(refused, "BlueAdmin did not hand the directory token to the product");
        (await b.GetAsync("/api/users?top=1")).StatusCode.Should().Be(HttpStatusCode.OK, "the rotated refresh token was kept");
    }

    [Fact]
    public async Task Org_profile_tiles_and_report_privacy_are_saved_and_audited()
    {
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var profile = await b.GetJsonAsync<JsonElement>("/api/settings/profile");
        profile.GetProperty("tenant").GetProperty("value").GetProperty("name").GetString().Should().NotBeNullOrEmpty();
        profile.GetProperty("editTenant").GetProperty("available").GetBoolean().Should().BeTrue("PATCH /admin/v1/tenant (contract 1.23, B-03)");

        var bad = await b.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles = new[] { new { name = "Intranet", url = "http://intranet.acme.test" } } });
        (await Json(bad)).GetProperty("code").GetString().Should().Be("url_must_be_https");

        var ok = await b.SendAsync(HttpMethod.Put, "/api/settings/profile/prefs", new { tiles = new[] { new { name = "Intranet", url = "https://intranet.acme.test" } }, concealNames = false });
        ok.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = await Json(ok);
        saved.GetProperty("tiles")[0].GetProperty("name").GetString().Should().Be("Intranet");
        saved.GetProperty("concealNames").GetBoolean().Should().BeFalse();

        var audit = await b.GetJsonAsync<JsonElement>("/api/audit/actions?action=org.tiles.update");
        audit.GetProperty("items").GetArrayLength().Should().BeGreaterThan(0);

        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/settings/profile")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
    [Fact]
    public async Task BlueID_password_and_MFA_policies_change_only_the_fields_sent_after_a_recent_sign_in()
    {
        fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
        try
        {
            using var old = await fx.SignInAsync(fx.GlobalAdmin);
            var r = await old.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/password", new { values = new { maxAgeDays = 90 } });
            r.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await Json(r)).GetProperty("code").GetString().Should().Be("reauth_required");
        }
        finally
        {
            fx.BlueId.AuthAge = TimeSpan.Zero;
        }
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        var ok = await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/password", new { values = new { maxAgeDays = 90, history = 5 } });
        ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
        var policy = fx.BlueId.Policies[BlueAdminFixture.TenantA + "/password"];
        policy["maxAgeDays"]!.GetValue<int>().Should().Be(90);
        policy["minLength"]!.GetValue<int>().Should().Be(12, "fields not sent keep BlueID's value");

        var weak = await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/password", new { values = new { minLength = 4 } });
        weak.StatusCode.Should().Be(HttpStatusCode.BadRequest, "BlueID refuses and its reason comes through");
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/password", new { values = new { secret = 1 } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/lockout", new { values = new { x = 1 } })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/mfa", new { values = new { required = true } })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.Policies[BlueAdminFixture.TenantA + "/mfa"]["required"]!.GetValue<bool>().Should().BeTrue();
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/tokens", new { values = new { accessTokenMinutes = 30 } })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.TokenPolicies[BlueAdminFixture.TenantA].Access.Should().Be(30);

        // Guest invitations (contract 1.26, A-064): who may invite and which domains.
        (await b.GetJsonAsync<JsonElement>("/api/settings/security")).GetProperty("guestInvitations").GetProperty("value").GetProperty("whoMayInvite").GetString().Should().Be("ADMINS");
        var noDomains = await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/guest-invitations", new { values = new { domainMode = "ALLOW", domains = Array.Empty<string>() } });
        (await Json(noDomains)).GetProperty("field").GetString().Should().Be("domains");
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/guest-invitations", new { values = new { whoMayInvite = "MEMBERS", domainMode = "ALLOW", domains = new[] { "partner.example" } } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.Policies[BlueAdminFixture.TenantA + "/guest-invitations"]["whoMayInvite"]!.GetValue<string>().Should().Be("MEMBERS");
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/guest-invitations", new { values = new { ownersMayInvite = true } })).StatusCode.Should().Be(HttpStatusCode.OK);
        fx.BlueId.Policies[BlueAdminFixture.TenantA + "/guest-invitations"]["ownersMayInvite"]!.GetValue<bool>().Should().BeTrue();
        (await fx.AuditCountAsync("policy.guest-invitations.update", "guest-invitations")).Should().BeGreaterThan(0);
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/guest-invitations", new { values = new { whoMayInvite = "ADMINS", ownersMayInvite = false, domainMode = "ALL", domains = Array.Empty<string>() } }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Self-service password reset (contract 1.25, B-20): BlueID checks the values; only the members of chosen groups.
        var noGroups = await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/self-service-reset", new { values = new { appliesTo = "GROUPS", groupIds = Array.Empty<string>() } });
        (await Json(noGroups)).GetProperty("code").GetString().Should().Be("policy_value_invalid");
        var team = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Reset"));
        var groupsOnly = await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/self-service-reset",
            new { values = new { appliesTo = "GROUPS", groupIds = new[] { team.Id }, emailMethods = new[] { "PRIMARY_EMAIL" }, secondFactor = "REQUIRED" } });
        groupsOnly.StatusCode.Should().Be(HttpStatusCode.OK, await groupsOnly.Content.ReadAsStringAsync());
        var reset = fx.BlueId.Policies[BlueAdminFixture.TenantA + "/self-service-reset"];
        reset["groupIds"]!.AsArray().Select(g => g!.GetValue<string>()).Should().Equal(team.Id);
        reset["enabled"]!.GetValue<bool>().Should().BeTrue("fields not sent keep BlueID's value");
        (await fx.AuditCountAsync("policy.self-service-reset.update", "self-service-reset")).Should().BeGreaterThan(0);
        (await b.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/self-service-reset",
            new { values = new { appliesTo = "ALL", groupIds = Array.Empty<string>(), emailMethods = new[] { "ALTERNATE_EMAIL", "PRIMARY_EMAIL" }, secondFactor = "IF_REGISTERED" } })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await fx.AuditCountAsync("policy.password.update", "password")).Should().BeGreaterThan(0);
        (await fx.AuditCountAsync("policy.mfa.update", "mfa")).Should().BeGreaterThan(0);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.SendAsync(HttpMethod.Put, "/api/settings/security/blueid/mfa", new { values = new { required = false } })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/mfa", out _);
        fx.BlueId.Policies.TryRemove(BlueAdminFixture.TenantA + "/password", out _);
        fx.BlueId.TokenPolicies.TryRemove(BlueAdminFixture.TenantA, out _);
    }
    [Fact]
    public async Task Organization_name_address_contact_and_branding_are_changed_in_BlueID()
    {
        var tenant = fx.BlueId.Data.Tenants[BlueAdminFixture.TenantA];
        var name = tenant.Name;
        using var b = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            var profile = await b.GetJsonAsync<JsonElement>("/api/settings/profile");
            profile.GetProperty("settings").GetProperty("value").GetProperty("defaultTimeZone").GetString().Should().Be("Asia/Ho_Chi_Minh");

            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { defaultLocale = "fr" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { technicalContactEmail = "not-mail" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var ok = await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new
            {
                name = "Acme Renamed", defaultLocale = tenant.DefaultLocale,
                profile = new { city = " Hà Nội ", country = "vn", technicalContactName = "IT", technicalContactEmail = "it@acme.test" },
            });
            ok.StatusCode.Should().Be(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync());
            tenant.Name.Should().Be("Acme Renamed");
            tenant.Profile["city"]!.GetValue<string>().Should().Be("Hà Nội");
            tenant.Profile["country"]!.GetValue<string>().Should().Be("VN");
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { phone = "+84 24 0000 0000", city = "" } })).StatusCode.Should().Be(HttpStatusCode.OK);
            tenant.Profile["technicalContactEmail"]!.GetValue<string>().Should().Be("it@acme.test", "fields not sent keep their value");
            tenant.Profile["city"].Should().BeNull("an empty field is cleared");
            (await Json(ok)).GetProperty("settings").GetProperty("value").GetProperty("profile").GetProperty("technicalContactEmail").GetString().Should().Be("it@acme.test");

            // Help desk contact and data region (BlueID 1.30, B-25): not sent keeps it, all fields emptied clears it.
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { helpdesk = new { url = "http://help.acme.test" } } }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { helpdesk = new { email = "nope" } } }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { helpdesk = new { title = "IT desk", email = "help@acme.test", url = "https://help.acme.test" } } }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            tenant.Profile["helpdesk"]!["email"]!.GetValue<string>().Should().Be("help@acme.test");
            var kept = await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { phone = "+84 24 1111 1111" } });
            var settings = (await Json(kept)).GetProperty("settings").GetProperty("value");
            settings.GetProperty("profile").GetProperty("helpdesk").GetProperty("title").GetString().Should().Be("IT desk");
            settings.GetProperty("dataRegion").GetString().Should().Be("VN");
            (await b.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { profile = new { helpdesk = new { title = "", email = "", url = "" } } }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            tenant.Profile["helpdesk"].Should().BeNull("emptying every field clears the help desk");

            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding", new { accentColor = "blue" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding", new { termsUrl = "http://acme.test/terms" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding", new { displayName = "Acme", accentColor = "#1A2B3C", termsUrl = "https://acme.test/terms" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            tenant.Branding["accentColor"]!.GetValue<string>().Should().Be("#1a2b3c");

            var png = Convert.ToBase64String([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0]);
            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding/logo", new { image = Convert.ToBase64String([1, 2, 3, 4, 5, 6, 7, 8, 9]) }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest, "a logo must be PNG");
            var logo = await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding/logo", new { image = png });
            logo.StatusCode.Should().Be(HttpStatusCode.OK);
            (await Json(logo)).GetProperty("brandingValue").GetProperty("value").GetProperty("hasLogo").GetBoolean().Should().BeTrue();
            (await b.SendAsync(HttpMethod.Delete, "/api/settings/profile/branding/logo")).StatusCode.Should().Be(HttpStatusCode.OK);
            tenant.Branding["hasLogo"]!.GetValue<bool>().Should().BeFalse();
            (await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding/logo-dark", new { image = Convert.ToBase64String([.. Convert.FromBase64String(png), .. new byte[256 * 1024]]) }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest, "BlueID takes a logo of at most 256 KB");
            var dark = await b.SendAsync(HttpMethod.Put, "/api/settings/profile/branding/logo-dark", new { image = png });
            (await Json(dark)).GetProperty("brandingValue").GetProperty("value").GetProperty("hasDarkLogo").GetBoolean().Should().BeTrue();
            (await b.SendAsync(HttpMethod.Delete, "/api/settings/profile/branding/logo-dark")).StatusCode.Should().Be(HttpStatusCode.OK);

            foreach (var (action, target) in new[] { ("org.profile.update", "profile"), ("org.branding.update", "branding"), ("org.branding.logo.set", "logo"), ("org.branding.logo.remove", "logo") })
                (await fx.AuditCountAsync(action, target)).Should().BeGreaterThan(0, action);
            using var reader = await fx.SignInAsync(fx.HelpdeskAdmin);
            (await reader.SendAsync(HttpMethod.Patch, "/api/settings/profile/organization", new { name = "x" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            tenant.Name = name;
            tenant.Profile = [];
        }
    }
}
