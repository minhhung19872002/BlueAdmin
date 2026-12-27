namespace BlueAdmin.Application.Security;

/// <summary>A navigation entry of the left rail (spec 6 layout). Shown only when the permission holds (computed on the server).</summary>
public sealed record NavItem(string Key, string Module, string Path, Permission Permission, bool InSimplifiedView, IReadOnlyList<NavItem> Children)
{
    /// <summary>Also shown to someone whose role covers only some organizational units (docs/11 M-146).</summary>
    public bool UnitScoped { get; init; }
}

public static class Navigation
{
    private static NavItem Leaf(string key, string module, string path, Permission p, bool simplified = true) => new(key, module, path, p, simplified, []);

    public static readonly IReadOnlyList<NavItem> Tree =
    [
        Leaf("home", "home", "/", Permission.AdminCenter),
        Leaf("recommendations", "home", "/recommendations", Permission.AdminCenter, false),
        new("users", "users", "/users", Permission.UsersRead, true,
        [
            Leaf("users.active", "users", "/users", Permission.UsersRead) with { UnitScoped = true },
            Leaf("users.guests", "users", "/users/guests", Permission.UsersRead, false),
            Leaf("users.contacts", "users", "/users/contacts", Permission.UsersRead, false),
            Leaf("users.deleted", "users", "/users/deleted", Permission.UsersRead),
        ]),
        new("teams", "groups", "/groups", Permission.GroupsRead, true,
        [
            Leaf("groups.active", "groups", "/groups", Permission.GroupsRead) with { UnitScoped = true },
            Leaf("groups.sharedMailboxes", "groups", "/groups/shared-mailboxes", Permission.GroupsRead, false),
            Leaf("groups.resources", "groups", "/groups/resources", Permission.GroupsRead, false),
            Leaf("groups.policies", "groups", "/groups/policies", Permission.GroupsRead, false),
            Leaf("groups.sites", "groups", "/groups/sites", Permission.GroupsRead, false),
            Leaf("groups.deleted", "groups", "/groups/deleted", Permission.GroupsWrite, false) with { UnitScoped = true },
        ]),
        new("roles", "roles", "/roles", Permission.RolesRead, false,
        [
            Leaf("roles.assignments", "roles", "/roles", Permission.RolesRead),
            Leaf("roles.orgUnits", "roles", "/roles/org-units", Permission.RolesRead),
        ]),
        new("billing", "billing", "/billing", Permission.BillingRead, true,
        [
            Leaf("billing.products", "billing", "/billing", Permission.BillingRead),
            Leaf("billing.marketplace", "billing", "/billing/marketplace", Permission.BillingRead, false),
            Leaf("billing.licenses", "billing", "/billing/licenses", Permission.BillingRead),
            Leaf("billing.bills", "billing", "/billing/bills", Permission.InvoicesRead, false),
            Leaf("billing.accounts", "billing", "/billing/accounts", Permission.InvoicesRead, false),
            Leaf("billing.notifications", "billing", "/billing/notifications", Permission.InvoicesRead, false),
        ]),
        new("setup", "setup", "/setup", Permission.DomainsRead, true,
        [
            Leaf("setup.guide", "setup", "/setup", Permission.DomainsRead),
            Leaf("setup.domains", "setup", "/setup/domains", Permission.DomainsRead),
            Leaf("setup.migration", "setup", "/setup/migration", Permission.ProductMail, false),
        ]),
        new("settings", "settings", "/settings", Permission.SettingsRead, true,
        [
            Leaf("settings.services", "settings", "/settings/services", Permission.SettingsRead),
            Leaf("settings.security", "settings", "/settings/security", Permission.SettingsRead, false),
            Leaf("settings.profile", "settings", "/settings/profile", Permission.SettingsRead),
            Leaf("settings.apps", "settings", "/settings/apps", Permission.AppsRead, false),
            Leaf("settings.addins", "settings", "/settings/addins", Permission.ProductOffice, false),
            Leaf("settings.crossTenant", "settings", "/settings/cross-tenant", Permission.SettingsRead, false),
            Leaf("settings.partners", "settings", "/settings/partners", Permission.RolesRead, false),
        ]),
        new("health", "health", "/health", Permission.HealthRead, true,
        [
            Leaf("health.service", "health", "/health", Permission.HealthRead),
            Leaf("health.directorySync", "health", "/health/directory-sync", Permission.DirectorySyncRead, false),
            Leaf("health.messages", "messages", "/messages", Permission.MessagesRead),
            Leaf("health.feedback", "health", "/health/feedback", Permission.FeedbackRead, false),
            Leaf("health.network", "health", "/health/network", Permission.HealthRead, false),
        ]),
        new("reports", "reports", "/reports", Permission.ReportsRead, false,
        [
            Leaf("reports.usage", "reports", "/reports", Permission.ReportsRead, false),
            Leaf("reports.adoption", "reports", "/reports/adoption", Permission.ReportsRead, false),
            Leaf("reports.messages", "messages", "/reports/messages", Permission.OrgMessagesRead, false),
            Leaf("reports.experience", "reports", "/reports/experience", Permission.ReportsRead, false),
            Leaf("reports.audit", "reports", "/reports/audit", Permission.AuditRead, false),
        ]),
        Leaf("support", "support", "/support", Permission.SupportRead),
        // docs/11 M-301: the security workspace (MFA coverage, failed sign-ins, policy changes).
        Leaf("security", "reports", "/security", Permission.ReportsRead, false),
        Leaf("admincenters", "home", "/admin-centers", Permission.AdminCenter, false),
        new("operator", "operator", "/operator", Permission.Operator, true,
        [
            Leaf("operator.overview", "operator", "/operator", Permission.Operator),
            Leaf("operator.support", "operator", "/operator/support", Permission.Operator),
            Leaf("operator.incidents", "operator", "/operator/incidents", Permission.Operator),
            Leaf("operator.posts", "operator", "/operator/posts", Permission.Operator),
            Leaf("operator.feedback", "operator", "/operator/feedback", Permission.Operator),
            Leaf("operator.catalog", "operator", "/operator/catalog", Permission.Operator),
        ]),
    ];

    /// <summary>The tree pruned to what <paramref name="roles"/> may see; a parent stays when one child stays.</summary>
    public static IReadOnlyList<NavItem> For(IReadOnlySet<string> roles, UnitScope? units = null) => Prune(Tree, roles, units);

    /// <summary><paramref name="items"/> without the entry <paramref name="key"/>; a parent left with no child goes too.</summary>
    public static IReadOnlyList<NavItem> Without(IReadOnlyList<NavItem> items, string key)
    {
        var result = new List<NavItem>();
        foreach (var item in items)
        {
            if (item.Key == key) continue;
            if (item.Children.Count == 0) { result.Add(item); continue; }
            var children = Without(item.Children, key);
            if (children.Count > 0) result.Add(item with { Children = children });
        }
        return result;
    }

    private static List<NavItem> Prune(IReadOnlyList<NavItem> items, IReadOnlySet<string> roles, UnitScope? units)
    {
        var result = new List<NavItem>();
        foreach (var item in items)
        {
            var children = Prune(item.Children, roles, units);
            if (item.Children.Count > 0 ? children.Count > 0 : PermissionMap.Has(roles, item.Permission) || item.UnitScoped && units?.Allows(item.Permission) == true)
            {
                result.Add(item with { Children = children });
            }
        }
        return result;
    }
}
