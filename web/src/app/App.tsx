import { lazy, Suspense, useEffect, useMemo, useState } from "react";
import { App as AntApp, ConfigProvider, Spin } from "antd";
import "dayjs/locale/vi";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { BrowserRouter, Navigate, Route, Routes, useLocation } from "react-router-dom";
import { useTranslation } from "react-i18next";
import { canInUnits, useMe } from "../api/me";
import { OfflineNotice } from "../components/InstallApp";
import i18next, { normalizeLocale } from "../i18n";
import { forgetOtherLanguage } from "../lib/otherLanguage";
import { cssVars, themeFor } from "../theme/theme";
import type { Mode } from "../theme/tokens";
import { AppShell } from "../components/AppShell";
import {
  ErrorView,
  NoAccessPage,
  NotFoundPage,
  SignedOutPage,
  SignInErrorPage,
} from "../components/Pages";
import { HomePage } from "../modules/home/HomePage";
import { antdLocales } from "../lib/antdLocale";
import { retryRead } from "../lib/retryRead";
import { PageBoundary } from "./PageBoundary";
import { UiPrefsContext } from "./prefs";

// Pages load on first visit so the shell and home render fast (spec 8: home frame < 1 s).
const UsersPage = lazy(() =>
  import("../modules/users/UsersPage").then((m) => ({ default: m.UsersPage })),
);
const DeletedUsersPage = lazy(() =>
  import("../modules/users/DeletedUsersPage").then((m) => ({
    default: m.DeletedUsersPage,
  })),
);
const ContactsPage = lazy(() =>
  import("../modules/users/ContactsPage").then((m) => ({
    default: m.ContactsPage,
  })),
);
const GuestsPage = lazy(() =>
  import("../modules/users/GuestsPage").then((m) => ({
    default: m.GuestsPage,
  })),
);
const GroupsPage = lazy(() =>
  import("../modules/groups/GroupsPage").then((m) => ({
    default: m.GroupsPage,
  })),
);
const DeletedGroupsPage = lazy(() =>
  import("../modules/groups/DeletedGroupsPage").then((m) => ({
    default: m.DeletedGroupsPage,
  })),
);
const ResourcesPage = lazy(() =>
  import("../modules/groups/ResourcesPage").then((m) => ({
    default: m.ResourcesPage,
  })),
);
const GroupPoliciesPage = lazy(() =>
  import("../modules/groups/GroupPoliciesPage").then((m) => ({ default: m.GroupPoliciesPage })),
);
const SitesPage = lazy(() =>
  import("../modules/groups/SitesPage").then((m) => ({ default: m.SitesPage })),
);
const OrgUnitsPage = lazy(() =>
  import("../modules/roles/OrgUnitsPage").then((m) => ({ default: m.OrgUnitsPage })),
);
const RolesPage = lazy(() =>
  import("../modules/roles/RolesPage").then((m) => ({ default: m.RolesPage })),
);
const BillsPage = lazy(() =>
  import("../modules/billing/BillsPage").then((m) => ({
    default: m.BillsPage,
  })),
);
const BillingAccountsPage = lazy(() =>
  import("../modules/billing/BillsPage").then((m) => ({
    default: m.BillingAccountsPage,
  })),
);
const BillingNotificationsPage = lazy(() =>
  import("../modules/billing/BillingNotificationsPage").then((m) => ({
    default: m.BillingNotificationsPage,
  })),
);
const ProductFeedbackPage = lazy(() =>
  import("../modules/health/ProductFeedbackPage").then((m) => ({ default: m.ProductFeedbackPage })),
);
const NetworkPage = lazy(() =>
  import("../modules/health/NetworkPage").then((m) => ({ default: m.NetworkPage })),
);
const DirectorySyncPage = lazy(() =>
  import("../modules/health/DirectorySyncPage").then((m) => ({ default: m.DirectorySyncPage })),
);
const PartnersPage = lazy(() =>
  import("../modules/settings/PartnersPage").then((m) => ({ default: m.PartnersPage })),
);
const AcceptPartnerPage = lazy(() =>
  import("../modules/settings/AcceptPartnerPage").then((m) => ({ default: m.AcceptPartnerPage })),
);
const CrossTenantPage = lazy(() =>
  import("../modules/settings/CrossTenantPage").then((m) => ({ default: m.CrossTenantPage })),
);
const AddinsPage = lazy(() =>
  import("../modules/settings/AddinsPage").then((m) => ({ default: m.AddinsPage })),
);
const IntegratedAppsPage = lazy(() =>
  import("../modules/settings/IntegratedAppsPage").then((m) => ({ default: m.IntegratedAppsPage })),
);
const MarketplacePage = lazy(() =>
  import("../modules/billing/MarketplacePage").then((m) => ({ default: m.MarketplacePage })),
);
const BillingPage = lazy(() =>
  import("../modules/billing/BillingPage").then((m) => ({
    default: m.BillingPage,
  })),
);
const MigrationPage = lazy(() =>
  import("../modules/setup/MigrationPage").then((m) => ({
    default: m.MigrationPage,
  })),
);
const DomainsPage = lazy(() =>
  import("../modules/setup/DomainsPage").then((m) => ({
    default: m.DomainsPage,
  })),
);
const SetupGuidePage = lazy(() =>
  import("../modules/setup/SetupGuidePage").then((m) => ({
    default: m.SetupGuidePage,
  })),
);
const ServicesPage = lazy(() =>
  import("../modules/settings/ServicesPage").then((m) => ({
    default: m.ServicesPage,
  })),
);
const SecurityPage = lazy(() =>
  import("../modules/settings/SecurityPage").then((m) => ({
    default: m.SecurityPage,
  })),
);
const OrgProfilePage = lazy(() =>
  import("../modules/settings/OrgProfilePage").then((m) => ({
    default: m.OrgProfilePage,
  })),
);
const HealthPage = lazy(() =>
  import("../modules/health/HealthPage").then((m) => ({
    default: m.HealthPage,
  })),
);
const MessagesPage = lazy(() =>
  import("../modules/messages/MessagesPage").then((m) => ({
    default: m.MessagesPage,
  })),
);
const SupportPage = lazy(() =>
  import("../modules/support/SupportPage").then((m) => ({
    default: m.SupportPage,
  })),
);
const OperatorIncidentsPage = lazy(() =>
  import("../modules/operator/OperatorPages").then((m) => ({
    default: m.OperatorIncidentsPage,
  })),
);
const OperatorOverviewPage = lazy(() =>
  import("../modules/operator/OperatorPages").then((m) => ({
    default: m.OperatorOverviewPage,
  })),
);
const CatalogReviewsPage = lazy(() =>
  import("../modules/operator/CatalogReviewsPage").then((m) => ({
    default: m.CatalogReviewsPage,
  })),
);
const AdminFeedbackPage = lazy(() =>
  import("../modules/operator/AdminFeedbackPage").then((m) => ({
    default: m.AdminFeedbackPage,
  })),
);
const OperatorPostsPage = lazy(() =>
  import("../modules/operator/OperatorPages").then((m) => ({
    default: m.OperatorPostsPage,
  })),
);
const OperatorSupportPage = lazy(() =>
  import("../modules/operator/OperatorPages").then((m) => ({
    default: m.OperatorSupportPage,
  })),
);
const ReportsPage = lazy(() =>
  import("../modules/reports/ReportsPage").then((m) => ({
    default: m.ReportsPage,
  })),
);
const ApiAccessPage = lazy(() =>
  import("../modules/settings/ApiAccessPage").then((m) => ({ default: m.ApiAccessPage })),
);
const ExperiencePage = lazy(() =>
  import("../modules/reports/ExperiencePage").then((m) => ({ default: m.ExperiencePage })),
);
const SecurityOverviewPage = lazy(() =>
  import("../modules/reports/SecurityOverviewPage").then((m) => ({ default: m.SecurityOverviewPage })),
);
const AdoptionPage = lazy(() =>
  import("../modules/reports/AdoptionPage").then((m) => ({ default: m.AdoptionPage })),
);
const AdoptionCategoryPage = lazy(() =>
  import("../modules/reports/AdoptionCategoryPage").then((m) => ({ default: m.AdoptionCategoryPage })),
);
const OrgMessagesPage = lazy(() =>
  import("../modules/reports/OrgMessagesPage").then((m) => ({ default: m.OrgMessagesPage })),
);
const AuditPage = lazy(() =>
  import("../modules/reports/AuditPage").then((m) => ({
    default: m.AuditPage,
  })),
);
const RecommendationsPage = lazy(() =>
  import("../modules/home/RecommendationsPage").then((m) => ({
    default: m.RecommendationsPage,
  })),
);
const AdminCentersPage = lazy(() =>
  import("../modules/home/AdminCentersPage").then((m) => ({
    default: m.AdminCentersPage,
  })),
);

const queryClient = new QueryClient({
  defaultOptions: { queries: { retry: retryRead, refetchOnWindowFocus: false } },
});

i18next.on("languageChanged", () => forgetOtherLanguage(queryClient));

function initialMode(): Mode {
  const saved = localStorage.getItem("ba-mode");
  if (saved === "dark" || saved === "light") return saved;
  return window.matchMedia?.("(prefers-color-scheme: dark)").matches
    ? "dark"
    : "light";
}

function SignedInApp() {
  const me = useMe();
  const { t } = useTranslation();
  const { pathname } = useLocation();

  if (me.isPending)
    return <Spin size="large" tip={t("app.loading")} fullscreen />;
  // A later refresh that fails keeps the app as it is: taking it away would lose what the admin is typing.
  if (!me.data)
    return (
      <>
        <OfflineNotice />
        <ErrorView error={me.error} onRetry={() => void me.refetch()} />
      </>
    );
  const data = me.data;
  const unitsOnly = !data.isTenantAdmin && !data.permissions.includes("Operator");
  if (unitsOnly && !canInUnits(data, "UsersRead") && !canInUnits(data, "GroupsRead"))
    return <NoAccessPage />;

  return (
    <AppShell me={data}>
      <PageBoundary path={pathname}>
      <Suspense fallback={<Spin className="ba-page" />}>
        <Routes>
          {/* A role over some units only opens the people and groups of those units; the home cards are about the whole organization. */}
          <Route path="/" element={unitsOnly ? <Navigate to={canInUnits(data, "UsersRead") ? "/users" : "/groups"} replace /> : <HomePage me={data} />} />
          <Route path="/api-access" element={<ApiAccessPage />} />
          {data.permissions.includes("AdminCenter") && (
            <>
              <Route
                path="/recommendations"
                element={<RecommendationsPage me={data} />}
              />
              <Route path="/admin-centers" element={<AdminCentersPage />} />
            </>
          )}
          {data.permissions.includes("AuditRead") && (
            <Route path="/reports/audit" element={<AuditPage me={data} />} />
          )}
          {canInUnits(data, "UsersRead") && (
            <>
              <Route path="/users" element={<UsersPage me={data} />} />
              <Route path="/users/:id" element={<UsersPage me={data} />} />
            </>
          )}
          {data.permissions.includes("UsersRead") && (
            <>
              <Route path="/users/deleted" element={<DeletedUsersPage me={data} />} />
              <Route path="/users/guests" element={<GuestsPage me={data} />} />
              <Route path="/users/contacts" element={<ContactsPage />} />
            </>
          )}
          {canInUnits(data, "GroupsRead") && (
            <>
              <Route path="/groups" element={<GroupsPage me={data} />} />
              <Route path="/groups/:id" element={<GroupsPage me={data} />} />
            </>
          )}
          {canInUnits(data, "GroupsWrite") && (
            <Route path="/groups/deleted" element={<DeletedGroupsPage me={data} />} />
          )}
          {data.permissions.includes("GroupsRead") && (
            <>
              <Route
                path="/groups/resources"
                element={<ResourcesPage me={data} />}
              />
              <Route path="/groups/shared-mailboxes" element={<ResourcesPage me={data} view="sharedMailboxes" />} />
              <Route path="/groups/policies" element={<GroupPoliciesPage />} />
              <Route path="/groups/sites" element={<SitesPage />} />
            </>
          )}
          {data.permissions.includes("RolesRead") && (
            <>
              <Route path="/roles" element={<RolesPage />} />
              <Route path="/settings/partners" element={<PartnersPage />} />
              <Route path="/settings/partners/accept" element={<AcceptPartnerPage canAccept={data.permissions.includes("RolesWrite") && !data.partner} />} />
              <Route path="/roles/org-units" element={<OrgUnitsPage me={data} />} />
            </>
          )}
          {data.permissions.includes("BillingRead") && (
            <>
              <Route path="/billing" element={<BillingPage me={data} />} />
              <Route path="/billing/marketplace" element={<MarketplacePage />} />
              <Route
                path="/billing/licenses"
                element={<BillingPage me={data} licenses key="licenses" />}
              />
            </>
          )}
          {data.permissions.includes("InvoicesRead") && (
            <>
              <Route path="/billing/bills" element={<BillsPage />} />
              <Route path="/billing/accounts" element={<BillingAccountsPage />} />
              <Route
                path="/billing/notifications"
                element={<BillingNotificationsPage me={data} />}
              />
            </>
          )}
          {data.permissions.includes("DomainsRead") && (
            <>
              <Route path="/setup" element={<SetupGuidePage />} />
              <Route path="/setup/domains" element={<DomainsPage />} />
              <Route path="/setup/migration" element={<MigrationPage />} />
              <Route path="/setup/domains/:domain" element={<DomainsPage />} />
            </>
          )}
          {data.permissions.includes("SettingsRead") && (
            <>
              <Route path="/settings" element={<ServicesPage me={data} />} />
              <Route
                path="/settings/services"
                element={<ServicesPage me={data} />}
              />
              <Route
                path="/settings/services/:product"
                element={<ServicesPage me={data} />}
              />
              <Route
                path="/settings/security"
                element={<SecurityPage me={data} />}
              />
              <Route path="/settings/profile" element={<OrgProfilePage />} />
              <Route path="/settings/apps" element={<IntegratedAppsPage />} />
              <Route path="/settings/addins" element={<AddinsPage me={data} />} />
              <Route path="/settings/cross-tenant" element={<CrossTenantPage />} />
            </>
          )}
          {data.permissions.includes("HealthRead") && (
            <>
              <Route path="/health" element={<HealthPage me={data} />} />
              <Route path="/health/directory-sync" element={<DirectorySyncPage me={data} />} />
              <Route path="/health/network" element={<NetworkPage me={data} />} />
              {data.permissions.includes("FeedbackRead") && (
                <Route path="/health/feedback" element={<ProductFeedbackPage />} />
              )}
              <Route
                path="/health/incidents/:id"
                element={<HealthPage me={data} />}
              />
            </>
          )}
          {data.permissions.includes("MessagesRead") && (
            <>
              <Route path="/messages" element={<MessagesPage me={data} />} />
              <Route
                path="/messages/:id"
                element={<MessagesPage me={data} />}
              />
            </>
          )}
          {data.permissions.includes("SupportRead") && (
            <>
              <Route path="/support" element={<SupportPage me={data} />} />
              <Route path="/support/:id" element={<SupportPage me={data} />} />
            </>
          )}
          {data.permissions.includes("ReportsRead") && (
            <>
              <Route path="/reports" element={<ReportsPage me={data} />} />
              <Route path="/reports/adoption" element={<AdoptionPage />} />
              <Route path="/reports/adoption/:category" element={<AdoptionCategoryPage />} />
              <Route path="/reports/messages" element={<OrgMessagesPage me={data} />} />
              <Route path="/reports/experience" element={<ExperiencePage me={data} />} />
              <Route path="/security" element={<SecurityOverviewPage me={data} />} />
            </>
          )}
          {data.permissions.includes("Operator") && (
            <>
              <Route path="/operator" element={<OperatorOverviewPage />} />
              <Route
                path="/operator/support"
                element={<OperatorSupportPage me={data} />}
              />
              <Route
                path="/operator/support/:id"
                element={<OperatorSupportPage me={data} />}
              />
              <Route
                path="/operator/incidents"
                element={<OperatorIncidentsPage me={data} />}
              />
              <Route
                path="/operator/posts"
                element={<OperatorPostsPage me={data} />}
              />
              <Route path="/operator/catalog" element={<CatalogReviewsPage />} />
              <Route path="/operator/feedback" element={<AdminFeedbackPage me={data} />} />
            </>
          )}
          <Route path="*" element={<NotFoundPage />} />
        </Routes>
      </Suspense>
      </PageBoundary>
    </AppShell>
  );
}

export function App() {
  const [mode, setModeState] = useState<Mode>(initialMode);
  const { i18n } = useTranslation();
  const setMode = (m: Mode) => {
    localStorage.setItem("ba-mode", m);
    setModeState(m);
  };
  useEffect(() => {
    for (const [k, v] of Object.entries(cssVars(mode)))
      document.documentElement.style.setProperty(k, v);
    document.documentElement.dataset.mode = mode;
  }, [mode]);
  const prefs = useMemo(() => ({ mode, setMode }), [mode]);
  const lng = normalizeLocale(i18n.language);

  return (
    <UiPrefsContext.Provider value={prefs}>
      <ConfigProvider
        theme={themeFor(mode)}
        locale={antdLocales[lng]}
        direction={i18n.dir(lng)}
        drawer={{ closable: { placement: 'end' } }}
      >
        <AntApp>
          <QueryClientProvider client={queryClient}>
            <BrowserRouter>
              <Routes>
                <Route path="/signed-out" element={<SignedOutPage />} />
                <Route path="/signin-error" element={<SignInErrorPage />} />
                <Route path="*" element={<SignedInApp />} />
              </Routes>
            </BrowserRouter>
          </QueryClientProvider>
        </AntApp>
      </ConfigProvider>
    </UiPrefsContext.Provider>
  );
}
