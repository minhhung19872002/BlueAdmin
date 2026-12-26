using System.Net;
using System.Text.Json;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;

namespace BlueAdmin.IntegrationTests;

/// <summary>Integrated apps (inventory A-066): BlueID's enterprise apps, contract 4.5.</summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11IntegratedAppsTests(BlueAdminFixture fx)
{
    private static string Unique(string p) => p + " " + Guid.NewGuid().ToString("N")[..6];

    [Fact]
    public async Task An_app_admin_adds_a_SAML_app_assigns_it_and_requires_assignment_for_an_OIDC_app()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var appAdmin = fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "apps" + tag + "@acme.test", "Apps " + tag, "APP_ADMIN");
        var oidc = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "OIDC", Name = Unique("Portal"), ClientId = "portal-" + tag };
        fx.BlueId.EnterpriseApps[oidc.Id] = oidc;
        using var b = await fx.SignInAsync(appAdmin);

        var me = await b.GetJsonAsync<JsonElement>("/api/me");
        me.GetProperty("permissions").EnumerateArray().Select(p => p.GetString()).Should().Contain("AppsWrite");

        // Either the SP metadata or the entity ID and ACS; an http ACS is refused here before BlueID.
        (await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "No ACS", entityId = "urn:x" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "Plain", entityId = "urn:x", acsUrl = "http://x.example/acs" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var name = Unique("Payroll");
        var metadata = $"""<EntityDescriptor xmlns="urn:oasis:names:tc:SAML:2.0:metadata" entityID="https://payroll{tag}.example/sp"><SPSSODescriptor protocolSupportEnumeration="urn:oasis:names:tc:SAML:2.0:protocol"><AssertionConsumerService Binding="urn:oasis:names:tc:SAML:2.0:bindings:HTTP-POST" Location="https://payroll{tag}.example/acs" index="0"/></SPSSODescriptor></EntityDescriptor>""";
        var created = await b.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name, metadataXml = metadata, assignmentRequired = true, enabled = true });
        created.StatusCode.Should().Be(HttpStatusCode.OK, await created.Content.ReadAsStringAsync());
        var saml = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement;
        saml.GetProperty("entityId").GetString().Should().Be($"https://payroll{tag}.example/sp", "BlueID reads the entity ID from the metadata");
        var samlId = saml.GetProperty("id").GetString()!;
        (await fx.AuditCountAsync("app.saml.create", name)).Should().BeGreaterThan(0, "no id before BlueID makes it, and the entity ID may come from the metadata");

        var list = await b.GetJsonAsync<JsonElement>("/api/apps");
        list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
        var apps = list.GetProperty("apps").GetProperty("value");
        apps.GetProperty("idp").GetProperty("metadataUrl").GetString().Should().EndWith("/metadata");
        apps.GetProperty("saml").EnumerateArray().Select(x => x.GetProperty("name").GetString()).Should().Contain(name);
        apps.GetProperty("oidc").EnumerateArray().Select(x => x.GetProperty("clientId").GetString()).Should().Contain(oidc.ClientId);

        // Assign a user and a group; exactly one of them per assignment.
        var group = fx.BlueId.Data.AddGroup(BlueAdminFixture.TenantA, Unique("Payroll team"));
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { userId = appAdmin.Id, groupId = group.Id })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { userId = appAdmin.Id, name })).EnsureSuccessStatusCode();
        (await b.SendAsync(HttpMethod.Post, $"/api/apps/{samlId}/assignments", new { groupId = group.Id, name })).EnsureSuccessStatusCode();
        var assigned = (await b.GetJsonAsync<JsonElement>($"/api/apps/{samlId}/assignments")).GetProperty("value");
        assigned.GetArrayLength().Should().Be(2);
        assigned.EnumerateArray().Select(x => x.GetProperty("groupName").GetString()).Should().Contain(group.DisplayName);
        var userAssignment = assigned.EnumerateArray().Single(x => x.GetProperty("userId").GetString() == appAdmin.Id).GetProperty("id").GetString()!;
        (await b.SendAsync(HttpMethod.Delete, $"/api/apps/assignments/{userAssignment}?name={Uri.EscapeDataString(name)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.EnterpriseApps[samlId].Assignments.Should().HaveCount(1);
        (await fx.AuditCountAsync("app.assign", samlId)).Should().Be(2);

        (await b.SendAsync(HttpMethod.Put, $"/api/apps/oidc/{oidc.Id}/assignment-required", new { required = true, name = oidc.Name })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        oidc.AssignmentRequired.Should().BeTrue();

        (await b.SendAsync(HttpMethod.Delete, $"/api/apps/saml/{samlId}?name={Uri.EscapeDataString(name)}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        fx.BlueId.EnterpriseApps.Should().NotContainKey(samlId);
        fx.BlueId.EnterpriseApps.TryRemove(oidc.Id, out _);
    }

    [Fact]
    public async Task Edits_a_SAML_app_pushes_users_to_it_over_SCIM_and_rotates_the_IdP_certificate()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var app = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "SAML", Name = Unique("Wiki"), EntityId = "urn:wiki:" + tag, AcsUrl = "https://wiki.example/acs" };
        fx.BlueId.EnterpriseApps[app.Id] = app;
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/saml/{app.Id}", new { name = app.Name + " 2", entityId = app.EntityId, acsUrl = app.AcsUrl, sloUrl = "https://wiki.example/slo", assignmentRequired = false, enabled = true }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            app.Name.Should().EndWith(" 2");
            app.SloUrl.Should().Be("https://wiki.example/slo");
            // Left out keeps the single logout URL; empty removes it.
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/saml/{app.Id}", new { name = app.Name, entityId = app.EntityId, acsUrl = app.AcsUrl, assignmentRequired = false, enabled = true })).EnsureSuccessStatusCode();
            app.SloUrl.Should().Be("https://wiki.example/slo");
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/saml/{app.Id}", new { name = app.Name, entityId = app.EntityId, acsUrl = app.AcsUrl, sloUrl = "", assignmentRequired = false, enabled = true })).EnsureSuccessStatusCode();
            app.SloUrl.Should().BeNull();

            // SCIM push: https only; a new URL needs a token (BlueID's code passes through); the token is never read back.
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "http://wiki.example/scim", token = "t", enabled = true }))
                .StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var noToken = await a.SendAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "https://wiki.example/scim", enabled = true });
            noToken.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await noToken.Content.ReadAsStringAsync()).Should().Contain("outbound_token_required_for_new_url");
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "https://wiki.example/scim", token = "secret-" + tag, enabled = true, name = app.Name }))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            app.ProvisioningToken.Should().Be("secret-" + tag);
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{app.Id}/provisioning", new { targetUrl = "https://wiki.example/scim", enabled = false, name = app.Name }))
                .StatusCode.Should().Be(HttpStatusCode.NoContent);
            app.ProvisioningToken.Should().Be("secret-" + tag, "no token keeps the stored one");
            var list = await a.GetJsonAsync<JsonElement>("/api/apps");
            var row = list.GetProperty("apps").GetProperty("value").GetProperty("saml").EnumerateArray().Single(x => x.GetProperty("id").GetString() == app.Id);
            row.GetProperty("provisioning").GetProperty("enabled").GetBoolean().Should().BeFalse();
            row.ToString().Should().NotContain("secret-");
            (await fx.AuditCountAsync("app.provisioning.update", app.Id)).Should().Be(3, "the refused attempt is recorded too");
            (await a.SendAsync(HttpMethod.Delete, $"/api/apps/{app.Id}/provisioning?name=x")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            app.ProvisioningUrl.Should().BeNull();

            // Rotation is sensitive: a recent sign-in, then the new certificate is active and the old one stays listed.
            fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
            try
            {
                using var old = await fx.SignInAsync(fx.GlobalAdmin);
                (await old.SendAsync(HttpMethod.Post, "/api/apps/saml-certificate/rotate", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
            finally
            {
                fx.BlueId.AuthAge = TimeSpan.Zero;
            }
            var before = fx.BlueId.SamlCertificates.TryGetValue(BlueAdminFixture.TenantA, out var c0) ? c0.Count : 1;
            (await a.SendAsync(HttpMethod.Post, "/api/apps/saml-certificate/rotate", new { })).StatusCode.Should().Be(HttpStatusCode.NoContent);
            var certs = (await a.GetJsonAsync<JsonElement>("/api/apps")).GetProperty("apps").GetProperty("value").GetProperty("idp").GetProperty("certificates").EnumerateArray().ToList();
            certs.Should().HaveCount(before + 1);
            certs.Count(x => x.GetProperty("active").GetBoolean()).Should().Be(1);
            (await fx.AuditCountAsync("app.saml.certificate.rotate", "saml-idp")).Should().BeGreaterThan(0);
        }
        finally
        {
            fx.BlueId.EnterpriseApps.TryRemove(app.Id, out _);
        }
    }

    [Fact]
    public async Task Publishers_list_their_app_and_operators_review_it_before_others_see_it()
    {
        // B-30 (BlueID 1.35): a publisher lists its multi-tenant app; a platform operator approves or rejects it with a reason.
        var tag = Guid.NewGuid().ToString("N")[..6];
        var single = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "OIDC", Name = "Single " + tag, ClientId = "single-" + tag };
        var multi = new FakeEnterpriseApp { TenantId = BlueAdminFixture.TenantA, Kind = "OIDC", Name = "Shared " + tag, ClientId = "shared-" + tag, MultiTenant = true };
        fx.BlueId.EnterpriseApps[single.Id] = single;
        fx.BlueId.EnterpriseApps[multi.Id] = multi;
        try
        {
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            var listing = new { listed = true, description = "Shared tool", category = "IT", homepageUrl = "https://acme.test", privacyUrl = "https://acme.test/privacy", termsUrl = "https://acme.test/terms", name = multi.Name };
            (await a.GetJsonAsync<JsonElement>($"/api/apps/{multi.Id}/listing")).GetProperty("value").GetProperty("listed").GetBoolean().Should().BeFalse();
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing with { category = "GAMES" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing with { privacyUrl = "http://acme.test/privacy" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing with { homepageUrl = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing with { description = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var notMulti = await a.SendAsync(HttpMethod.Put, $"/api/apps/{single.Id}/listing", listing);
            notMulti.StatusCode.Should().Be((HttpStatusCode)422);
            (await notMulti.Content.ReadAsStringAsync()).Should().Contain("app_not_multitenant");

            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await fx.AuditCountAsync("app.listing.update", multi.Id)).Should().Be(1);
            (await a.GetJsonAsync<JsonElement>($"/api/apps/{multi.Id}/listing")).GetProperty("value").GetProperty("status").GetString().Should().Be("PENDING_REVIEW");
            (await a.SendAsync(HttpMethod.Get, "/api/operator/catalog-reviews")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

            using var op = await fx.SignInAsync(fx.Operator);
            (await op.SendAsync(HttpMethod.Get, "/api/operator/catalog-reviews?status=SOMETHING")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var pending = (await op.GetJsonAsync<JsonElement>("/api/operator/catalog-reviews")).GetProperty("value").EnumerateArray()
                .Single(x => x.GetProperty("applicationId").GetString() == multi.Id);
            pending.GetProperty("publisherDomain").GetString().Should().Be("acme.test");
            pending.GetProperty("redirectUris").GetArrayLength().Should().BeGreaterThan(0);
            pending.GetProperty("previous").ValueKind.Should().Be(JsonValueKind.Null);
            (await op.SendAsync(HttpMethod.Post, $"/api/operator/catalog-reviews/{multi.Id}/reject", new { reason = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var reject = await op.SendAsync(HttpMethod.Post, $"/api/operator/catalog-reviews/{multi.Id}/reject", new { reason = "Privacy page is empty", name = multi.Name });
            reject.StatusCode.Should().Be(HttpStatusCode.OK);
            var rejected = JsonDocument.Parse(await reject.Content.ReadAsStringAsync()).RootElement;
            rejected.GetProperty("status").GetString().Should().Be("REJECTED");
            (await fx.AuditCountAsync("app.catalogReview.reject", multi.Id)).Should().Be(1);
            var again = await op.SendAsync(HttpMethod.Post, $"/api/operator/catalog-reviews/{multi.Id}/approve", new { name = multi.Name });
            again.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await again.Content.ReadAsStringAsync()).Should().Contain("catalog_review_decided");
            var mine = (await a.GetJsonAsync<JsonElement>($"/api/apps/{multi.Id}/listing")).GetProperty("value");
            mine.GetProperty("reviewReason").GetString().Should().Be("Privacy page is empty");

            // Fixed and sent again: the operator approves it.
            (await a.SendAsync(HttpMethod.Put, $"/api/apps/{multi.Id}/listing", listing)).StatusCode.Should().Be(HttpStatusCode.OK);
            (await op.SendAsync(HttpMethod.Post, $"/api/operator/catalog-reviews/{multi.Id}/approve", new { name = multi.Name })).StatusCode.Should().Be(HttpStatusCode.OK);
            (await fx.AuditCountAsync("app.catalogReview.approve", multi.Id)).Should().Be(2, "the refused attempt is recorded too");
            (await a.GetJsonAsync<JsonElement>($"/api/apps/{multi.Id}/listing")).GetProperty("value").GetProperty("status").GetString().Should().Be("LISTED");
        }
        finally
        {
            fx.BlueId.EnterpriseApps.TryRemove(single.Id, out _);
            fx.BlueId.EnterpriseApps.TryRemove(multi.Id, out _);
        }
    }

    [Fact]
    public async Task Admins_browse_the_app_catalog_and_add_an_app_from_it()
    {
        // B-30 (BlueID 1.35): only apps a platform operator approved; adding reuses POST external; a blocked app cannot be added.
        var tid = BlueAdminFixture.TenantA;
        const string crm = "6f1c0000-0000-4000-8000-000000000001";
        fx.BlueId.PublisherApps["lookalike-crm"] = ("6f1c0000-0000-4000-8000-000000000003", "Partner CRM Plus", "Someone", true);
        fx.BlueId.Catalog["lookalike-crm"] = ("Also a CRM.", "SALES", null, false, ["openid"], []);
        fx.BlueId.PublisherApps["team-chat-bot"] = ("6f1c0000-0000-4000-8000-000000000004", "Standup bot", "Bots Ltd", true);
        fx.BlueId.Catalog["team-chat-bot"] = ("Daily standups in chat.", "COMMUNICATION", "bots.example", true, ["openid"], []);
        try
        {
            using (var billing = await fx.SignInAsync(fx.BillingAdmin))
            {
                (await billing.SendAsync(HttpMethod.Get, "/api/apps/catalog")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.SendAsync(HttpMethod.Get, "/api/apps/catalog?category=GAMES")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Get, "/api/apps/catalog?search=" + new string('x', 101))).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            var first = await a.GetJsonAsync<JsonElement>("/api/apps/catalog");
            first.GetProperty("canEdit").GetBoolean().Should().BeTrue();
            var page = first.GetProperty("apps").GetProperty("value");
            page.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("application").GetString()).Should().Equal("Partner CRM", "Partner CRM Plus");
            var cursor = page.GetProperty("nextCursor").GetString();
            var next = await a.GetJsonAsync<JsonElement>("/api/apps/catalog?cursor=" + cursor);
            next.GetProperty("apps").GetProperty("value").GetProperty("items").EnumerateArray().Single().GetProperty("application").GetString().Should().Be("Standup bot");

            var sales = (await a.GetJsonAsync<JsonElement>("/api/apps/catalog?category=SALES&search=plus")).GetProperty("apps").GetProperty("value").GetProperty("items");
            var lookalike = sales.EnumerateArray().Single();
            lookalike.GetProperty("verifiedPublisher").GetBoolean().Should().BeFalse();
            lookalike.GetProperty("publisherDomain").ValueKind.Should().Be(JsonValueKind.Null);

            (await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "partner-crm" })).StatusCode.Should().Be(HttpStatusCode.OK);
            var crmRow = (await a.GetJsonAsync<JsonElement>("/api/apps/catalog?search=Partner%20CRM")).GetProperty("apps").GetProperty("value").GetProperty("items")
                .EnumerateArray().Single(x => x.GetProperty("clientId").GetString() == "partner-crm");
            crmRow.GetProperty("added").GetBoolean().Should().BeTrue();
            crmRow.GetProperty("adminConsentScopes").EnumerateArray().Select(x => x.GetString()).Should().Equal("directory.read");

            fx.BlueId.BlockedApps.GetOrAdd(tid, _ => new())["6f1c0000-0000-4000-8000-000000000004"] = (DateTimeOffset.UtcNow, fx.GlobalAdmin.Id, null);
            var blocked = await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "team-chat-bot" });
            blocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await blocked.Content.ReadAsStringAsync()).Should().Contain("app_blocked");
        }
        finally
        {
            fx.BlueId.ExternalApps.GetOrAdd(tid, _ => new()).TryRemove(crm, out _);
            fx.BlueId.BlockedApps.TryRemove(tid, out _);
            fx.BlueId.Catalog.TryRemove("lookalike-crm", out _);
            fx.BlueId.Catalog.TryRemove("team-chat-bot", out _);
            fx.BlueId.PublisherApps.TryRemove("lookalike-crm", out _);
            fx.BlueId.PublisherApps.TryRemove("team-chat-bot", out _);
        }
    }

    [Fact]
    public async Task Admins_block_an_app_for_the_whole_organization_and_unblock_it()
    {
        // B-29 (BlueID 1.34): nobody signs in to a blocked app; consents and assignments stay for when it is unblocked.
        var tid = BlueAdminFixture.TenantA;
        const string crm = "6f1c0000-0000-4000-8000-000000000001";
        // Other tests block and unblock the same app.
        var (blocks, unblocks) = (await fx.AuditCountAsync("app.block", crm), await fx.AuditCountAsync("app.unblock", crm));
        try
        {
            using (var billing = await fx.SignInAsync(fx.BillingAdmin))
            {
                (await billing.SendAsync(HttpMethod.Get, "/api/apps/blocked")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.SendAsync(HttpMethod.Post, "/api/apps/blocked", new { applicationId = "not-a-guid" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Post, "/api/apps/blocked", new { applicationId = crm, reason = new string('x', 501) })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var firstParty = await a.SendAsync(HttpMethod.Post, "/api/apps/blocked", new { applicationId = FakeBlueId.FirstPartyAppId });
            firstParty.StatusCode.Should().Be((HttpStatusCode)422);
            (await firstParty.Content.ReadAsStringAsync()).Should().Contain("app_not_blockable");

            (await a.SendAsync(HttpMethod.Post, "/api/apps/blocked", new { applicationId = crm, reason = "Leaks data", name = "Partner CRM" })).StatusCode.Should().Be(HttpStatusCode.OK);
            // Blocking again only changes the reason.
            (await a.SendAsync(HttpMethod.Post, "/api/apps/blocked", new { applicationId = crm, reason = "Under review", name = "Partner CRM" })).StatusCode.Should().Be(HttpStatusCode.OK);
            var list = await a.GetJsonAsync<JsonElement>("/api/apps/blocked");
            list.GetProperty("canEdit").GetBoolean().Should().BeTrue();
            var row = list.GetProperty("apps").GetProperty("value").EnumerateArray().Single();
            row.GetProperty("application").GetString().Should().Be("Partner CRM");
            row.GetProperty("publisher").GetString().Should().Be("Partner Co");
            row.GetProperty("reason").GetString().Should().Be("Under review");
            row.GetProperty("blockedBy").GetString().Should().Be(fx.GlobalAdmin.Id);
            (await fx.AuditCountAsync("app.block", crm)).Should().Be(blocks + 2);

            (await a.SendAsync(HttpMethod.Delete, $"/api/apps/blocked/{crm}?name=Partner%20CRM")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await fx.AuditCountAsync("app.unblock", crm)).Should().Be(unblocks + 1);
            (await a.GetJsonAsync<JsonElement>("/api/apps/blocked")).GetProperty("apps").GetProperty("value").GetArrayLength().Should().Be(0);
            (await a.SendAsync(HttpMethod.Delete, $"/api/apps/blocked/{crm}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }
        finally
        {
            fx.BlueId.BlockedApps.TryRemove(tid, out _);
        }
    }

    [Fact]
    public async Task Admins_approve_or_deny_the_apps_people_asked_for()
    {
        // B-28 (BlueID 1.33): people who may not consent send a request with a reason; an admin approves (organization-wide consent) or denies.
        var tid = BlueAdminFixture.TenantA;
        const string crm = "6f1c0000-0000-4000-8000-000000000001";
        const string tool = "6f1c0000-0000-4000-8000-000000000002";
        var first = fx.BlueId.RequestConsent(fx.UserAdmin, crm, ["openid", "Mail.Read"], "Sync my contacts");
        var second = fx.BlueId.RequestConsent(fx.HelpdeskAdmin, crm, ["openid"], "Same app");
        var other = fx.BlueId.RequestConsent(fx.BillingAdmin, tool, ["Files.Read"], "Reports");
        try
        {
            using (var billing = await fx.SignInAsync(fx.BillingAdmin))
            {
                (await billing.SendAsync(HttpMethod.Get, "/api/apps/consent-requests")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
            }
            using var a = await fx.SignInAsync(fx.GlobalAdmin);
            (await a.SendAsync(HttpMethod.Get, "/api/apps/consent-requests?status=MAYBE")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var pending = await a.GetJsonAsync<JsonElement>("/api/apps/consent-requests?status=pending");
            pending.GetProperty("canEdit").GetBoolean().Should().BeTrue();
            var rows = pending.GetProperty("requests").GetProperty("value").EnumerateArray().ToList();
            rows.Select(x => x.GetProperty("id").GetString()).Should().Contain([first.Id, second.Id, other.Id]);
            var row = rows.Single(x => x.GetProperty("id").GetString() == first.Id);
            row.GetProperty("application").GetString().Should().Be("Partner CRM");
            row.GetProperty("publisher").GetString().Should().Be("Partner Co");
            row.GetProperty("requestedBy").GetProperty("userPrincipalName").GetString().Should().Be(fx.UserAdmin.Upn);
            row.GetProperty("requestedBy").GetProperty("userId").GetString().Should().Be(fx.UserAdmin.Id);
            row.GetProperty("reason").GetString().Should().Be("Sync my contacts");

            // Approving one request consents for everyone with its scopes; the other pending request for the app is covered too.
            (await a.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{first.Id}/approve", new { application = "Partner CRM" })).StatusCode.Should().Be(HttpStatusCode.OK);
            first.Status.Should().Be("APPROVED");
            second.Status.Should().Be("APPROVED", "its scopes are inside what was granted");
            fx.BlueId.Consents.Values.Single(x => x.TenantId == tid && x.ApplicationId == crm && x.UserId is null).Scopes.Should().BeEquivalentTo("openid", "Mail.Read");
            (await fx.AuditCountAsync("app.consentRequest.approve", first.Id)).Should().Be(1);
            var again = await a.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{first.Id}/approve", new { });
            again.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await again.Content.ReadAsStringAsync()).Should().Contain("consent_request_decided");

            (await a.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{other.Id}/deny", new { reason = new string('x', 501) })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{other.Id}/deny", new { reason = "Use the reports page", application = "Their tool" })).StatusCode.Should().Be(HttpStatusCode.OK);
            other.Status.Should().Be("DENIED");
            other.DecisionReason.Should().Be("Use the reports page");
            (await fx.AuditCountAsync("app.consentRequest.deny", other.Id)).Should().Be(1);
            (await a.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{Guid.NewGuid()}/deny", new { })).StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await a.GetJsonAsync<JsonElement>("/api/apps/consent-requests?status=DENIED")).GetProperty("requests").GetProperty("value").EnumerateArray()
                .Select(x => x.GetProperty("id").GetString()).Should().Equal(other.Id);

            // Approving is an organization-wide consent: it needs a recent sign-in, as granting consent does.
            var late = fx.BlueId.RequestConsent(fx.UserAdmin, tool, ["Files.Read"], "Again");
            fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
            try
            {
                using var old = await fx.SignInAsync(fx.GlobalAdmin);
                (await old.SendAsync(HttpMethod.Post, $"/api/apps/consent-requests/{late.Id}/approve", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
            finally
            {
                fx.BlueId.AuthAge = TimeSpan.Zero;
            }
        }
        finally
        {
            string[] mine = [fx.UserAdmin.Id, fx.HelpdeskAdmin.Id, fx.BillingAdmin.Id];
            foreach (var k in fx.BlueId.ConsentRequests.Where(x => mine.Contains(x.Value.UserId)).Select(x => x.Key).ToList()) fx.BlueId.ConsentRequests.TryRemove(k, out _);
            foreach (var k in fx.BlueId.Consents.Where(x => x.Value.TenantId == tid).Select(x => x.Key).ToList()) fx.BlueId.Consents.TryRemove(k, out _);
        }
    }

    [Fact]
    public async Task Adds_an_app_of_another_publisher_and_grants_then_revokes_organization_consent()
    {
        var tid = BlueAdminFixture.TenantA;
        using var a = await fx.SignInAsync(fx.GlobalAdmin);
        try
        {
            (await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var single = await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "single-tenant-tool" });
            single.StatusCode.Should().Be((HttpStatusCode)422);
            (await single.Content.ReadAsStringAsync()).Should().Contain("application_not_multi_tenant");
            var added = await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "partner-crm" });
            added.StatusCode.Should().Be(HttpStatusCode.OK, await added.Content.ReadAsStringAsync());
            var appId = JsonDocument.Parse(await added.Content.ReadAsStringAsync()).RootElement.GetProperty("applicationId").GetString()!;
            (await a.SendAsync(HttpMethod.Post, "/api/apps/external", new { clientId = "partner-crm" })).StatusCode.Should().Be(HttpStatusCode.Conflict);

            (await a.SendAsync(HttpMethod.Post, "/api/apps/consents", new { applicationId = appId, scopes = new[] { "has space" } })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
            (await a.SendAsync(HttpMethod.Post, "/api/apps/consents", new { applicationId = appId, scopes = new[] { "openid", "profile", "openid" }, name = "Partner CRM" }))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            var p = await a.GetJsonAsync<JsonElement>("/api/apps/permissions");
            p.GetProperty("canEdit").GetBoolean().Should().BeTrue();
            p.GetProperty("external").GetProperty("value").EnumerateArray().Should().Contain(x => x.GetProperty("clientId").GetString() == "partner-crm");
            var consent = p.GetProperty("consents").GetProperty("value").EnumerateArray().Single(x => x.GetProperty("applicationId").GetString() == appId);
            consent.GetProperty("userId").ValueKind.Should().Be(JsonValueKind.Null, "an admin consent is for the whole organization");
            consent.GetProperty("scopes").EnumerateArray().Select(x => x.GetString()).Should().Equal("openid", "profile");
            (await fx.AuditCountAsync("app.consent.grant", appId)).Should().Be(1);

            var id = consent.GetProperty("id").GetString()!;
            (await a.SendAsync(HttpMethod.Delete, $"/api/apps/consents/{id}?name=Partner%20CRM")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await a.SendAsync(HttpMethod.Delete, $"/api/apps/external/{appId}?name=Partner%20CRM")).StatusCode.Should().Be(HttpStatusCode.NoContent);
            (await a.GetJsonAsync<JsonElement>("/api/apps/permissions")).GetProperty("external").GetProperty("value").GetArrayLength().Should().Be(0);

            fx.BlueId.AuthAge = TimeSpan.FromMinutes(30);
            try
            {
                using var old = await fx.SignInAsync(fx.GlobalAdmin);
                (await old.SendAsync(HttpMethod.Post, "/api/apps/consents", new { applicationId = appId, scopes = new[] { "openid" } })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            }
            finally
            {
                fx.BlueId.AuthAge = TimeSpan.Zero;
            }
        }
        finally
        {
            fx.BlueId.ExternalApps.TryRemove(tid, out _);
            foreach (var k in fx.BlueId.Consents.Where(x => x.Value.TenantId == tid).Select(x => x.Key).ToList()) fx.BlueId.Consents.TryRemove(k, out _);
        }
    }

    [Fact]
    public async Task Readers_see_apps_but_cannot_change_them_and_helpdesk_cannot_see_them()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        using var reader = await fx.SignInAsync(fx.BlueId.Data.AddUser(BlueAdminFixture.TenantA, "reader" + tag + "@acme.test", "Reader " + tag, "GLOBAL_READER"));
        var list = await reader.GetJsonAsync<JsonElement>("/api/apps");
        list.GetProperty("canEdit").GetBoolean().Should().BeFalse();
        (await reader.SendAsync(HttpMethod.Post, "/api/apps/saml", new { name = "x", entityId = "urn:x", acsUrl = "https://x.example/acs" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var helpdesk = await fx.SignInAsync(fx.HelpdeskAdmin);
        (await helpdesk.GetAsync("/api/apps")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
