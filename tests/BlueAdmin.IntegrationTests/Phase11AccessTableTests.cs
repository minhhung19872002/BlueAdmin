using System.Net.Http.Headers;
using BlueAdmin.Application.Security;
using BlueAdmin.IntegrationTests.Fakes;
using BlueAdmin.IntegrationTests.Infrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.Extensions.DependencyInjection;

namespace BlueAdmin.IntegrationTests;

/// <summary>
/// Who may call what: every endpoint of the running app against a table written here from the spec (sections 5 and 6), the comparison
/// table and research in docs/, and Microsoft's descriptions of its admin roles. It does not read <see cref="PermissionMap"/>: a new endpoint
/// or a changed permission fails until it is stated below.
/// </summary>
[Collection(BlueAdminCollection.Name)]
public sealed class Phase11AccessTableTests(BlueAdminFixture fx)
{
    /// <summary>Short names of the roles in the table.</summary>
    private static readonly Dictionary<string, string> Roles = new()
    {
        ["GA"] = "GLOBAL_ADMIN", ["GR"] = "GLOBAL_READER", ["UA"] = "USER_ADMIN", ["HD"] = "HELPDESK_ADMIN", ["GP"] = "GROUPS_ADMIN", ["LA"] = "LICENSE_ADMIN",
        ["BA"] = "BILLING_ADMIN", ["DA"] = "DOMAIN_ADMIN", ["PR"] = "PRIVILEGED_ROLE_ADMIN", ["SEC"] = "SECURITY_ADMIN", ["COM"] = "COMPLIANCE_ADMIN",
        ["RR"] = "REPORTS_READER", ["SS"] = "SERVICE_SUPPORT_ADMIN", ["MC"] = "MESSAGE_CENTER_READER", ["MAIL"] = "MAIL_ADMIN", ["CHAT"] = "CHAT_ADMIN",
        ["DRIVE"] = "DRIVE_ADMIN", ["OFFICE"] = "OFFICE_ADMIN", ["SITE"] = "SITE_ADMIN", ["APP"] = "APP_ADMIN", ["OP"] = "PLATFORM_ADMIN",
        ["SR"] = "SECURITY_READER", ["AR"] = "AUDIT_READER", // BlueID 8.7: they only read
    };

    private const string AllAdmins = "GA GR UA HD GP LA BA DA PR SEC COM RR SS MC MAIL CHAT DRIVE OFFICE SITE APP SR AR";

    /// <summary>The roles of each kind of access, with where it is said.</summary>
    private static readonly Dictionary<string, string> Sets = new()
    {
        ["Anyone"] = "anonymous", // sign-in, probes and calls that carry their own proof (BlueID's events, a product's launcher token)
        ["Session"] = "session", // signing out: any session, not called here with one
        ["Everyone"] = AllAdmins + " OP nobody", // the person's own profile and preferences, and feedback to the operator
        ["Admins"] = AllAdmins + " OP", // the shell: home, search, own tasks and notifications (each answers by the caller's permissions)
        ["Global"] = "GA", // A-062, A-068, M-231, M-273: organization profile, support access, network locations, what everyone sees
        ["Operator"] = "OP", // spec 6.11: the platform's own area; a tenant's global admin is not an operator
        ["PeopleReaders"] = "GA GR UA HD LA GP SR", // spec 6.1
        ["PeopleWriters"] = "GA UA", // spec 6.1; Microsoft: User Administrator; M-273 for the organization's messages
        ["PasswordWriters"] = "GA HD", // BlueID 1.46: not USER_ADMIN, unlike Microsoft
        ["GroupReaders"] = "GA GR UA HD GP SR", // spec 6.3, A-027 (spaces are read with groups)
        ["GroupWriters"] = "GA UA GP", // spec 6.3; Microsoft: Groups and User Administrator
        ["MailWriters"] = "GA UA MAIL", // A-019, A-018: contacts and resource accounts
        ["SpaceWriters"] = "GA DRIVE", // A-027
        ["MailAdmins"] = "GA MAIL", // A-053
        ["OfficeAdmins"] = "GA OFFICE", // M-203, M-204: add-ins of BlueOffice
        ["RoleReaders"] = "GA GR PR UA SR", // spec 6.4
        ["RoleWriters"] = "GA PR", // spec 6.4, 10: a user admin assigns no roles; Microsoft: Privileged Role Administrator
        ["UnitWriters"] = "GA PR", // A-032; BlueID directory.org_units.write is not a USER_ADMIN's
        ["LicenceReaders"] = "GA GR BA LA UA", // spec 6.5
        ["LicenceWriters"] = "GA UA LA", // spec 6.5; Microsoft: License and User Administrator
        ["Buyers"] = "GA BA", // A-042, A-044, A-047
        ["InvoiceReaders"] = "GA GR BA", // A-044
        ["PolicyWriters"] = "GA SEC", // BlueID policies.write: A-023, A-061, A-063, A-064, A-067
        ["DomainReaders"] = "GA GR DA", // spec 6.6
        ["DomainWriters"] = "GA DA", // spec 6.6; Microsoft: Domain Name Administrator
        ["AppReaders"] = "GA GR APP SEC SR", // A-066
        ["AppWriters"] = "GA APP", // A-066
        ["SettingReaders"] = "GA GR APP SEC MAIL CHAT DRIVE OFFICE SITE SR", // spec 6.7; writing a product's settings is checked per product
        ["SyncReaders"] = "GA GR SEC SR", // A-069
        ["HealthReaders"] = "GA GR UA HD GP LA BA DA PR SEC COM RR SS MC MAIL CHAT DRIVE OFFICE SITE", // spec 6.8, research A-070
        ["MessageReaders"] = "GA GR UA HD GP LA BA DA SEC SS MC MAIL CHAT DRIVE OFFICE SITE", // research A-071: not COM, PR, RR
        ["FeedbackReaders"] = "GA GR SS", // A-103
        ["SupportReaders"] = "GA GR SS HD BA", // spec 6.10
        ["SupportWriters"] = "GA SS HD BA", // spec 6.10; a reader opens nothing
        ["ReportReaders"] = "GA GR RR MAIL CHAT DRIVE OFFICE SITE", // spec 6.9; Microsoft: Reports Reader and the product admins
        ["OrgMessageReaders"] = "GA GR UA", // M-273
        ["AuditReaders"] = "GA GR COM SEC SR AR", // spec 6.9
    };

    /// <summary>
    /// "VERB path = set", then after "+" the roles that also get in when they cover only some organizational units (M-144, M-146: their
    /// people and groups, never anything of the whole organization).
    /// </summary>
    private const string Table = """
        GET /api/addins = OfficeAdmins
        POST /api/addins = OfficeAdmins
        POST /api/addins/manifest = OfficeAdmins
        PATCH /api/addins/{id} = OfficeAdmins
        DELETE /api/addins/{id} = OfficeAdmins

        GET /api/api-access = Admins

        GET /api/apps = AppReaders
        POST /api/apps/saml = AppWriters
        PUT /api/apps/saml/{id} = AppWriters
        DELETE /api/apps/saml/{id} = AppWriters
        PUT /api/apps/oidc/{id}/assignment-required = AppWriters
        GET /api/apps/{appId}/assignments = AppReaders
        POST /api/apps/{appId}/assignments = AppWriters
        GET /api/apps/permissions = AppReaders
        POST /api/apps/consents = AppWriters
        DELETE /api/apps/consents/{id} = AppWriters
        GET /api/apps/catalog = AppReaders
        GET /api/apps/{appId}/listing = AppReaders
        PUT /api/apps/{appId}/listing = AppWriters
        GET /api/apps/blocked = AppReaders
        POST /api/apps/blocked = AppWriters
        DELETE /api/apps/blocked/{applicationId} = AppWriters
        GET /api/apps/consent-requests = AppReaders
        POST /api/apps/consent-requests/{id}/approve = AppWriters
        POST /api/apps/consent-requests/{id}/deny = AppWriters
        POST /api/apps/external = AppWriters
        DELETE /api/apps/external/{id} = AppWriters
        PUT /api/apps/{appId}/provisioning = AppWriters
        DELETE /api/apps/{appId}/provisioning = AppWriters
        POST /api/apps/saml-certificate/rotate = AppWriters
        DELETE /api/apps/assignments/{id} = AppWriters

        GET /api/billing = LicenceReaders
        GET /api/billing/auto-claim = LicenceReaders
        PUT /api/billing/auto-claim = PolicyWriters
        GET /api/billing/licenses/export = LicenceReaders
        GET /api/billing/license-errors = LicenceReaders
        GET /api/billing/license-requests = LicenceReaders
        GET /api/billing/license-request-process = LicenceReaders
        PUT /api/billing/license-request-process = PolicyWriters
        POST /api/billing/license-requests/{id}/approve = LicenceWriters
        POST /api/billing/license-requests/{id}/deny = LicenceWriters
        POST /api/billing/license-requests/{id}/share = LicenceWriters
        POST /api/billing/purchase-requests = Buyers

        GET /api/billing/account = InvoiceReaders
        GET /api/billing/invoices = InvoiceReaders
        GET /api/billing/invoices/export = InvoiceReaders
        GET /api/billing/invoices/{id}/document = InvoiceReaders
        GET /api/billing/notifications = InvoiceReaders
        PUT /api/billing/notifications = Buyers
        POST /api/billing/portal = Buyers
        POST /api/billing/invoices/{id}/pay = Buyers
        GET /api/billing/payment-methods = InvoiceReaders
        POST /api/billing/payment-methods/{id}/default = Buyers
        DELETE /api/billing/payment-methods/{id} = Buyers
        GET /api/billing/recurring = InvoiceReaders
        PATCH /api/billing/recurring/{sku} = Buyers
        GET /api/billing/prices = InvoiceReaders
        POST /api/billing/checkout = Buyers
        GET /api/billing/invoice-delivery = InvoiceReaders
        PUT /api/billing/invoice-delivery = Buyers

        GET /api/domains = DomainReaders
        POST /api/domains = DomainWriters
        POST /api/domains/{domain}/verify = DomainWriters
        PATCH /api/domains/{domain} = DomainWriters
        POST /api/domains/{domain}/default = DomainWriters
        POST /api/domains/{domain}/fallback = DomainWriters
        POST /api/domains/platform = DomainWriters
        GET /api/domains/{domain}/usage = DomainReaders
        DELETE /api/domains/{domain} = DomainWriters
        GET /api/domains/{domain}/records = DomainReaders
        GET /api/domains/{domain}/records.txt = DomainReaders

        GET /api/setup = DomainReaders

        GET /api/contacts = PeopleReaders
        GET /api/contacts/export = PeopleReaders
        GET /api/contacts/import/template = MailWriters
        POST /api/contacts/import = MailWriters
        GET /api/contacts/{id} = PeopleReaders
        POST /api/contacts = MailWriters
        PATCH /api/contacts/{id} = MailWriters
        DELETE /api/contacts/{id} = MailWriters

        GET /api/groups = GroupReaders + UA GP
        GET /api/groups/export = GroupReaders + UA GP
        GET /api/groups/policy = GroupReaders
        PUT /api/groups/policy = PolicyWriters
        GET /api/groups/ownerless-policy = GroupReaders
        PUT /api/groups/ownerless-policy = PolicyWriters
        POST /api/groups/ownerless-policy/notify = PolicyWriters
        GET /api/groups/{id}/expiration = GroupReaders + UA GP
        GET /api/groups/{id}/mail = GroupReaders
        PATCH /api/groups/{id}/mail = GroupWriters
        GET /api/groups/{id}/parts = GroupReaders
        POST /api/groups/{id}/renew = GroupWriters + UA GP
        GET /api/groups/{id} = GroupReaders + UA GP
        POST /api/groups = GroupWriters + UA GP
        GET /api/groups/units = GroupWriters + UA GP
        PATCH /api/groups/{id} = GroupWriters + UA GP
        POST /api/groups/{id}/aliases = GroupWriters + UA GP
        DELETE /api/groups/{id}/aliases/{address} = GroupWriters + UA GP
        DELETE /api/groups/{id} = GroupWriters + UA GP
        GET /api/groups/deleted = GroupWriters + UA GP
        POST /api/groups/{id}/restore = GroupWriters + UA GP
        DELETE /api/groups/{id}/permanent = GroupWriters + UA GP
        POST /api/groups/{id}/owners = GroupWriters + UA GP
        DELETE /api/groups/{id}/owners/{userId} = GroupWriters + UA GP
        POST /api/groups/{id}/licenses = LicenceWriters
        PUT /api/groups/{id}/licenses/{sku} = LicenceWriters
        DELETE /api/groups/{id}/licenses/{sku} = LicenceWriters
        POST /api/groups/{id}/members = GroupWriters + UA GP
        DELETE /api/groups/{id}/members/{memberId} = GroupWriters + UA GP

        POST /api/resources = MailWriters

        GET /api/roles = RoleReaders
        GET /api/roles/export = RoleReaders
        POST /api/roles/assignments = RoleWriters
        DELETE /api/roles/assignments/{id} = RoleWriters
        GET /api/partners = RoleReaders
        POST /api/partners/invitations/look = RoleWriters
        POST /api/partners/invitations/accept = RoleWriters
        POST /api/partners/invitations/decline = RoleWriters
        DELETE /api/partners/{id}/roles/{role} = RoleWriters
        POST /api/partners/{id}/end = RoleWriters
        POST /api/partners/customers/invitations = RoleWriters
        DELETE /api/partners/customers/invitations/{id} = RoleWriters
        PUT /api/partners/customers/{id}/people = RoleWriters
        POST /api/partners/customers/{id}/end = RoleWriters
        POST /api/roles/product-assignments = RoleWriters
        POST /api/roles/product-assignments/remove = RoleWriters

        GET /api/health/directory-sync = SyncReaders
        GET /api/health/feedback = FeedbackReaders
        GET /api/health/feedback/export = FeedbackReaders
        GET /api/health/feedback/nps = FeedbackReaders
        GET /api/health = HealthReaders
        GET /api/health/incidents/{id:guid} = HealthReaders
        PUT /api/health/incidents/{id:guid}/watch = HealthReaders
        GET /api/health/network/locations = HealthReaders
        GET /api/health/network/quality = HealthReaders
        GET /api/health/network/test = HealthReaders
        GET /api/health/network/test/download = HealthReaders
        POST /api/health/network/test/upload = HealthReaders
        PUT /api/health/network/locations = Global

        GET /api/messages = MessageReaders
        GET /api/messages/{id:guid} = MessageReaders
        PUT /api/messages/{id:guid}/feedback = MessageReaders
        POST /api/messages/state = MessageReaders
        POST /api/messages/{id:guid}/share = MessageReaders
        GET /api/messages/prefs = MessageReaders
        PUT /api/messages/prefs = MessageReaders

        GET /api/support/requests = SupportReaders
        GET /api/support/requests/export = SupportReaders
        POST /api/support/requests = SupportWriters
        GET /api/support/requests/{id:guid} = SupportReaders
        POST /api/support/requests/{id:guid}/messages = SupportWriters
        POST /api/support/requests/{id:guid}/nudge = SupportWriters
        POST /api/support/requests/{id:guid}/close = SupportWriters
        POST /api/support/requests/{id:guid}/attachments = SupportWriters
        GET /api/support/requests/{id:guid}/attachments/{attachmentId:guid} = SupportReaders
        GET /api/support/suggestions = SupportReaders

        POST /api/feedback = Everyone + UA HD GP

        GET /api/operator/overview = Operator
        PUT /api/operator/tenants/{id}/slug = Operator
        GET /api/operator/admin-feedback = Operator
        GET /api/operator/catalog-reviews = Operator
        POST /api/operator/catalog-reviews/{applicationId}/approve = Operator
        POST /api/operator/catalog-reviews/{applicationId}/reject = Operator
        GET /api/operator/support = Operator
        GET /api/operator/support/{id:guid} = Operator
        PATCH /api/operator/support/{id:guid} = Operator
        POST /api/operator/support/{id:guid}/messages = Operator
        POST /api/operator/support/{id:guid}/attachments = Operator
        GET /api/operator/support/{id:guid}/attachments/{attachmentId:guid} = Operator
        POST /api/operator/support/{id:guid}/support-session = Operator
        GET /api/operator/support/{id:guid}/session-requests = Operator
        POST /api/operator/support/{id:guid}/session-requests/{sessionRequestId}/start = Operator
        GET /api/operator/incidents = Operator
        GET /api/operator/incidents/{id:guid} = Operator
        POST /api/operator/incidents = Operator
        POST /api/operator/incidents/{id:guid}/updates = Operator
        GET /api/operator/posts = Operator
        POST /api/operator/posts = Operator
        PUT /api/operator/posts/{id:guid} = Operator
        DELETE /api/operator/posts/{id:guid} = Operator

        GET /api/launcher/tiles = Anyone
        GET /api/launcher/messages = Anyone
        POST /api/launcher/messages/{id:guid}/events = Anyone

        GET /api/me = Everyone + UA HD GP
        PUT /api/me/prefs = Everyone + UA HD GP

        GET /api/audit/actions = AuditReaders
        GET /api/audit/verify = AuditReaders

        GET /api/migration = MailAdmins
        GET /api/migration/connections/{id} = MailAdmins
        POST /api/migration/connections = MailAdmins
        PATCH /api/migration/connections/{id} = MailAdmins
        DELETE /api/migration/connections/{id} = MailAdmins
        DELETE /api/migration/connections/{id}/secret = MailAdmins
        POST /api/migration/connections/{id}/check = MailAdmins
        GET /api/migration/batches/{id} = MailAdmins
        POST /api/migration/batches = MailAdmins
        POST /api/migration/batches/{id}/run = MailAdmins
        POST /api/migration/batches/{id}/cancel = MailAdmins
        DELETE /api/migration/batches/{id} = MailAdmins
        GET /api/migration/batches/{id}/jobs/{jobId}/errors.csv = MailAdmins

        GET /api/openapi.json = Admins

        GET /api/reports/messages = OrgMessageReaders
        GET /api/reports/messages/activity = OrgMessageReaders
        GET /api/reports/messages/export = OrgMessageReaders
        GET /api/reports/messages/{id:guid}/activity = OrgMessageReaders
        POST /api/reports/messages = PeopleWriters
        PUT /api/reports/messages/{id:guid} = PeopleWriters
        POST /api/reports/messages/{id:guid}/submit = PeopleWriters
        POST /api/reports/messages/{id:guid}/approve = Global
        POST /api/reports/messages/{id:guid}/reject = Global
        POST /api/reports/messages/{id:guid}/cancel = PeopleWriters
        DELETE /api/reports/messages/{id:guid} = PeopleWriters

        GET /api/org-units = RoleReaders
        GET /api/org-units/{id} = RoleReaders
        POST /api/org-units = UnitWriters
        PATCH /api/org-units/{id} = UnitWriters
        DELETE /api/org-units/{id} = UnitWriters
        POST /api/org-units/{id}/members = PeopleWriters
        POST /api/org-units/{id}/groups = GroupWriters
        POST /api/org-units/{id}/admins = RoleWriters

        GET /api/users/{id}/cards/{product} = PeopleReaders
        PATCH /api/users/{id}/cards/{product} = PeopleReaders
        GET /api/users/{id}/offboarding = PeopleWriters
        POST /api/users/{id}/offboarding/preview = PeopleWriters
        POST /api/users/{id}/offboarding = PeopleWriters

        GET /api/settings/cross-tenant = SettingReaders
        PUT /api/settings/cross-tenant = PolicyWriters
        DELETE /api/settings/cross-tenant/partners/{partnerTenantId} = PolicyWriters
        GET /api/settings/notification-sender = SettingReaders
        PUT /api/settings/notification-sender = Global
        POST /api/settings/notification-sender/test = Global
        GET /api/settings/idle-timeout = SettingReaders
        PUT /api/settings/idle-timeout = PolicyWriters
        GET /api/settings/support-access = SettingReaders
        PUT /api/settings/support-access = Global
        POST /api/settings/support-access/requests/{id}/approve = Global
        POST /api/settings/support-access/requests/{id}/deny = Global
        GET /api/settings/services = SettingReaders
        GET /api/settings/services/{product} = SettingReaders
        PATCH /api/settings/services/{product} = SettingReaders
        GET /api/settings/security = SettingReaders
        PUT /api/settings/security/blueid/{kind} = PolicyWriters
        GET /api/settings/profile = SettingReaders
        PATCH /api/settings/profile/organization = Global
        PUT /api/settings/profile/branding = Global
        PUT /api/settings/profile/branding/{kind} = Global
        DELETE /api/settings/profile/branding/{kind} = Global
        GET /api/settings/profile/themes = SettingReaders
        POST /api/settings/profile/themes = Global
        PUT /api/settings/profile/themes/{id} = Global
        DELETE /api/settings/profile/themes/{id} = Global
        PUT /api/settings/profile/themes/order = Global
        PUT /api/settings/profile/themes/{id}/{kind} = Global
        DELETE /api/settings/profile/themes/{id}/{kind} = Global
        PUT /api/settings/profile/prefs = Global

        GET /api/reports = ReportReaders
        GET /api/reports/active-users = ReportReaders
        GET /api/reports/active-users/details = ReportReaders
        GET /api/reports/active-users/details.csv = ReportReaders
        GET /api/reports/group-activity = ReportReaders
        GET /api/reports/group-activity.csv = ReportReaders
        GET /api/reports/adoption = ReportReaders
        GET /api/reports/adoption/history = ReportReaders
        GET /api/reports/adoption/{category} = ReportReaders
        GET /api/reports/monthly-active-users = ReportReaders
        GET /api/reports/{product}/{name} = ReportReaders
        GET /api/reports/{product}/{name}.csv = ReportReaders

        GET /api/home = Admins
        GET /api/admin-centers = Admins
        GET /api/search = Admins + UA HD GP
        GET /api/notifications = Admins + UA HD GP
        GET /api/notifications/push = Admins + UA HD GP
        POST /api/notifications/push = Admins + UA HD GP
        POST /api/notifications/push/remove = Admins + UA HD GP

        GET /api/audit/search = AuditReaders
        GET /api/audit/search/export.csv = AuditReaders

        GET /api/sites = GroupReaders
        GET /api/sites/deleted = GroupReaders
        GET /api/sites/{id} = GroupReaders
        POST /api/sites/{id}/restore = SpaceWriters
        POST /api/sites/{id}/purge = SpaceWriters
        POST /api/sites = SpaceWriters
        PATCH /api/sites/{id} = SpaceWriters
        DELETE /api/sites/{id} = SpaceWriters

        GET /api/users = PeopleReaders + UA HD GP
        GET /api/users/export = PeopleReaders + UA HD GP
        GET /api/users/guests = PeopleReaders
        POST /api/users/guests/invitations = PeopleWriters
        POST /api/users/guests/{id}/review = PeopleWriters
        GET /api/users/deleted = PeopleWriters
        GET /api/users/deleted/export = PeopleWriters
        POST /api/users/{id}/restore = PeopleWriters
        DELETE /api/users/{id}/permanent = PeopleWriters
        GET /api/users/capabilities = PeopleReaders + UA HD GP
        GET /api/users/templates = PeopleReaders
        POST /api/users/templates = PeopleWriters
        PUT /api/users/templates/{id:guid} = PeopleWriters
        DELETE /api/users/templates/{id:guid} = PeopleWriters
        GET /api/users/priority = PeopleReaders
        POST /api/users/priority = GroupWriters
        GET /api/users/filters = PeopleReaders
        POST /api/users/filters = PeopleWriters
        PUT /api/users/filters/{id:guid} = PeopleWriters
        DELETE /api/users/filters/{id:guid} = PeopleWriters
        GET /api/users/license-options = PeopleReaders + UA HD GP
        GET /api/users/units = PeopleWriters + UA
        GET /api/users/domains = PeopleReaders + UA HD GP
        GET /api/users/{id}/usage = ReportReaders
        GET /api/users/{id} = PeopleReaders + UA HD GP
        GET /api/users/{id}/provisioning = PeopleReaders
        POST /api/users = PeopleWriters + UA
        PATCH /api/users/{id} = PeopleWriters + UA
        DELETE /api/users/{id} = PeopleWriters + UA
        GET /api/users/{id}/photo = PeopleReaders + UA HD GP
        PUT /api/users/{id}/photo = PeopleWriters + UA
        DELETE /api/users/{id}/photo = PeopleWriters + UA
        POST /api/users/{id}/block = PeopleWriters + UA
        POST /api/users/{id}/unblock = PeopleWriters + UA
        POST /api/users/{id}/revoke-sessions = PasswordWriters + HD
        POST /api/users/{id}/sign-in-info = PeopleWriters + UA
        POST /api/users/{id}/reset-mfa = PasswordWriters + HD
        POST /api/users/{id}/rename = PeopleWriters + UA
        POST /api/users/{id}/aliases = PeopleWriters + UA
        DELETE /api/users/{id}/aliases/{address} = PeopleWriters + UA
        POST /api/users/reset-passwords = PasswordWriters + HD
        POST /api/users/{id}/reset-password = PasswordWriters + HD
        POST /api/users/{id}/licenses = LicenceWriters
        PUT /api/users/{id}/licenses/{sku} = LicenceWriters
        DELETE /api/users/{id}/licenses/{sku} = LicenceWriters
        POST /api/users/bulk = PeopleReaders + UA HD GP
        GET /api/users/import/template = PeopleWriters
        POST /api/users/import/validate = PeopleWriters
        POST /api/users/import = PeopleWriters

        GET /api/operations/{id:guid} = Admins + UA HD GP
        GET /api/operations/{id:guid}/results.csv = Admins + UA HD GP

        GET /signin = Anyone
        GET /signout-callback-oidc = Anyone
        GET /partner/{id:guid} = Anyone
        POST /blueid/backchannel-logout = Anyone
        POST /blueid/events = Anyone
        GET /healthz = Anyone
        POST /api/session/signout = Session
        POST /api/session/leave-partner = Session
        """;

    private sealed record Row(string Verb, string Path, HashSet<string> Allowed);

    private static List<Row> Rows() => Table.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(line =>
    {
        var (left, right) = (line.Split(" = ")[0], line.Split(" = ")[1].Split(" + "));
        var allowed = Sets[right[0].Trim()].Split(' ').ToHashSet(StringComparer.Ordinal);
        if (right.Length > 1) allowed.UnionWith(right[1].Split(' ').Select(r => "unit " + r));
        return new Row(left.Split(' ')[0], left.Split(' ')[1], allowed);
    }).ToList();

    private static string Path(RouteEndpoint e) => "/" + e.RoutePattern.RawText!.TrimStart('/');

    private static bool IsShell(RouteEndpoint e) => e.DisplayName?.StartsWith("Fallback", StringComparison.Ordinal) == true;

    private List<(string Verb, RouteEndpoint Endpoint)> Endpoints() => fx.App.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
        .Where(e => !IsShell(e))
        .SelectMany(e => (e.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods ?? ["GET"]).Select(m => (m, e))).ToList();

    private static string Url(RouteEndpoint e) => "/" + string.Join('/', e.RoutePattern.PathSegments.Select(s => string.Concat(s.Parts.Select(p => p switch
    {
        RoutePatternLiteralPart l => l.Content,
        RoutePatternSeparatorPart sep => sep.Content,
        RoutePatternParameterPart q when q.ParameterPolicies.Any(x => x.Content is "guid") => "3f2504e0-4f89-41d3-9a0c-0305e82c3301",
        _ => "x1",
    }))));

    private HttpClient Script(string token)
    {
        var c = new HttpClient(fx.Server.CreateHandler()) { BaseAddress = new Uri("https://localhost") };
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    [Fact]
    public void Every_endpoint_is_in_the_table_and_the_table_names_nothing_else()
    {
        var rows = Rows().Select(r => r.Verb + " " + r.Path).ToList();
        rows.Should().OnlyHaveUniqueItems();
        Endpoints().Select(e => e.Verb + " " + Path(e.Endpoint)).Should().BeEquivalentTo(rows, "whoever adds an endpoint states here who may call it");
        AdminRoles.Known.Should().BeEquivalentTo(Roles.Values, "a new role is placed in the table too");
    }

    /// <summary>Each caller asks for every endpoint; the request stops after the checks and before the action, so nothing happens.</summary>
    [Fact]
    public async Task Each_role_reaches_exactly_the_endpoints_the_table_gives_it()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var tenant = "tenant-" + tag;
        var data = fx.BlueId.Data;
        data.AddTenant(tenant, "Access", tag + ".test");
        var unit = new FakeOrgUnit { TenantId = tenant, Name = "Unit " + tag };
        data.OrgUnits[unit.Id] = unit;
        FakeUser Person(string name, params string[] roles) => data.AddUser(tenant, $"{name.Replace(' ', '-').ToLowerInvariant()}@{tag}.test", name, roles);
        var wrong = new List<string>();
        var rows = Rows().ToDictionary(r => r.Verb + " " + r.Path, r => r.Allowed);
        var endpoints = Endpoints().Where(e => rows.TryGetValue(e.Verb + " " + Path(e.Endpoint), out var who) && !who.Overlaps(["anonymous", "session"])).ToList();
        endpoints.Should().HaveCountGreaterThan(250);

        async Task CheckAsync(string caller, HttpClient client, string? csrf, string? who, bool script = false)
        {
            foreach (var (verb, e) in endpoints)
            {
                var req = new HttpRequestMessage(new HttpMethod(verb), Url(e));
                req.Headers.Add(StopBeforeTheAction.Header, "1");
                if (csrf is not null) req.Headers.Add("X-BA-CSRF", csrf);
                // An upload matches its route only with a form.
                if (e.Metadata.GetMetadata<IAcceptsMetadata>()?.ContentTypes.Contains("multipart/form-data") == true)
                    req.Content = new MultipartFormDataContent { { new ByteArrayContent([1]), "file", "a.txt" } };
                using var r = await client.SendAsync(req);
                var expected = who is null ? 401 : rows[verb + " " + Path(e)].Contains(who) ? StopBeforeTheAction.Status : 403;
                if ((int)r.StatusCode == expected) continue;
                var body = await r.Content.ReadAsStringAsync();
                // Without a session a write is refused for its missing CSRF token first.
                if (who is null && !script && (int)r.StatusCode == 403 && body.Contains("csrf_failed", StringComparison.Ordinal)) continue;
                wrong.Add($"{caller}: {verb} {Path(e)} answered {(int)r.StatusCode}, expected {expected} {body}");
            }
        }

        async Task SignedInAsync(string caller, FakeUser user, string who)
        {
            using var browser = await fx.SignInAsync(user);
            await CheckAsync(caller, browser.Client, browser.Csrf, who);
        }

        try
        {
            foreach (var (name, role) in Roles) await SignedInAsync(role, Person(role, role), name);
            await SignedInAsync("no role", Person("nobody"), "nobody");
            foreach (var role in new[] { "UA", "HD", "GP" })
            {
                var admin = Person("unit " + role);
                admin.ScopedAdminRoles.Add((Roles[role], unit.Id));
                await SignedInAsync("unit " + role, admin, "unit " + role);
            }

            using (var anonymous = fx.Anonymous()) await CheckAsync("anonymous", anonymous.Client, null, null);

            // A script has what the person has, no more and no less, and only with a token made for it.
            foreach (var name in new[] { "GA", "GR", "HD", "OP" })
            {
                using var script = Script(fx.BlueId.ScriptToken(Person("script " + name, Roles[name])));
                await CheckAsync("script " + name, script, null, name, script: true);
            }
            using (var plain = Script(fx.BlueId.ScriptToken(Person("script nobody")))) await CheckAsync("script no role", plain, null, "nobody", script: true);
            var global = Person("script wrong", Roles["GA"]);
            foreach (var (what, token) in new[]
                     {
                         ("another client's token", fx.BlueId.ScriptToken(global, clientId: "bluemail-web")),
                         ("a token of another scope", fx.BlueId.ScriptToken(global, scope: "launcher.read")),
                         ("an app's token", fx.BlueId.ScriptToken(global, idtyp: "app")),
                         ("a launcher token", fx.BlueId.LauncherToken(global)),
                     })
            {
                using var refused = Script(token);
                await CheckAsync(what, refused, null, null, script: true);
            }
        }
        finally
        {
            foreach (var u in data.Users.Values.Where(u => u.TenantId == tenant).ToList()) data.Users.TryRemove(u.Id, out _);
            data.OrgUnits.TryRemove(unit.Id, out _);
            data.Tenants.TryRemove(tenant, out _);
        }
        string.Join('\n', wrong).Should().BeEmpty();
    }

    /// <summary>
    /// Endpoints whose permission depends on what is asked (the product, the action, the fields): the second check is inside, so these are
    /// real calls, made so that they fail after it (no version, an unknown license, oneself) or change only this test's own person.
    /// </summary>
    [Fact]
    public async Task What_depends_on_the_request_is_checked_too()
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var tenant = "tenant-" + tag;
        var data = fx.BlueId.Data;
        data.AddTenant(tenant, "Access", tag + ".test");
        var unit = new FakeOrgUnit { TenantId = tenant, Name = "Unit " + tag };
        data.OrgUnits[unit.Id] = unit;
        var target = data.AddUser(tenant, $"target@{tag}.test", "Target");
        target.OrgUnitId = unit.Id;
        var values = new { values = new { quotaGb = 1 } };
        object Bulk(string action, string self) => new { action, userIds = new[] { action is "restore" ? "nobody" : self }, sku = "no.such", fromSku = "no.such2", domain = "no.such" };
        (string What, string Verb, string Url, Func<string, object> Body, string Allowed)[] cases =
        [
            ("a mail card", "PATCH", $"/api/users/{target.Id}/cards/MAIL", _ => values, "GA UA HD+MAIL"), // spec 6.2.4: or the product's own admin
            ("a chat card", "PATCH", $"/api/users/{target.Id}/cards/CHAT", _ => values, "GA UA"),
            ("mail settings", "PATCH", "/api/settings/services/MAIL", _ => values, "GA MAIL HD+MAIL"), // spec 6.7
            ("drive settings", "PATCH", "/api/settings/services/DRIVE", _ => values, "GA"), // BlueDrive itself still refuses its own admin role (P-DRIVE-20); then "GA DRIVE"
            ("licences in bulk", "POST", "/api/users/bulk", id => Bulk("assignLicense", id), "GA UA LA"),
            ("licences taken in bulk", "POST", "/api/users/bulk", id => Bulk("removeLicense", id), "GA UA LA"),
            ("licences replaced in bulk", "POST", "/api/users/bulk", id => Bulk("replaceLicense", id), "GA UA LA"),
            ("a bulk delete", "POST", "/api/users/bulk", id => Bulk("delete", id), "GA UA unit-UA"),
            ("a bulk block", "POST", "/api/users/bulk", id => Bulk("block", id), "GA UA unit-UA"),
            ("a bulk restore", "POST", "/api/users/bulk", id => Bulk("restore", id), "GA UA"),
            ("a bulk domain change", "POST", "/api/users/bulk", id => Bulk("changeDomain", id), "GA UA"),
            ("a new admin", "POST", "/api/users", _ => new { userNameLocalPart = "n" + Guid.NewGuid().ToString("N")[..8], domain = tag + ".test", displayName = "New", roles = new[] { "HELPDESK_ADMIN" } }, "GA"), // spec 10
            ("sessions ended when someone leaves", "POST", $"/api/users/{target.Id}/offboarding/preview", _ => new { directory = new[] { "revokeSessions" } }, "GA"), // BlueID 1.46
        ];
        var wrong = new List<string>();
        try
        {
            foreach (var who in new[] { "GA", "GR", "UA", "HD", "GP", "LA", "SEC", "APP", "MAIL", "CHAT", "DRIVE", "HD+MAIL", "unit-UA", "unit-HD" })
            {
                var inUnit = who.StartsWith("unit-", StringComparison.Ordinal);
                var roles = who.Replace("unit-", "", StringComparison.Ordinal).Split('+').Select(r => Roles[r]).ToArray();
                var user = data.AddUser(tenant, $"{who.Replace('+', '-').ToLowerInvariant()}@{tag}.test", who, inUnit ? [] : roles);
                if (inUnit) user.ScopedAdminRoles.Add((roles[0], unit.Id));
                using var b = await fx.SignInAsync(user);
                foreach (var c in cases)
                {
                    using var r = await b.SendAsync(new HttpMethod(c.Verb), c.Url, c.Body(user.Id), c.Url.Contains("/settings/", StringComparison.Ordinal) ? "\"stale\"" : null);
                    var allowed = c.Allowed.Split(' ').Contains(who);
                    if (((int)r.StatusCode == 403) == allowed || (int)r.StatusCode is 401 or >= 500)
                        wrong.Add($"{who}: {c.What} → {(int)r.StatusCode} {await r.Content.ReadAsStringAsync()}, expected {(allowed ? "to pass the check" : "403")}");
                }
            }
        }
        finally
        {
            foreach (var u in data.Users.Values.Where(u => u.TenantId == tenant).ToList()) data.Users.TryRemove(u.Id, out _);
            data.OrgUnits.TryRemove(unit.Id, out _);
            data.Tenants.TryRemove(tenant, out _);
        }
        string.Join('\n', wrong).Should().BeEmpty();
    }
}
