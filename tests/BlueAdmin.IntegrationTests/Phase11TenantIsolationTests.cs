using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using BlueAdmin.Domain.Common;
using BlueAdmin.Domain.Health;
using BlueAdmin.Domain.Messages;
using BlueAdmin.Domain.Operations;
using BlueAdmin.Domain.Prefs;
using BlueAdmin.Domain.Support;
using BlueAdmin.Infrastructure.Persistence;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// One organization never reaches another's data: for every endpoint that names something by id, the global admin of another organization
/// gets 404 and nothing of the first changes; the same call by the first organization's own admin works, so the ids and bodies are real.
/// A new endpoint with an id fails here until it has a line.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11TenantIsolationTests(BlueAdminFixture fx)
{
    private const string PartnerApp = "6f1c0000-0000-4000-8000-000000000001";

    /// <summary>Route parameters that are names of the product, not ids of anybody's data.</summary>
    private static readonly string[] NamesOnly =
    [
        "GET /api/reports/{product}/{name}", "GET /api/reports/{product}/{name}.csv", "GET /api/reports/adoption/{category}",
        "GET /api/settings/services/{product}", "PATCH /api/settings/services/{product}", "PUT /api/settings/security/blueid/{kind}",
        "PUT /api/settings/profile/branding/{kind}", "DELETE /api/settings/profile/branding/{kind}",
    ];

    /// <summary>BlueOffice is not connected here; it finds add-ins by the organization in the token, and they are tried in AddinsE2ETests.</summary>
    private static readonly string[] NotConnected = ["PATCH /api/addins/{id}", "DELETE /api/addins/{id}"];

    /// <summary>Pages made of one answer per system: what that system says about an id it does not know, not a 404 of the whole page.</summary>
    private static readonly string[] AnswersPerSystem =
    [
        "GET /api/users/{id}/provisioning", "GET /api/users/{id}/usage", "GET /api/groups/{id}/expiration", "GET /api/groups/{id}/mail", "GET /api/groups/{id}/parts", "GET /api/apps/{appId}/assignments", "GET /api/apps/{appId}/listing",
    ];

    /// <summary>Entries of the caller's own list, kept by a name others may list too: taking away what is not listed is done already.</summary>
    private static readonly string[] RemovedFromOwnList = ["DELETE /api/apps/blocked/{applicationId}", "DELETE /api/apps/external/{id}"];

    /// <summary>One organization with one of everything; every text of it carries <see cref="Tag"/>.</summary>
    private sealed class Org(string tenant, string tag, FakeUser admin)
    {
        public string Tenant { get; } = tenant;
        public string Tag { get; } = tag;
        public FakeUser Admin { get; } = admin;
        public required FakeUser Person { get; init; }
        public required FakeUser Guest { get; init; }
        public required FakeUser Deleted { get; init; }
        public required FakeUser DeletedForGood { get; init; }
        public required FakeGroup Group { get; init; }
        public required FakeGroup DeletedGroup { get; init; }
        public required FakeGroup DeletedGroupForGood { get; init; }
        public required FakeOrgUnit Unit { get; init; }
        public required FakeOrgUnit EmptyUnit { get; init; }
        public required FakeProduct.FakeContact Contact { get; init; }
        public required FakeProduct.FakeSite Site { get; init; }
        public required FakeProduct.FakeSite GoneSite { get; init; }
        public required FakePartnership Partner { get; init; }
        public required FakePartnership Customer { get; init; }
        public required FakePartnership Invited { get; init; }
        public required FakeProduct.FakeMigrationConnection Connection { get; init; }
        public required FakeProduct.FakeMigrationConnection UnusedConnection { get; init; }
        public required FakeProduct.FakeMigrationBatch Batch { get; init; }
        public required FakeTheme Theme { get; init; }
        public required FakeEnterpriseApp Saml { get; init; }
        public required FakeEnterpriseApp Oidc { get; init; }
        public required string AppAssignment { get; init; }
        public required string Consent { get; init; }
        public required FakeConsentRequest ToApprove { get; init; }
        public required FakeConsentRequest ToDeny { get; init; }
        public required FakeLicenseRequest LicenceToApprove { get; init; }
        public required FakeLicenseRequest LicenceToDeny { get; init; }
        public required FakeSupportRequest AccessToApprove { get; init; }
        public required FakeSupportRequest AccessToDeny { get; init; }
        public required FakeBillingGateway.FakeInvoice Invoice { get; init; }
        public required SupportRequest Request { get; init; }
        public required Guid Attachment { get; init; }
        public required Post Post { get; init; }
        public required Incident Incident { get; init; }
        public required OrgMessage Draft { get; init; }
        public required OrgMessage ToSubmit { get; init; }
        public required OrgMessage PendingApprove { get; init; }
        public required OrgMessage PendingReject { get; init; }
        public required OrgMessage Showing { get; init; }
        public required OrgMessage Old { get; init; }
        public required UserTemplate Template { get; init; }
        public required UserFilter Filter { get; init; }
        public required Operation Operation { get; init; }
        public string Domain => Tag + ".test";
        public string UnverifiedDomain => "new." + Tag + ".test";
        public string RoleAssignment => FakeAdminApi.Uuid(Person.Id + "/HELPDESK_ADMIN");
    }

    private static LocalizedText Text(string s) => new(new Dictionary<string, string> { ["en"] = s });

    private static string Tag() => "iso" + Guid.NewGuid().ToString("N")[..8];

    private async Task<Org> OrgAsync()
    {
        var tag = Tag();
        var tenant = "tenant-" + tag;
        var data = fx.BlueId.Data;
        data.AddTenant(tenant, "Org " + tag, tag + ".test").UnverifiedDomains["new." + tag + ".test"] = ["email"];
        data.Tenants[tenant].Domains.Add(($"platform.{tag}.test", false, []));
        data.Tenants[tenant].PlatformDomains.Add($"platform.{tag}.test");
        data.PublishedTxt.Add("new." + tag + ".test");
        FakeUser Person(string name, params string[] roles) => data.AddUser(tenant, $"{name}@{tag}.test", $"{name} {tag}", roles);
        var admin = Person("admin", "GLOBAL_ADMIN");
        Person("second", "GLOBAL_ADMIN"); // nobody removes the last one
        var unit = new FakeOrgUnit { TenantId = tenant, Name = "Unit " + tag };
        var empty = new FakeOrgUnit { TenantId = tenant, Name = "Empty " + tag };
        data.OrgUnits[unit.Id] = unit;
        data.OrgUnits[empty.Id] = empty;
        var person = Person("person", "HELPDESK_ADMIN");
        person.Photo = (BlueAdminFixture.Png, "image/png");
        person.Aliases.Add($"alias@{tag}.test");
        person.Licenses.Add("mail.standard");
        person.OrgUnitId = unit.Id;
        var guest = Person("guest");
        guest.AccountType = "GUEST";
        var deleted = Person("deleted");
        var gone = Person("gone");
        deleted.DeletedAt = gone.DeletedAt = DateTimeOffset.UtcNow.AddDays(-1);
        FakeGroup Group(string name)
        {
            var g = data.AddGroup(tenant, name + " " + tag, "MAIL_SECURITY");
            g.Mail = $"{name}@{tag}.test";
            g.Members.Add(("user", person.Id));
            g.Owners.AddRange([admin.Id, person.Id]);
            return g;
        }
        var group = Group("group");
        group.Aliases.Add($"groupalias@{tag}.test");
        group.Licenses.Add("chat.standard");
        var deletedGroup = Group("deletedgroup");
        var goneGroup = Group("gonegroup");
        foreach (var g in new[] { deletedGroup, goneGroup })
        {
            data.Groups.TryRemove(g.Id, out _);
            data.DeletedGroups[g.Id] = (g, DateTimeOffset.UtcNow.AddDays(-1));
        }
        var contact = new FakeProduct.FakeContact { TenantId = tenant };
        contact.Fields["displayName"] = JsonSerializer.SerializeToElement("Contact " + tag);
        contact.Fields["email"] = JsonSerializer.SerializeToElement(tag + "@partner.example");
        fx.Mail.Contacts[contact.Id] = contact;
        var site = new FakeProduct.FakeSite { TenantId = tenant, Name = "Space " + tag, Alias = tag, Owners = [admin.Id] };
        fx.Drive.Sites[site.Id] = site;
        var goneSite = new FakeProduct.FakeSite { TenantId = tenant, Name = "Gone " + tag, Alias = tag + "-gone", Owners = [admin.Id], Deleted = true };
        fx.Drive.Sites[goneSite.Id] = goneSite;
        FakePartnership Partnership(string name, string by, string? with)
        {
            var p = new FakePartnership { Name = name + " " + tag, PartnerTenant = by, CustomerTenant = with, Roles = ["USER_ADMIN", "GROUPS_ADMIN"], Days = 30 };
            if (with is not null) (p.Status, p.AcceptedAt) = ("ACTIVE", DateTimeOffset.UtcNow);
            fx.BlueId.Partners.All[p.Id] = p;
            return p;
        }
        FakeProduct.FakeMigrationConnection Connection(string name)
        {
            var c = new FakeProduct.FakeMigrationConnection { TenantId = tenant, Name = name + " " + tag, DirectoryId = Guid.NewGuid().ToString(), ClientId = Guid.NewGuid().ToString(), Secret = "kept" };
            fx.Mail.MigrationConnections[c.Id] = c;
            return c;
        }
        var connection = Connection("Used");
        var unused = Connection("Unused");
        var batch = new FakeProduct.FakeMigrationBatch
        {
            TenantId = tenant, ConnectionId = connection.Id, Name = "Batch " + tag, Workloads = ["MAIL"], LastRunAt = DateTimeOffset.UtcNow, Runs = 1,
            People = [new FakeProduct.FakeMigrationPerson { Source = "old@" + tag + ".example", Target = person.Upn, Status = "DONE", JobId = "job-" + tag }],
        };
        fx.Mail.MigrationBatches[batch.Id] = batch;
        var theme = new FakeTheme { Name = "Theme " + tag, AccentColor = "#112233", GroupIds = [group.Id], HasLogo = true };
        data.Tenants[tenant].Themes.Add(theme);
        var saml = new FakeEnterpriseApp { TenantId = tenant, Kind = "SAML", Name = "Saml " + tag, EntityId = "urn:" + tag, AcsUrl = "https://" + tag + ".example/acs", ProvisioningUrl = "https://" + tag + ".example/scim" };
        var oidc = new FakeEnterpriseApp { TenantId = tenant, Kind = "OIDC", Name = "Oidc " + tag, ClientId = "client-" + tag, MultiTenant = true };
        fx.BlueId.EnterpriseApps[saml.Id] = saml;
        fx.BlueId.EnterpriseApps[oidc.Id] = oidc;
        var assignment = Guid.NewGuid().ToString();
        saml.Assignments[assignment] = (person.Id, null);
        var consent = Guid.NewGuid().ToString();
        fx.BlueId.Consents[consent] = (tenant, PartnerApp, person.Id, ["openid"], DateTimeOffset.UtcNow);
        fx.BlueId.BlockedApps.GetOrAdd(tenant, _ => new())[PartnerApp] = (DateTimeOffset.UtcNow, admin.Id, "Reason " + tag);
        fx.BlueId.ExternalApps.GetOrAdd(tenant, _ => new())[PartnerApp] = DateTimeOffset.UtcNow;
        FakeLicenseRequest Licence(string sku)
        {
            var l = new FakeLicenseRequest { UserId = person.Id, Sku = sku, Reason = "Reason " + tag };
            data.LicenseRequests[l.Id] = l;
            return l;
        }
        FakeSupportRequest Access()
        {
            var s = new FakeSupportRequest { TenantId = tenant, UserId = admin.Id, OperatorId = fx.Operator.Id, Reason = "Reason " + tag, Minutes = 30 };
            data.SupportRequests[s.Id] = s;
            return s;
        }
        var invoice = new FakeBillingGateway.FakeInvoice("inv-" + tag, tenant, "INV-" + tag, DateTimeOffset.UtcNow.AddDays(-3), "OPEN", 1100);
        fx.Billing.Invoices[invoice.Id] = invoice;
        foreach (var n in new[] { 1, 2 }) fx.Billing.Methods[$"pm-{tag}-{n}"] = new FakeBillingGateway.FakeMethod($"pm-{tag}-{n}", tenant, "visa", "000" + n);
        fx.Billing.Recurring[(tenant, "sku." + tag)] = new FakeBillingGateway.FakeRecurring(tenant, "sku." + tag);

        fx.Mail.MailGroups[group.Id] = new FakeProduct.FakeMailGroup();

        var now = DateTimeOffset.UtcNow;
        var attachment = new SupportAttachment { FileName = tag + ".txt", ContentType = "text/plain", Size = 3 };
        var request = new SupportRequest
        {
            TenantId = tenant, CreatedBy = admin.Id, CreatedAt = now, Number = "BA-" + tag, Title = "Request " + tag, Description = "Secret plan " + tag, Service = ServiceKeys.Mail,
            Contact = new SupportContact { Name = "Contact " + tag, Email = admin.Upn }, Attachments = [attachment],
        };
        var post = new Post
        {
            Title = Text("Post " + tag), Body = Text("Body " + tag), Category = PostCategory.StayInformed, Services = [ServiceKeys.Mail], PublishedAt = now, CreatedAt = now, Audience = [tenant],
        };
        var incident = new Incident
        {
            Service = ServiceKeys.Mail, Title = Text("Incident " + tag), Impact = Text("Impact " + tag), Status = IncidentStatus.ServiceDegraded, StartAt = now.AddHours(-1), CreatedAt = now,
            AffectedTenants = [tenant], Updates = [new IncidentUpdate { At = now, Text = Text("Update " + tag) }],
        };
        OrgMessage Message(OrgMessageState state, DateTimeOffset? end = null) => new()
        {
            TenantId = tenant, CreatedBy = admin.Id, CreatedAt = now, Title = Text($"{state} {tag}"), Body = Text("Body " + tag), Products = ["MAIL"], StartAt = now.AddDays(-2), EndAt = end ?? now.AddDays(2), State = state,
        };
        var messages = new[]
        {
            Message(OrgMessageState.Draft), Message(OrgMessageState.Draft), Message(OrgMessageState.Pending), Message(OrgMessageState.Pending), Message(OrgMessageState.Approved), Message(OrgMessageState.Approved, now.AddDays(-1)),
        };
        var template = new UserTemplate { Name = "Template " + tag };
        var filter = new UserFilter { Name = "Filter " + tag };
        var operation = new Operation
        {
            TenantId = tenant, Kind = "users.block", StartedBy = admin.Id, StartedByName = "Admin " + tag, State = OperationState.Succeeded, Total = 1, Done = 1, CreatedAt = now,
            Items = [new OperationItem { Key = person.Id, Label = "Item " + tag, State = "Succeeded" }],
        };
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            db.AddRange(request, post, incident, operation);
            db.AddRange(messages.Cast<object>());
            db.Add(new SupportMessage { TenantId = tenant, RequestId = request.Id, CreatedAt = now, AuthorSub = admin.Id, Body = "Message " + tag });
            db.Add(new SupportAttachmentBlob { Id = attachment.Id, TenantId = tenant, RequestId = request.Id, CreatedAt = now, Content = [1, 2, 3] });
            db.Add(new OrgPrefs
            {
                TenantId = tenant, CreatedAt = now, UserTemplates = [template], UserFilters = [filter], ReportPrivacy = new ReportPrivacy { ConcealNames = false },
                NetworkLocations = [new NetworkLocation { Name = "Location " + tag, Subnets = ["10.1.0.0/16"] }],
            });
            await db.SaveChangesAsync();
        });
        return new Org(tenant, tag, admin)
        {
            Person = person, Guest = guest, Deleted = deleted, DeletedForGood = gone, Group = group, DeletedGroup = deletedGroup, DeletedGroupForGood = goneGroup, Unit = unit, EmptyUnit = empty,
            Contact = contact, Site = site, GoneSite = goneSite, Partner = Partnership("Partner", BlueAdminFixture.TenantA, tenant), Customer = Partnership("Customer", tenant, BlueAdminFixture.TenantB), Invited = Partnership("Invited", tenant, null), Connection = connection, UnusedConnection = unused, Batch = batch, Theme = theme, Saml = saml, Oidc = oidc, AppAssignment = assignment, Consent = consent,
            ToApprove = fx.BlueId.RequestConsent(person, PartnerApp, ["openid"], "Reason " + tag), ToDeny = fx.BlueId.RequestConsent(admin, "6f1c0000-0000-4000-8000-000000000002", ["openid"], "Reason " + tag),
            LicenceToApprove = Licence("chat.standard"), LicenceToDeny = Licence("drive.standard"), AccessToApprove = Access(), AccessToDeny = Access(), Invoice = invoice, Request = request,
            Attachment = attachment.Id, Post = post, Incident = incident, Draft = messages[0], ToSubmit = messages[1], PendingApprove = messages[2], PendingReject = messages[3], Showing = messages[4],
            Old = messages[5], Template = template, Filter = filter, Operation = operation,
        };
    }

    private sealed record Call(string Endpoint, string Url, object? Body = null, string? IfMatch = null, HttpContent? File = null);

    /// <summary>A real call for every endpoint with an id, about <paramref name="o"/>'s own things, in an order in which they all work.</summary>
    private static List<Call> Calls(Org o)
    {
        var u = "/api/users/" + o.Person.Id;
        var g = "/api/groups/" + o.Group.Id;
        var message = new { title = new { en = "Changed" }, body = new { en = "Changed" }, products = new[] { "MAIL" }, startAt = DateTimeOffset.UtcNow.AddDays(1), endAt = DateTimeOffset.UtcNow.AddDays(3), urgent = false };
        var logo = new { image = Convert.ToBase64String(BlueAdminFixture.Png) };
        var none = new { };
        return
        [
            // Reads.
            new("GET /api/users/{id}", u),
            new("GET /api/users/{id}/photo", u + "/photo"),
            new("GET /api/users/{id}/provisioning", u + "/provisioning"),
            new("GET /api/users/{id}/cards/{product}", u + "/cards/MAIL"),
            new("GET /api/users/{id}/offboarding", u + "/offboarding"),
            new("GET /api/users/{id}/usage", u + "/usage"),
            new("GET /api/groups/{id}", g),
            new("GET /api/groups/{id}/expiration", g + "/expiration"),
            new("GET /api/groups/{id}/mail", g + "/mail"),
            new("GET /api/groups/{id}/parts", g + "/parts"),
            new("GET /api/contacts/{id}", "/api/contacts/" + o.Contact.Id),
            new("GET /api/sites/{id}", "/api/sites/" + o.Site.Id),
            new("GET /api/org-units/{id}", "/api/org-units/" + o.Unit.Id),
            new("GET /api/migration/connections/{id}", "/api/migration/connections/" + o.Connection.Id),
            new("GET /api/migration/batches/{id}", "/api/migration/batches/" + o.Batch.Id),
            new("GET /api/migration/batches/{id}/jobs/{jobId}/errors.csv", $"/api/migration/batches/{o.Batch.Id}/jobs/{o.Batch.People[0].JobId}/errors.csv"),
            new("GET /api/apps/{appId}/assignments", $"/api/apps/{o.Saml.Id}/assignments"),
            new("GET /api/apps/{appId}/listing", $"/api/apps/{o.Oidc.Id}/listing"),
            new("GET /api/domains/{domain}/usage", $"/api/domains/{o.Domain}/usage"),
            new("GET /api/domains/{domain}/records", $"/api/domains/{o.Domain}/records"),
            new("GET /api/domains/{domain}/records.txt", $"/api/domains/{o.Domain}/records.txt"),
            new("GET /api/billing/invoices/{id}/document", $"/api/billing/invoices/{o.Invoice.Id}/document"),
            new("GET /api/support/requests/{id:guid}", "/api/support/requests/" + o.Request.Id),
            new("GET /api/support/requests/{id:guid}/attachments/{attachmentId:guid}", $"/api/support/requests/{o.Request.Id}/attachments/{o.Attachment}"),
            new("GET /api/messages/{id:guid}", "/api/messages/" + o.Post.Id),
            new("GET /api/health/incidents/{id:guid}", "/api/health/incidents/" + o.Incident.Id),
            new("GET /api/reports/messages/{id:guid}/activity", $"/api/reports/messages/{o.Showing.Id}/activity"),
            new("GET /api/operations/{id:guid}", "/api/operations/" + o.Operation.Id),
            new("GET /api/operations/{id:guid}/results.csv", $"/api/operations/{o.Operation.Id}/results.csv"),

            // Changes.
            new("PATCH /api/users/{id}", u, new { jobTitle = "Changed" }, o.Person.ETag),
            new("PATCH /api/users/{id}/cards/{product}", u + "/cards/MAIL", new { values = new { quotaGb = 60 } }, "*"),
            new("PUT /api/users/{id}/photo", u + "/photo", new { sizes = new Dictionary<string, string> { ["48"] = Picture(48), ["96"] = Picture(96), ["240"] = Picture(240) } }),
            new("POST /api/users/{id}/aliases", u + "/aliases", new { userNameLocalPart = "more", domain = o.Domain }),
            new("DELETE /api/users/{id}/aliases/{address}", u + "/aliases/" + o.Person.Aliases[0]),
            new("POST /api/users/{id}/licenses", u + "/licenses", new { sku = "drive.standard" }),
            new("PUT /api/users/{id}/licenses/{sku}", u + "/licenses/mail.standard", new { disabledPlans = Array.Empty<string>() }),
            new("DELETE /api/users/{id}/licenses/{sku}", u + "/licenses/mail.standard"),
            new("POST /api/users/{id}/reset-mfa", u + "/reset-mfa"),
            new("POST /api/users/{id}/reset-password", u + "/reset-password", new { mustChange = true }),
            new("POST /api/users/{id}/revoke-sessions", u + "/revoke-sessions"),
            new("POST /api/users/{id}/sign-in-info", u + "/sign-in-info", new { emails = new[] { "someone@" + o.Domain } }),
            new("POST /api/users/{id}/block", u + "/block"),
            new("POST /api/users/{id}/unblock", u + "/unblock"),
            new("DELETE /api/users/{id}/photo", u + "/photo"),
            new("POST /api/users/{id}/rename", u + "/rename", new { userNameLocalPart = "renamed", domain = o.Domain }),
            new("POST /api/users/guests/{id}/review", $"/api/users/guests/{o.Guest.Id}/review", new { expiresInDays = 30 }),
            new("POST /api/users/{id}/restore", $"/api/users/{o.Deleted.Id}/restore"),
            new("DELETE /api/users/{id}/permanent", $"/api/users/{o.DeletedForGood.Id}/permanent"),
            new("PUT /api/users/templates/{id:guid}", "/api/users/templates/" + o.Template.Id, new { name = "Changed" }),
            new("PUT /api/users/filters/{id:guid}", "/api/users/filters/" + o.Filter.Id, new { name = "Changed", view = "active", search = "x" }),
            new("PATCH /api/groups/{id}", g, new { description = "Changed" }),
            new("POST /api/groups/{id}/renew", g + "/renew", none),
            new("POST /api/groups/{id}/aliases", g + "/aliases", new { mailLocalPart = "another", domain = o.Domain }),
            new("DELETE /api/groups/{id}/aliases/{address}", g + "/aliases/" + o.Group.Aliases[0]),
            new("POST /api/groups/{id}/owners", g + "/owners", new { userId = o.Guest.Id }),
            new("DELETE /api/groups/{id}/owners/{userId}", g + "/owners/" + o.Person.Id),
            new("POST /api/groups/{id}/members", g + "/members", new { type = "user", id = o.Admin.Id }),
            new("DELETE /api/groups/{id}/members/{memberId}", g + "/members/" + o.Person.Id),
            new("POST /api/groups/{id}/licenses", g + "/licenses", new { sku = "drive.standard" }),
            new("PUT /api/groups/{id}/licenses/{sku}", g + "/licenses/chat.standard", new { disabledPlans = Array.Empty<string>() }),
            new("DELETE /api/groups/{id}/licenses/{sku}", g + "/licenses/chat.standard"),
            new("POST /api/groups/{id}/restore", $"/api/groups/{o.DeletedGroup.Id}/restore"),
            new("DELETE /api/groups/{id}/permanent", $"/api/groups/{o.DeletedGroupForGood.Id}/permanent"),
            new("PATCH /api/contacts/{id}", "/api/contacts/" + o.Contact.Id, new { company = "Changed" }, o.Contact.Etag),
            new("PATCH /api/sites/{id}", "/api/sites/" + o.Site.Id, new { name = "Changed" }, o.Site.Etag),
            new("PATCH /api/org-units/{id}", "/api/org-units/" + o.Unit.Id, new { name = "Changed" }),
            new("POST /api/org-units/{id}/members", $"/api/org-units/{o.Unit.Id}/members", new { add = new[] { o.Guest.Id } }),
            new("POST /api/org-units/{id}/groups", $"/api/org-units/{o.Unit.Id}/groups", new { add = new[] { o.Group.Id } }),
            new("POST /api/org-units/{id}/admins", $"/api/org-units/{o.Unit.Id}/admins", new { role = "HELPDESK_ADMIN", userId = o.Person.Id }),
            new("PATCH /api/migration/connections/{id}", "/api/migration/connections/" + o.Connection.Id, new { name = "Changed " + o.Tag }, o.Connection.Etag),
            new("POST /api/migration/connections/{id}/check", $"/api/migration/connections/{o.Connection.Id}/check", none),
            new("DELETE /api/migration/connections/{id}/secret", $"/api/migration/connections/{o.UnusedConnection.Id}/secret"),
            new("POST /api/migration/batches/{id}/run", $"/api/migration/batches/{o.Batch.Id}/run"),
            new("POST /api/migration/batches/{id}/cancel", $"/api/migration/batches/{o.Batch.Id}/cancel"),
            new("PUT /api/apps/saml/{id}", "/api/apps/saml/" + o.Saml.Id, new { name = "Changed", entityId = o.Saml.EntityId, acsUrl = o.Saml.AcsUrl, assignmentRequired = false, enabled = true }),
            new("PUT /api/apps/oidc/{id}/assignment-required", $"/api/apps/oidc/{o.Oidc.Id}/assignment-required", new { required = true }),
            new("POST /api/apps/{appId}/assignments", $"/api/apps/{o.Saml.Id}/assignments", new { userId = o.Admin.Id }),
            new("DELETE /api/apps/assignments/{id}", "/api/apps/assignments/" + o.AppAssignment),
            new("PUT /api/apps/{appId}/listing", $"/api/apps/{o.Oidc.Id}/listing", new { listed = false, description = "Changed" }),
            new("PUT /api/apps/{appId}/provisioning", $"/api/apps/{o.Saml.Id}/provisioning", new { targetUrl = "https://changed.example/scim", token = "scim-token-changed", enabled = true }),
            new("DELETE /api/apps/{appId}/provisioning", $"/api/apps/{o.Saml.Id}/provisioning"),
            new("DELETE /api/apps/consents/{id}", "/api/apps/consents/" + o.Consent),
            new("POST /api/apps/consent-requests/{id}/approve", $"/api/apps/consent-requests/{o.ToApprove.Id}/approve", none),
            new("POST /api/apps/consent-requests/{id}/deny", $"/api/apps/consent-requests/{o.ToDeny.Id}/deny", new { reason = "No" }),
            new("PATCH /api/domains/{domain}", "/api/domains/" + o.Domain, new { supportedServices = new[] { "email" } }),
            new("POST /api/domains/{domain}/verify", $"/api/domains/{o.UnverifiedDomain}/verify"),
            new("POST /api/domains/{domain}/default", $"/api/domains/{o.Domain}/default"),
            new("POST /api/domains/{domain}/fallback", $"/api/domains/platform.{o.Domain}/fallback"),
            new("PATCH /api/groups/{id}/mail", g + "/mail", new { allowExternalSenders = true }, "\"g1\""),
            new("POST /api/billing/license-requests/{id}/share", $"/api/billing/license-requests/{o.LicenceToApprove.Id}/share", new { emails = new[] { "someone@" + o.Domain } }),
            new("POST /api/billing/license-requests/{id}/approve", $"/api/billing/license-requests/{o.LicenceToApprove.Id}/approve", none),
            new("POST /api/billing/license-requests/{id}/deny", $"/api/billing/license-requests/{o.LicenceToDeny.Id}/deny", new { message = "No" }),
            new("POST /api/billing/invoices/{id}/pay", $"/api/billing/invoices/{o.Invoice.Id}/pay", none),
            new("POST /api/billing/payment-methods/{id}/default", $"/api/billing/payment-methods/pm-{o.Tag}-1/default"),
            new("DELETE /api/billing/payment-methods/{id}", $"/api/billing/payment-methods/pm-{o.Tag}-2"),
            new("PATCH /api/billing/recurring/{sku}", "/api/billing/recurring/sku." + o.Tag, new { autoRenew = false }),
            new("POST /api/settings/support-access/requests/{id}/approve", $"/api/settings/support-access/requests/{o.AccessToApprove.Id}/approve"),
            new("POST /api/settings/support-access/requests/{id}/deny", $"/api/settings/support-access/requests/{o.AccessToDeny.Id}/deny"),
            new("PUT /api/settings/profile/themes/{id}", "/api/settings/profile/themes/" + o.Theme.Id, new { name = "Changed", accentColor = "#445566", groupIds = new[] { o.Group.Id } }),
            new("PUT /api/settings/profile/themes/{id}/{kind}", $"/api/settings/profile/themes/{o.Theme.Id}/logo", logo),
            new("DELETE /api/settings/profile/themes/{id}/{kind}", $"/api/settings/profile/themes/{o.Theme.Id}/logo"),
            new("PUT /api/health/incidents/{id:guid}/watch", $"/api/health/incidents/{o.Incident.Id}/watch", new { watch = true }),
            new("PUT /api/messages/{id:guid}/feedback", $"/api/messages/{o.Post.Id}/feedback", new { helpful = true }),
            new("POST /api/messages/{id:guid}/share", $"/api/messages/{o.Post.Id}/share", new { emails = new[] { "someone@" + o.Domain } }),
            new("POST /api/support/requests/{id:guid}/messages", $"/api/support/requests/{o.Request.Id}/messages", new { body = "Changed" }),
            new("POST /api/support/requests/{id:guid}/nudge", $"/api/support/requests/{o.Request.Id}/nudge", new { reason = "NoUpdate" }),
            new("POST /api/support/requests/{id:guid}/attachments", $"/api/support/requests/{o.Request.Id}/attachments", File: Form()),
            new("POST /api/support/requests/{id:guid}/close", $"/api/support/requests/{o.Request.Id}/close"),
            new("PUT /api/reports/messages/{id:guid}", "/api/reports/messages/" + o.Draft.Id, message),
            new("POST /api/reports/messages/{id:guid}/submit", $"/api/reports/messages/{o.ToSubmit.Id}/submit"),
            new("POST /api/reports/messages/{id:guid}/approve", $"/api/reports/messages/{o.PendingApprove.Id}/approve", none),
            new("POST /api/reports/messages/{id:guid}/reject", $"/api/reports/messages/{o.PendingReject.Id}/reject", none),
            new("POST /api/reports/messages/{id:guid}/cancel", $"/api/reports/messages/{o.Showing.Id}/cancel"),

            // Ends.
            new("DELETE /api/reports/messages/{id:guid}", "/api/reports/messages/" + o.Old.Id),
            new("DELETE /api/users/templates/{id:guid}", "/api/users/templates/" + o.Template.Id),
            new("DELETE /api/users/filters/{id:guid}", "/api/users/filters/" + o.Filter.Id),
            new("DELETE /api/roles/assignments/{id}", "/api/roles/assignments/" + o.RoleAssignment),
            new("DELETE /api/partners/{id}/roles/{role}", $"/api/partners/{o.Partner.Id}/roles/GROUPS_ADMIN"),
            new("POST /api/partners/{id}/end", $"/api/partners/{o.Partner.Id}/end"),
            new("PUT /api/partners/customers/{id}/people", $"/api/partners/customers/{o.Customer.Id}/people", new { people = new[] { new { userId = o.Person.Id, roles = new[] { "USER_ADMIN" } } } }),
            new("POST /api/partners/customers/{id}/end", $"/api/partners/customers/{o.Customer.Id}/end"),
            new("DELETE /api/partners/customers/invitations/{id}", "/api/partners/customers/invitations/" + o.Invited.Id),
            new("DELETE /api/settings/profile/themes/{id}", "/api/settings/profile/themes/" + o.Theme.Id),
            new("DELETE /api/apps/blocked/{applicationId}", "/api/apps/blocked/" + PartnerApp),
            new("DELETE /api/apps/external/{id}", "/api/apps/external/" + PartnerApp),
            new("DELETE /api/apps/saml/{id}", "/api/apps/saml/" + o.Saml.Id),
            new("DELETE /api/contacts/{id}", "/api/contacts/" + o.Contact.Id),
            new("DELETE /api/sites/{id}", "/api/sites/" + o.Site.Id),
            new("POST /api/sites/{id}/restore", $"/api/sites/{o.Site.Id}/restore"),
            new("POST /api/sites/{id}/purge", $"/api/sites/{o.GoneSite.Id}/purge"),
            new("DELETE /api/migration/batches/{id}", "/api/migration/batches/" + o.Batch.Id),
            new("DELETE /api/migration/connections/{id}", "/api/migration/connections/" + o.Connection.Id),
            new("DELETE /api/org-units/{id}", "/api/org-units/" + o.EmptyUnit.Id),
            new("DELETE /api/settings/cross-tenant/partners/{partnerTenantId}", "/api/settings/cross-tenant/partners/" + BlueAdminFixture.TenantA),
            new("DELETE /api/domains/{domain}", "/api/domains/" + o.UnverifiedDomain),
            new("DELETE /api/groups/{id}", g),
            new("POST /api/users/{id}/offboarding/preview", u + "/offboarding/preview", new { directory = new[] { "blockSignIn" } }),
            new("POST /api/users/{id}/offboarding", u + "/offboarding", new { directory = new[] { "blockSignIn" } }),
            new("DELETE /api/users/{id}", "/api/users/" + o.Guest.Id),
        ];
    }

    private static MultipartFormDataContent Form()
    {
        var file = new ByteArrayContent([65, 66]);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/plain");
        return new MultipartFormDataContent { { file, "file", "a.txt" } };
    }

    private static Task<HttpResponseMessage> SendAsync(AdminBrowser b, Call c)
    {
        var verb = new HttpMethod(c.Endpoint.Split(' ')[0]);
        return c.File is null ? b.SendAsync(verb, c.Url, c.Body, c.IfMatch) : b.SendRawAsync(verb, c.Url, Form());
    }

    /// <summary>A PNG of that many pixels a side, as its header says.</summary>
    private static string Picture(byte side)
    {
        var png = BlueAdminFixture.Png.ToArray();
        png[19] = png[23] = side;
        return Convert.ToBase64String(png);
    }

    private static readonly JsonSerializerOptions Whole = new() { IncludeFields = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Everything kept about one organization: every table with a tenant column, posts and incidents, and what the other systems hold.</summary>
    private async Task<Dictionary<string, string>> SnapshotAsync(Org o)
    {
        var all = new Dictionary<string, string>();
        await using var conn = new Npgsql.NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        async Task<string> TextAsync(string sql)
        {
            await using var cmd = new Npgsql.NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("t", o.Tenant);
            return (string)(await cmd.ExecuteScalarAsync())!;
        }
        var tables = JsonSerializer.Deserialize<List<string>>(await TextAsync(
            "SELECT coalesce(json_agg(quote_ident(table_schema) || '.' || quote_ident(table_name) || '|' || quote_ident(column_name))::text, '[]') FROM information_schema.columns "
            + "WHERE lower(replace(column_name, '_', '')) = 'tenantid' AND table_schema NOT IN ('jobs', 'pg_catalog') AND @t <> ''"))!;
        tables.Should().HaveCountGreaterThan(10);
        foreach (var t in tables)
        {
            var (table, column) = (t.Split('|')[0], t.Split('|')[1]);
            all[table] = await TextAsync($"SELECT coalesce(json_agg(x ORDER BY x::text)::text, '[]') FROM {table} x WHERE {column} = @t");
        }
        // Rows of the platform about this organization, and what anyone wrote about them (reads, ratings).
        all["about"] = await TextAsync($"SELECT coalesce(json_agg(x ORDER BY x::text)::text, '[]') FROM (SELECT p::text FROM messages.posts p WHERE p::text LIKE '%{o.Tag}%' UNION ALL SELECT i::text FROM health.incidents i WHERE i::text LIKE '%{o.Tag}%' UNION ALL SELECT r::text FROM messages.reads r WHERE r::text LIKE '%{o.Post.Id}%') x WHERE @t <> ''");
        var data = fx.BlueId.Data;
        void Keep(string name, object value) => all[name] = JsonSerializer.Serialize(value, Whole);
        Keep("tenant", data.Tenants[o.Tenant]);
        Keep("users", data.Users.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("groups", data.Groups.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("deletedGroups", data.DeletedGroups.Values.Where(x => x.Group.TenantId == o.Tenant).OrderBy(x => x.Group.Id, StringComparer.Ordinal));
        Keep("units", data.OrgUnits.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("licenceRequests", new[] { o.LicenceToApprove, o.LicenceToDeny });
        Keep("supportAccess", data.SupportRequests.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("apps", fx.BlueId.EnterpriseApps.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("partners", fx.BlueId.Partners.All.Values.Where(x => x.PartnerTenant == o.Tenant || x.CustomerTenant == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("consents", fx.BlueId.Consents.Where(x => x.Value.TenantId == o.Tenant).OrderBy(x => x.Key, StringComparer.Ordinal));
        Keep("consentRequests", fx.BlueId.ConsentRequests.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("blocked", fx.BlueId.BlockedApps[o.Tenant]);
        Keep("external", fx.BlueId.ExternalApps[o.Tenant]);
        Keep("policies", fx.BlueId.Policies.Where(x => x.Key.StartsWith(o.Tenant + "/", StringComparison.Ordinal)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + x.Value.ToJsonString()));
        Keep("mailGroups", new[] { fx.Mail.MailGroups.GetValueOrDefault(o.Group.Id) });
        Keep("contacts", fx.Mail.Contacts.Values.Where(x => x.TenantId == o.Tenant));
        Keep("cards", new[] { o.Person, o.Guest }.Select(x => fx.Mail.Cards.GetValueOrDefault(x.Id)));
        Keep("sites", fx.Drive.Sites.Values.Where(x => x.TenantId == o.Tenant));
        Keep("connections", fx.Mail.MigrationConnections.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("paymentMethods", fx.Billing.Methods.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Id, StringComparer.Ordinal));
        Keep("recurring", fx.Billing.Recurring.Values.Where(x => x.TenantId == o.Tenant).OrderBy(x => x.Sku, StringComparer.Ordinal));
        Keep("payments", fx.Billing.PaymentSessions.Where(x => x.Invoice == o.Invoice.Id).Select(x => x.Invoice));
        Keep("batches", fx.Mail.MigrationBatches.Values.Where(x => x.TenantId == o.Tenant));
        return all;
    }

    private async Task CleanAsync(Org o)
    {
        var data = fx.BlueId.Data;
        foreach (var x in data.Users.Values.Where(x => x.TenantId == o.Tenant).ToList()) data.Users.TryRemove(x.Id, out _);
        foreach (var x in data.Groups.Values.Where(x => x.TenantId == o.Tenant).ToList()) data.Groups.TryRemove(x.Id, out _);
        foreach (var x in data.DeletedGroups.Values.Where(x => x.Group.TenantId == o.Tenant).ToList()) data.DeletedGroups.TryRemove(x.Group.Id, out _);
        foreach (var x in data.OrgUnits.Values.Where(x => x.TenantId == o.Tenant).ToList()) data.OrgUnits.TryRemove(x.Id, out _);
        foreach (var x in data.LicenseRequests.Values.Where(x => x.UserId == o.Person.Id).ToList()) data.LicenseRequests.TryRemove(x.Id, out _);
        foreach (var x in data.SupportRequests.Values.Where(x => x.TenantId == o.Tenant).ToList()) data.SupportRequests.TryRemove(x.Id, out _);
        data.Tenants.TryRemove(o.Tenant, out _);
        fx.BlueId.EnterpriseApps.TryRemove(o.Saml.Id, out _);
        fx.BlueId.EnterpriseApps.TryRemove(o.Oidc.Id, out _);
        foreach (var x in new[] { o.Partner, o.Customer, o.Invited }) fx.BlueId.Partners.All.TryRemove(x.Id, out _);
        fx.Billing.Invoices.TryRemove(o.Invoice.Id, out _);
        foreach (var x in fx.Billing.Methods.Values.Where(x => x.TenantId == o.Tenant).ToList()) fx.Billing.Methods.TryRemove(x.Id, out _);
        foreach (var x in fx.Billing.Recurring.Keys.Where(x => x.Tid == o.Tenant).ToList()) fx.Billing.Recurring.TryRemove(x, out _);
        fx.Mail.Contacts.TryRemove(o.Contact.Id, out _);
        fx.Mail.MailGroups.TryRemove(o.Group.Id, out _);
        fx.Drive.Sites.TryRemove(o.Site.Id, out _);
        fx.Drive.Sites.TryRemove(o.GoneSite.Id, out _);
        fx.Mail.MigrationBatches.TryRemove(o.Batch.Id, out _);
        fx.Mail.MigrationConnections.TryRemove(o.Connection.Id, out _);
        fx.Mail.MigrationConnections.TryRemove(o.UnusedConnection.Id, out _);
        await fx.RunJobAsync<BlueAdminDbContext>(async db =>
        {
            await db.PostReads.Where(x => x.PostId == o.Post.Id).ExecuteDeleteAsync();
            await db.Posts.Where(x => x.Id == o.Post.Id).ExecuteDeleteAsync();
            await db.Incidents.Where(x => x.Id == o.Incident.Id).ExecuteDeleteAsync();
            await db.SupportMessages.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
            await db.SupportAttachmentBlobs.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
            await db.SupportRequests.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
            await db.OrgMessages.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
            await db.OrgPrefs.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
            await db.DigestPrefs.Where(x => x.TenantId == o.Tenant).ExecuteDeleteAsync();
        });
    }

    private async Task WithOrgsAsync(Func<Org, Org, Task> run)
    {
        var a = await OrgAsync();
        var b = await OrgAsync();
        try
        {
            await run(a, b);
        }
        finally
        {
            await CleanAsync(a);
            await CleanAsync(b);
        }
    }

    private static void Same(Dictionary<string, string> before, Dictionary<string, string> after, List<string> wrong, string what)
    {
        foreach (var (k, v) in before)
            if (after[k] != v) wrong.Add($"{what} changed {k}:\n  {v}\n  {after[k]}");
    }

    private IEnumerable<string> Endpoints(Func<RouteEndpoint, bool> which) => fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        .Where(e => e.DisplayName?.StartsWith("Fallback", StringComparison.Ordinal) != true && which(e))
        .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => m + " /" + e.RoutePattern.RawText!.TrimStart('/')))
        // The operator works across organizations (spec 6.11); the launcher has its own test below.
        .Where(e => e.Contains(" /api/", StringComparison.Ordinal) && !e.Contains(" /api/operator/", StringComparison.Ordinal) && !e.Contains(" /api/launcher/", StringComparison.Ordinal));

    [Fact]
    public async Task Another_organizations_admin_finds_nothing_and_changes_nothing_by_id() => await WithOrgsAsync(async (a, b) =>
    {
        using var own = await fx.SignInAsync(a.Admin);
        using var other = await fx.SignInAsync(b.Admin);
        fx.BlueId.Policies.TryRemove(a.Tenant + "/cross-tenant", out _);
        (await own.SendAsync(HttpMethod.Put, "/api/settings/cross-tenant", new { partnerDomain = "acme.test", inboundAllowed = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        var wrong = new List<string>();
        var before = await SnapshotAsync(a);
        var calls = Calls(a);
        Endpoints(e => e.RoutePattern.Parameters.Count > 0).Should().BeEquivalentTo(calls.Select(c => c.Endpoint).Concat(NamesOnly).Concat(NotConnected), "an endpoint that takes an id is tried with another organization's");
        foreach (var c in calls)
        {
            // An address is made in the caller's own domain, so that the id is what stops them.
            using var r = await SendAsync(other, c with { Body = c.Body is null ? null : JsonSerializer.Deserialize<JsonElement>(JsonSerializer.Serialize(c.Body).Replace($"\"domain\":\"{a.Domain}\"", $"\"domain\":\"{b.Domain}\"", StringComparison.Ordinal)) });
            var body = await r.Content.ReadAsStringAsync();
            var expected = AnswersPerSystem.Contains(c.Endpoint) ? HttpStatusCode.OK : RemovedFromOwnList.Contains(c.Endpoint) ? HttpStatusCode.NoContent : HttpStatusCode.NotFound;
            if (r.StatusCode != expected) wrong.Add($"other: {c.Endpoint} → {(int)r.StatusCode} {body[..Math.Min(300, body.Length)]}");
            if (expected == HttpStatusCode.OK && !body.Contains("\"state\":\"NotFound\"", StringComparison.Ordinal) && !body.Contains("\"row\":null", StringComparison.Ordinal)) wrong.Add($"other: {c.Endpoint} has an answer: {body}");
            if (body.Contains(a.Tag, StringComparison.OrdinalIgnoreCase)) wrong.Add($"other: {c.Endpoint} names {a.Tag}: {body[..Math.Min(300, body.Length)]}");
        }
        Same(before, await SnapshotAsync(a), wrong, "another organization");

        foreach (var c in calls)
        {
            using var r = await SendAsync(own, c with { IfMatch = c.IfMatch is null ? null : await CurrentAsync(own, c, a) });
            if ((int)r.StatusCode >= 400) wrong.Add($"own: {c.Endpoint} → {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}");
        }
        string.Join('\n', wrong).Should().BeEmpty();
    });

    /// <summary>The version a change starts from, as the web app reads it.</summary>
    private static async Task<string> CurrentAsync(AdminBrowser b, Call c, Org o)
    {
        if (!c.Url.EndsWith("/cards/MAIL", StringComparison.Ordinal)) return c.Url.Contains(o.Person.Id, StringComparison.Ordinal) ? o.Person.ETag : c.IfMatch!;
        var card = await b.GetJsonAsync<JsonElement>(c.Url);
        return card.GetProperty("card").GetProperty("value").GetProperty("etag").GetString()!;
    }

    /// <summary>Ids inside a request's body: the other organization's own things cannot be tied to them either.</summary>
    [Fact]
    public async Task Ids_of_another_organization_in_a_body_reach_nothing() => await WithOrgsAsync(async (a, b) =>
    {
        using var other = await fx.SignInAsync(b.Admin);
        var wrong = new List<string>();
        var before = await SnapshotAsync(a);
        var ids = new[] { a.Person.Id };
        var location = (await LocationsAsync(a.Tenant))[0].Id;
        foreach (var (verb, url, body) in new (string, string, object)[]
                 {
                     ("POST", "/api/users/bulk", new { action = "block", userIds = ids }),
                     ("POST", "/api/users/bulk", new { action = "delete", userIds = ids }),
                     ("POST", "/api/users/bulk", new { action = "restore", userIds = new[] { a.Deleted.Id } }),
                     ("POST", "/api/users/bulk", new { action = "assignLicense", userIds = ids, sku = "drive.standard" }),
                     ("POST", "/api/users/bulk", new { action = "changeDomain", userIds = ids, domain = b.Domain }),
                     ("POST", "/api/users/reset-passwords", new { userIds = ids }),
                     ("POST", "/api/users/priority", new { userIds = ids, add = true }),
                     ("POST", "/api/users", new { userNameLocalPart = "newcomer", domain = b.Domain, displayName = "Newcomer", orgUnitId = a.Unit.Id, managerId = a.Person.Id }),
                     ("POST", "/api/users", new { userNameLocalPart = "newcomer2", domain = a.Domain, displayName = "Newcomer" }),
                     ("POST", "/api/roles/assignments", new { role = "GROUPS_ADMIN", userId = a.Person.Id }),
                     ("POST", $"/api/org-units/{b.Unit.Id}/members", new { add = ids }),
                     ("POST", $"/api/org-units/{b.Unit.Id}/groups", new { add = new[] { a.Group.Id } }),
                     ("POST", $"/api/org-units/{b.Unit.Id}/admins", new { role = "GROUPS_ADMIN", userId = a.Person.Id }),
                     ("POST", "/api/org-units", new { name = "Below", parentId = a.Unit.Id }),
                     ("POST", "/api/migration/batches", new { connectionId = a.Connection.Id, name = "Theirs", workloads = new[] { "MAIL" }, users = new[] { new { source = "x@old.example", target = b.Person.Upn } } }),
                     ("POST", "/api/messages/state", new { ids = new[] { a.Post.Id }, read = true, favorite = true }),
                     ("PUT", "/api/settings/profile/themes/order", new { ids = new[] { a.Theme.Id } }),
                     ("PUT", "/api/health/network/locations", new { locations = new[] { new { id = location, name = "Ours", subnets = new[] { "10.2.0.0/16" } } } }),
                     ("POST", "/api/sites", new { name = "Ours", owners = ids }),
                     ("POST", "/api/settings/support-access/requests/" + a.AccessToApprove.Id + "/approve", new { }),
                 })
        {
            using var r = await other.SendAsync(new HttpMethod(verb), url, body);
            var text = await r.Content.ReadAsStringAsync();
            if (text.Contains(a.Tag, StringComparison.OrdinalIgnoreCase)) wrong.Add($"{verb} {url} names {a.Tag}: {text}");
            if (r.StatusCode != HttpStatusCode.Accepted) continue;
            var operation = JsonDocument.Parse(text).RootElement.GetProperty("id").GetString();
            for (var i = 0; ; i++)
            {
                var done = await other.GetJsonAsync<JsonElement>("/api/operations/" + operation);
                if (done.GetProperty("state").GetString() is not ("Queued" or "Running"))
                {
                    if (done.GetProperty("done").GetInt32() - done.GetProperty("failed").GetInt32() != 0) wrong.Add($"{verb} {url} {done}");
                    if (done.ToString().Contains(a.Tag, StringComparison.OrdinalIgnoreCase)) wrong.Add($"{verb} {url} names {a.Tag}: {done}");
                    break;
                }
                i.Should().BeLessThan(200);
                await Task.Delay(50);
            }
        }
        Same(before, await SnapshotAsync(a), wrong, "another organization");
        string.Join('\n', wrong).Should().BeEmpty();
    });

    private async Task<List<NetworkLocation>> LocationsAsync(string tenant)
    {
        List<NetworkLocation> all = [];
        await fx.RunJobAsync<BlueAdminDbContext>(async db => all = (await db.OrgPrefs.AsNoTracking().SingleAsync(x => x.TenantId == tenant)).NetworkLocations);
        return all;
    }

    /// <summary>Every list, search, page and export without an id: the owner finds their things, another organization never does.</summary>
    [Fact]
    public async Task Lists_searches_and_exports_hold_only_the_organizations_own() => await WithOrgsAsync(async (a, b) =>
    {
        using var own = await fx.SignInAsync(a.Admin);
        using var other = await fx.SignInAsync(b.Admin);
        var wrong = new List<string>();
        var found = new List<string>();
        foreach (var path in Endpoints(e => e.RoutePattern.Parameters.Count == 0).Where(e => e.StartsWith("GET ", StringComparison.Ordinal)).Select(e => e[4..]))
        {
            foreach (var query in new[] { "?period=D30", $"?period=D30&q={a.Tag}&search={a.Tag}" })
            {
                var theirs = await other.GetAsync(path + query);
                // The admin search repeats the text that was searched for.
                var text = (await theirs.Content.ReadAsStringAsync()).Replace($"\"query\":\"{a.Tag}\"", "", StringComparison.Ordinal);
                if (text.Contains(a.Tag, StringComparison.OrdinalIgnoreCase)) wrong.Add(path + query);
                if ((int)theirs.StatusCode >= 500) wrong.Add(path + query + " → " + (int)theirs.StatusCode);
                if ((await (await own.GetAsync(path + query)).Content.ReadAsStringAsync()).Contains(a.Tag, StringComparison.OrdinalIgnoreCase)) found.Add(path);
            }
        }
        string.Join('\n', wrong).Should().BeEmpty();
        // The check means something only where the owner's answer does carry their data.
        found.Distinct().Should().Contain(
        [
            "/api/users", "/api/users/export", "/api/users/deleted", "/api/users/deleted/export", "/api/users/guests", "/api/users/templates", "/api/users/filters", "/api/users/units", "/api/users/domains",
            "/api/groups", "/api/groups/export", "/api/groups/deleted", "/api/contacts", "/api/contacts/export", "/api/sites", "/api/roles", "/api/roles/export", "/api/org-units", "/api/domains",
            "/api/migration", "/api/apps", "/api/apps/blocked", "/api/apps/consent-requests", "/api/apps/permissions", "/api/billing/license-requests", "/api/billing/invoices", "/api/billing/invoices/export",
            "/api/support/requests", "/api/support/requests/export", "/api/support/suggestions", "/api/messages", "/api/notifications", "/api/health", "/api/health/network/locations",
            "/api/reports/messages", "/api/reports/messages/export", "/api/settings/profile", "/api/settings/profile/themes", "/api/settings/support-access", "/api/search",
        ]);
    });

    [Fact]
    public async Task A_products_launcher_shows_and_counts_only_the_members_own_organization() => await WithOrgsAsync(async (a, b) =>
    {
        using var client = new HttpClient(fx.Server.CreateHandler()) { BaseAddress = new Uri("https://localhost") };
        async Task<HttpResponseMessage> As(FakeUser user, HttpMethod method, string url, object? body = null)
        {
            var req = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", fx.BlueId.LauncherToken(user));
            return await client.SendAsync(req);
        }
        var shown = new { product = "MAIL", @event = "SHOWN" };
        (await (await As(a.Person, HttpMethod.Get, "/api/launcher/messages?product=MAIL")).Content.ReadAsStringAsync()).Should().Contain(a.Tag);
        (await (await As(b.Person, HttpMethod.Get, "/api/launcher/messages?product=MAIL")).Content.ReadAsStringAsync()).Should().Contain(b.Tag).And.NotContain(a.Tag);
        var url = $"/api/launcher/messages/{a.Showing.Id}/events";
        (await As(b.Person, HttpMethod.Post, url, shown)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var receipts = 0;
        Task CountAsync() => fx.RunJobAsync<BlueAdminDbContext>(async db => receipts = await db.OrgMessageReceipts.CountAsync(x => x.MessageId == a.Showing.Id));
        await CountAsync();
        receipts.Should().Be(0);
        (await As(a.Person, HttpMethod.Post, url, shown)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await CountAsync();
        receipts.Should().Be(1);
    });
}
