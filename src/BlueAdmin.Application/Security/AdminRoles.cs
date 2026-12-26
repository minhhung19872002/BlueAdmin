namespace BlueAdmin.Application.Security;

/// <summary>
/// Admin role codes BlueAdmin understands. They come from BlueID (claim <c>bid_admin_roles</c>, request B-05) — BlueAdmin never
/// infers a role. Product-registered roles are the <c>adminRoles</c> codes of BlueID contract 3.1 (e.g. MAIL_ADMIN).
/// Unknown codes are kept and ignored for permissions (BlueID contract section 1 rule 2).
/// </summary>
public static class AdminRoles
{
    public const string GlobalAdmin = "GLOBAL_ADMIN";
    public const string GlobalReader = "GLOBAL_READER";
    public const string UserAdmin = "USER_ADMIN";
    public const string HelpdeskAdmin = "HELPDESK_ADMIN";
    public const string GroupsAdmin = "GROUPS_ADMIN";
    public const string LicenseAdmin = "LICENSE_ADMIN";
    public const string BillingAdmin = "BILLING_ADMIN";
    public const string DomainAdmin = "DOMAIN_ADMIN";
    public const string PrivilegedRoleAdmin = "PRIVILEGED_ROLE_ADMIN";
    public const string SecurityAdmin = "SECURITY_ADMIN";
    public const string ComplianceAdmin = "COMPLIANCE_ADMIN";
    public const string ReportsReader = "REPORTS_READER";
    public const string ServiceSupportAdmin = "SERVICE_SUPPORT_ADMIN";
    public const string MessageCenterReader = "MESSAGE_CENTER_READER";
    public const string MailAdmin = "MAIL_ADMIN";
    public const string ChatAdmin = "CHAT_ADMIN";
    public const string DriveAdmin = "DRIVE_ADMIN";
    public const string OfficeAdmin = "OFFICE_ADMIN";
    public const string SiteAdmin = "SITE_ADMIN";
    /// <summary>BlueID's application administrator (apps.read/apps.write: enterprise apps, app registrations).</summary>
    public const string AppAdmin = "APP_ADMIN";
    /// <summary>BlueID roles that only read (contract 8.7): settings, apps and the logs; the audit log alone.</summary>
    public const string SecurityReader = "SECURITY_READER";
    public const string AuditReader = "AUDIT_READER";
    /// <summary>BlueID's platform operator role (contract 1.22 lists the codes as BlueID's portal does).</summary>
    public const string PlatformOperator = "PLATFORM_ADMIN";

    public static readonly IReadOnlyList<string> Known =
    [
        GlobalAdmin, GlobalReader, UserAdmin, HelpdeskAdmin, GroupsAdmin, LicenseAdmin, BillingAdmin, DomainAdmin, PrivilegedRoleAdmin,
        SecurityAdmin, ComplianceAdmin, ReportsReader, ServiceSupportAdmin, MessageCenterReader, MailAdmin, ChatAdmin, DriveAdmin,
        OfficeAdmin, SiteAdmin, AppAdmin, SecurityReader, AuditReader, PlatformOperator,
    ];

    /// <summary>Roles that make someone a tenant admin at all (may enter BlueAdmin).</summary>
    public static bool IsAnyTenantAdmin(IReadOnlySet<string> roles) => roles.Any(r => r != PlatformOperator && Known.Contains(r));
}

/// <summary>Fine-grained permissions BlueAdmin checks on the server (spec principle 2). Each endpoint names one.</summary>
public enum Permission
{
    SignedIn,
    AdminCenter,
    UsersRead,
    UsersWrite,
    UsersResetPassword,
    UsersDelete,
    GuestsWrite,
    GroupsRead,
    GroupsWrite,
    ResourcesWrite,
    ContactsWrite,
    SitesWrite,
    RolesRead,
    RolesWrite,
    OrgUnitsWrite,
    RolesWriteGlobal,
    BillingRead,
    LicensesWrite,
    PurchaseRequest,
    BillingManage,
    InvoicesRead,
    GroupPoliciesWrite,
    AppsRead,
    AppsWrite,
    AutoClaimWrite,
    DirectorySyncRead,
    DomainsRead,
    DomainsWrite,
    SettingsRead,
    SettingsWrite,
    SecuritySettingsWrite,
    OrgProfileWrite,
    HealthRead,
    MessagesRead,
    ReportsRead,
    ReportsPrivacyWrite,
    OrgMessagesRead,
    OrgMessagesWrite,
    OrgMessagesApprove,
    AuditRead,
    FeedbackRead,
    SupportRead,
    SupportWrite,
    ProductMail,
    ProductChat,
    ProductDrive,
    ProductOffice,
    ProductSite,
    SupportAccessWrite,
    Operator,
}

public static class PermissionMap
{
    private static readonly Dictionary<Permission, string[]> Map = new()
    {
        [Permission.UsersRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.UserAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.LicenseAdmin, AdminRoles.GroupsAdmin, AdminRoles.SecurityReader],
        [Permission.UsersWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin],
        // BlueID directory.users.security: passwords, MFA and sessions are not a USER_ADMIN's (contract 1.46, 8.7).
        [Permission.UsersResetPassword] = [AdminRoles.GlobalAdmin, AdminRoles.HelpdeskAdmin],
        [Permission.UsersDelete] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin],
        [Permission.GuestsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin],
        [Permission.GroupsRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.UserAdmin, AdminRoles.GroupsAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.SecurityReader],
        [Permission.GroupsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin, AdminRoles.GroupsAdmin],
        [Permission.ResourcesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin, AdminRoles.MailAdmin],
        [Permission.ContactsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin, AdminRoles.MailAdmin],
        [Permission.SitesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.DriveAdmin],
        [Permission.RolesRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.PrivilegedRoleAdmin, AdminRoles.UserAdmin, AdminRoles.SecurityReader],
        [Permission.RolesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.PrivilegedRoleAdmin],
        // BlueID directory.org_units.write: not a USER_ADMIN's, who only puts people in and out of a unit (UsersWrite).
        [Permission.OrgUnitsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.PrivilegedRoleAdmin],
        [Permission.RolesWriteGlobal] = [AdminRoles.GlobalAdmin, AdminRoles.PrivilegedRoleAdmin],
        [Permission.BillingRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.BillingAdmin, AdminRoles.LicenseAdmin, AdminRoles.UserAdmin],
        [Permission.LicensesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin, AdminRoles.LicenseAdmin],
        [Permission.PurchaseRequest] = [AdminRoles.GlobalAdmin, AdminRoles.BillingAdmin],
        [Permission.BillingManage] = [AdminRoles.GlobalAdmin, AdminRoles.BillingAdmin],
        [Permission.InvoicesRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.BillingAdmin],
        [Permission.DomainsRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.DomainAdmin],
        [Permission.DomainsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.DomainAdmin],
        [Permission.SettingsRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.AppAdmin, AdminRoles.SecurityAdmin, AdminRoles.MailAdmin, AdminRoles.ChatAdmin, AdminRoles.DriveAdmin, AdminRoles.OfficeAdmin, AdminRoles.SiteAdmin, AdminRoles.SecurityReader],
        [Permission.SettingsWrite] = [AdminRoles.GlobalAdmin],
        [Permission.SecuritySettingsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.SecurityAdmin],
        // BlueID policies.write (contract 1.28 policies/groups), as for the other tenant policies.
        [Permission.GroupPoliciesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.SecurityAdmin],
        // BlueID apps.read/apps.write (docs/00 of BlueID): integrated apps (A-066).
        [Permission.AppsRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.AppAdmin, AdminRoles.SecurityAdmin, AdminRoles.SecurityReader],
        [Permission.AppsWrite] = [AdminRoles.GlobalAdmin, AdminRoles.AppAdmin],
        // BlueID policies.write (contract 1.29 policies/license-auto-claim).
        [Permission.AutoClaimWrite] = [AdminRoles.GlobalAdmin, AdminRoles.SecurityAdmin],
        // BlueID policies.read: federation and provisioning (contract 4.3, 4.4).
        [Permission.DirectorySyncRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.SecurityAdmin, AdminRoles.SecurityReader],
        [Permission.OrgProfileWrite] = [AdminRoles.GlobalAdmin],
        [Permission.HealthRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.ServiceSupportAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.UserAdmin, AdminRoles.MailAdmin, AdminRoles.ChatAdmin, AdminRoles.DriveAdmin, AdminRoles.OfficeAdmin, AdminRoles.SiteAdmin, AdminRoles.SecurityAdmin, AdminRoles.BillingAdmin, AdminRoles.DomainAdmin, AdminRoles.LicenseAdmin, AdminRoles.GroupsAdmin, AdminRoles.ReportsReader, AdminRoles.ComplianceAdmin, AdminRoles.PrivilegedRoleAdmin, AdminRoles.MessageCenterReader],
        // As in M365 (research A-071): not the compliance, privileged role and reports reader roles.
        [Permission.MessagesRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.MessageCenterReader, AdminRoles.ServiceSupportAdmin, AdminRoles.UserAdmin, AdminRoles.MailAdmin, AdminRoles.ChatAdmin, AdminRoles.DriveAdmin, AdminRoles.OfficeAdmin, AdminRoles.SiteAdmin, AdminRoles.SecurityAdmin, AdminRoles.BillingAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.DomainAdmin, AdminRoles.LicenseAdmin, AdminRoles.GroupsAdmin],
        [Permission.ReportsRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.ReportsReader, AdminRoles.MailAdmin, AdminRoles.ChatAdmin, AdminRoles.DriveAdmin, AdminRoles.OfficeAdmin, AdminRoles.SiteAdmin],
        [Permission.ReportsPrivacyWrite] = [AdminRoles.GlobalAdmin],
        // docs/11 M-273: whoever looks after the people writes to them; a global admin decides what everyone sees.
        [Permission.OrgMessagesRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.UserAdmin],
        [Permission.OrgMessagesWrite] = [AdminRoles.GlobalAdmin, AdminRoles.UserAdmin],
        [Permission.OrgMessagesApprove] = [AdminRoles.GlobalAdmin],
        // Product feedback (A-103) carries people's own words and, when they allow it, who they are: like M365, few roles read it.
        [Permission.FeedbackRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.ServiceSupportAdmin],
        [Permission.AuditRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.ComplianceAdmin, AdminRoles.SecurityAdmin, AdminRoles.SecurityReader, AdminRoles.AuditReader],
        [Permission.SupportRead] = [AdminRoles.GlobalAdmin, AdminRoles.GlobalReader, AdminRoles.ServiceSupportAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.BillingAdmin],
        [Permission.SupportWrite] = [AdminRoles.GlobalAdmin, AdminRoles.ServiceSupportAdmin, AdminRoles.HelpdeskAdmin, AdminRoles.BillingAdmin],
        [Permission.ProductMail] = [AdminRoles.GlobalAdmin, AdminRoles.MailAdmin],
        [Permission.ProductChat] = [AdminRoles.GlobalAdmin, AdminRoles.ChatAdmin],
        [Permission.ProductDrive] = [AdminRoles.GlobalAdmin, AdminRoles.DriveAdmin],
        [Permission.ProductOffice] = [AdminRoles.GlobalAdmin, AdminRoles.OfficeAdmin],
        [Permission.ProductSite] = [AdminRoles.GlobalAdmin, AdminRoles.SiteAdmin],
        // BlueID roles.write for the support access policy and its requests (contract 1.47): the global admin alone.
        [Permission.SupportAccessWrite] = [AdminRoles.GlobalAdmin],
        [Permission.Operator] = [AdminRoles.PlatformOperator],
    };

    public static bool Has(IReadOnlySet<string> roles, Permission permission) => permission switch
    {
        Permission.SignedIn => true,
        Permission.AdminCenter => AdminRoles.IsAnyTenantAdmin(roles) || roles.Contains(AdminRoles.PlatformOperator),
        _ => Map.TryGetValue(permission, out var allowed) && allowed.Any(roles.Contains),
    };

    public static IReadOnlyList<Permission> All(IReadOnlySet<string> roles) =>
        Enum.GetValues<Permission>().Where(p => Has(roles, p)).ToList();
}
