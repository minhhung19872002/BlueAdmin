import { useEffect, useMemo, useState } from 'react';
import { App as AntApp, ConfigProvider, Spin } from 'antd';
import enUS from 'antd/locale/en_US';
import viVN from 'antd/locale/vi_VN';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { useTranslation } from 'react-i18next';
import { useMe } from '../api/me';
import { applyLocale, normalizeLocale } from '../i18n';
import { cssVars, themeFor } from '../theme/theme';
import type { Mode } from '../theme/tokens';
import { AppShell } from '../components/AppShell';
import { ErrorView, NoAccessPage, NotFoundPage, SignedOutPage, SignInErrorPage } from '../components/Pages';
import { HomePage } from '../modules/home/HomePage';
import { UsersPage } from '../modules/users/UsersPage';
import { DeletedUsersPage } from '../modules/users/DeletedUsersPage';
import { GroupsPage } from '../modules/groups/GroupsPage';
import { ResourcesPage } from '../modules/groups/ResourcesPage';
import { RolesPage } from '../modules/roles/RolesPage';
import { BillingPage } from '../modules/billing/BillingPage';
import { DomainsPage } from '../modules/setup/DomainsPage';
import { SetupGuidePage } from '../modules/setup/SetupGuidePage';
import { ServicesPage } from '../modules/settings/ServicesPage';
import { SecurityPage } from '../modules/settings/SecurityPage';
import { OrgProfilePage } from '../modules/settings/OrgProfilePage';
import { HealthPage } from '../modules/health/HealthPage';
import { MessagesPage } from '../modules/messages/MessagesPage';
import { SupportPage } from '../modules/support/SupportPage';
import { OperatorIncidentsPage, OperatorOverviewPage, OperatorPostsPage, OperatorSupportPage } from '../modules/operator/OperatorPages';
import { ReportsPage } from '../modules/reports/ReportsPage';
import { AuditPage } from '../modules/reports/AuditPage';
import { RecommendationsPage } from '../modules/home/RecommendationsPage';
import { AdminCentersPage } from '../modules/home/AdminCentersPage';
import { UiPrefsContext } from './prefs';

const queryClient = new QueryClient({
  defaultOptions: { queries: { retry: 1, refetchOnWindowFocus: false } },
});

function initialMode(): Mode {
  const saved = localStorage.getItem('ba-mode');
  if (saved === 'dark' || saved === 'light') return saved;
  return window.matchMedia?.('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

function SignedInApp() {
  const me = useMe();
  const { t } = useTranslation();
  useEffect(() => {
    if (me.data) void applyLocale(me.data.locale);
  }, [me.data]);

  if (me.isPending) return <Spin size="large" tip={t('app.loading')} fullscreen />;
  if (me.isError) return <ErrorView error={me.error} onRetry={() => void me.refetch()} />;
  const data = me.data;
  if (!data.isTenantAdmin && !data.permissions.includes('Operator')) return <NoAccessPage />;

  return (
    <AppShell me={data}>
      <Routes>
        <Route path="/" element={<HomePage me={data} />} />
        {data.permissions.includes('AdminCenter') && (
          <>
            <Route path="/recommendations" element={<RecommendationsPage me={data} />} />
            <Route path="/admin-centers" element={<AdminCentersPage />} />
          </>
        )}
        {data.permissions.includes('AuditRead') && <Route path="/reports/audit" element={<AuditPage me={data} />} />}
        {data.permissions.includes('UsersRead') && (
          <>
            <Route path="/users" element={<UsersPage me={data} />} />
            <Route path="/users/guests" element={<UsersPage me={data} initialView="guests" key="guests" />} />
            <Route path="/users/deleted" element={<DeletedUsersPage />} />
            <Route path="/users/:id" element={<UsersPage me={data} />} />
          </>
        )}
        {data.permissions.includes('GroupsRead') && (
          <>
            <Route path="/groups" element={<GroupsPage />} />
            <Route path="/groups/resources" element={<ResourcesPage me={data} />} />
            <Route path="/groups/:id" element={<GroupsPage />} />
          </>
        )}
        {data.permissions.includes('RolesRead') && <Route path="/roles" element={<RolesPage />} />}
        {data.permissions.includes('BillingRead') && (
          <>
            <Route path="/billing" element={<BillingPage me={data} />} />
            <Route path="/billing/licenses" element={<BillingPage me={data} licenses key="licenses" />} />
          </>
        )}
        {data.permissions.includes('DomainsRead') && (
          <>
            <Route path="/setup" element={<SetupGuidePage />} />
            <Route path="/setup/domains" element={<DomainsPage />} />
            <Route path="/setup/domains/:domain" element={<DomainsPage />} />
          </>
        )}
        {data.permissions.includes('SettingsRead') && (
          <>
            <Route path="/settings" element={<ServicesPage me={data} />} />
            <Route path="/settings/services" element={<ServicesPage me={data} />} />
            <Route path="/settings/services/:product" element={<ServicesPage me={data} />} />
            <Route path="/settings/security" element={<SecurityPage me={data} />} />
            <Route path="/settings/profile" element={<OrgProfilePage />} />
          </>
        )}
        {data.permissions.includes('HealthRead') && (
          <>
            <Route path="/health" element={<HealthPage me={data} />} />
            <Route path="/health/incidents/:id" element={<HealthPage me={data} />} />
          </>
        )}
        {data.permissions.includes('MessagesRead') && (
          <>
            <Route path="/messages" element={<MessagesPage me={data} />} />
            <Route path="/messages/:id" element={<MessagesPage me={data} />} />
          </>
        )}
        {data.permissions.includes('SupportRead') && (
          <>
            <Route path="/support" element={<SupportPage me={data} />} />
            <Route path="/support/:id" element={<SupportPage me={data} />} />
          </>
        )}
        {data.permissions.includes('ReportsRead') && <Route path="/reports" element={<ReportsPage me={data} />} />}
        {data.permissions.includes('Operator') && (
          <>
            <Route path="/operator" element={<OperatorOverviewPage />} />
            <Route path="/operator/support" element={<OperatorSupportPage me={data} />} />
            <Route path="/operator/support/:id" element={<OperatorSupportPage me={data} />} />
            <Route path="/operator/incidents" element={<OperatorIncidentsPage me={data} />} />
            <Route path="/operator/posts" element={<OperatorPostsPage me={data} />} />
          </>
        )}
        <Route path="*" element={<NotFoundPage />} />
      </Routes>
    </AppShell>
  );
}

export function App() {
  const [mode, setModeState] = useState<Mode>(initialMode);
  const { i18n } = useTranslation();
  const setMode = (m: Mode) => {
    localStorage.setItem('ba-mode', m);
    setModeState(m);
  };
  useEffect(() => {
    for (const [k, v] of Object.entries(cssVars(mode))) document.documentElement.style.setProperty(k, v);
    document.documentElement.dataset.mode = mode;
  }, [mode]);
  const prefs = useMemo(() => ({ mode, setMode }), [mode]);
  const lng = normalizeLocale(i18n.language);

  return (
    <UiPrefsContext.Provider value={prefs}>
      <ConfigProvider theme={themeFor(mode)} locale={lng === 'vi' ? viVN : enUS} direction={i18n.dir(lng)}>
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
