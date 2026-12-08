import { AdminSearch } from './AdminSearch';
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Alert, Button, Dropdown, Layout, Menu, Space, Switch, Tooltip, Typography, type MenuProps } from 'antd';
import { MenuFoldOutlined, MenuUnfoldOutlined, PushpinFilled, PushpinOutlined, SettingOutlined, UserOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import { useSavePrefs, type Me, type NavItem } from '../api/me';
import { http } from '../api/client';
import { supportedLocales } from '../i18n';
import { useUiPrefs } from '../app/prefs';
import { pageHeading } from '../lib/pageTitle';
import { CustomizeNav } from './CustomizeNav';
import { HelpPanel } from './HelpPanel';
import { IdleGuard } from './IdleGuard';
import { InstallAppButton, OfflineNotice } from './InstallApp';
import { KeyboardShortcuts } from './KeyboardShortcuts';
import { NotificationBell } from './NotificationBell';

const { Header, Sider, Content } = Layout;

function flatten(items: NavItem[]): NavItem[] {
  return items.flatMap((i) => [i, ...flatten(i.children)]);
}

/** Top bar + left navigation (spec 6 layout): navigation comes from the server, already pruned by role. */
export function AppShell({ me, children }: { me: Me; children: ReactNode }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const location = useLocation();

  // Each page gets its own tab title from its heading (WCAG 2.4.2); headings load with the page's data, so follow #main.
  useEffect(() => {
    const main = document.getElementById('main');
    if (!main) return;
    const update = () => {
      const page = pageHeading(main.querySelector('h1')?.textContent);
      const title = page ? t('app.pageTitle', { page, app: t('app.name') }) : t('app.name');
      if (document.title !== title) document.title = title;
    };
    update();
    const observer = new MutationObserver(update);
    observer.observe(main, { childList: true, subtree: true, characterData: true });
    return () => observer.disconnect();
  }, [t]);
  const savePrefs = useSavePrefs();
  const { mode, setMode } = useUiPrefs();
  // Narrow screens start with the navigation folded so the page keeps its width (it opens with the fold button).
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const [collapsed, setCollapsed] = useState(() => typeof window !== 'undefined' && window.matchMedia('(max-width: 767px)').matches);
  const [customizing, setCustomizing] = useState(false);
  const prefs = me.prefs;
  const simplified = prefs.simplifiedView;

  const visible = useMemo(() => {
    const filter = (items: NavItem[]): NavItem[] =>
      items.flatMap((i) => {
        if (simplified && !i.inSimplifiedView) return [];
        if (i.children.length === 0) return [i];
        const children = filter(i.children);
        return children.length > 0 ? [{ ...i, children }] : [];
      });
    return filter(me.navigation);
  }, [me.navigation, simplified]);

  const all = useMemo(() => flatten(me.navigation), [me.navigation]);
  const pinned = prefs.pinnedNav.map((k) => all.find((n) => n.key === k)).filter((n): n is NavItem => !!n);

  const togglePin = (key: string) => {
    const pinnedNav = prefs.pinnedNav.includes(key) ? prefs.pinnedNav.filter((k) => k !== key) : [...prefs.pinnedNav, key];
    savePrefs.mutate({ ...prefs, pinnedNav });
  };

  const label = (n: NavItem) => (
    <span className="ba-nav-item">
      <span>{t(`nav.${n.key}`)}</span>
      {n.children.length === 0 && !collapsed && (
        <Tooltip title={prefs.pinnedNav.includes(n.key) ? t('nav.unpin') : t('nav.pin')}>
          <Button
            type="text"
            size="small"
            aria-label={`${prefs.pinnedNav.includes(n.key) ? t('nav.unpin') : t('nav.pin')}: ${t(`nav.${n.key}`)}`}
            icon={prefs.pinnedNav.includes(n.key) ? <PushpinFilled /> : <PushpinOutlined />}
            onClick={(e) => {
              e.stopPropagation();
              togglePin(n.key);
            }}
          />
        </Tooltip>
      )}
    </span>
  );

  const toItems = (items: NavItem[]): MenuProps['items'] =>
    items.map((n) =>
      n.children.length > 0 ? { key: n.key, label: t(`nav.${n.key}`), children: toItems(n.children) } : { key: n.key, label: label(n) },
    );

  // "Show pinned" (A-007): only the pinned entries, Home first; "Show all" brings back the whole rail.
  const pinnedOnly = prefs.navPinnedOnly && pinned.length > 0;
  const menuItems: MenuProps['items'] = pinnedOnly
    ? [
        ...(pinned.some((n) => n.key === 'home') ? [] : (toItems(visible.filter((n) => n.key === 'home')) ?? [])),
        ...pinned.map((n) => ({ key: `pin:${n.key}`, label: label(n) })),
      ]
    : [
        ...(pinned.length > 0
          ? [{ type: 'group' as const, key: 'pinned', label: t('nav.pinned'), children: pinned.map((n) => ({ key: `pin:${n.key}`, label: t(`nav.${n.key}`) })) }]
          : []),
        ...(toItems(visible) ?? []),
      ];

  const selected = all
    .filter((n) => n.children.length === 0 && (n.path === '/' ? location.pathname === '/' : location.pathname.startsWith(n.path)))
    .sort((a, b) => b.path.length - a.path.length)[0];

  const signOut = async () => {
    const r = await http.post<{ endSessionUrl: string | null }>('/api/session/signout');
    window.location.assign(r.endSessionUrl ?? '/signed-out');
  };

  const accountMenu: MenuProps = {
    items: [
      ...supportedLocales.map((l) => ({ key: `lang:${l}`, label: `${t('top.language')}: ${l.toUpperCase()}` })),
      { key: 'shortcuts', label: t('shortcuts.title') },
      { key: 'api', label: t('top.api') },
      { type: 'divider' },
      { key: 'signout', label: t('top.signOut') },
    ],
    onClick: ({ key }) => {
      if (key === 'signout') void signOut();
      else if (key === 'shortcuts') setShortcutsOpen(true);
      else if (key === 'api') navigate('/api-access');
      else if (key.startsWith('lang:')) savePrefs.mutate({ ...prefs, locale: key.slice(5) });
    },
  };

  return (
    <Layout className="ba-root">
      <a className="ba-skip" href="#main">
        {t('app.skipToContent')}
      </a>
      <Header className="ba-header">
        <Space size="middle" className="ba-header-left">
          <Typography.Text strong className="ba-brand">
            {t('app.name')}
          </Typography.Text>
          <Typography.Text className="ba-header-text ba-hide-narrow">{t('app.title')}</Typography.Text>
        </Space>
        <AdminSearch me={me} />
        <Space size="middle" className="ba-header-actions">
          <label className="ba-header-text">
            <Switch
              size="small"
              checked={simplified}
              onChange={(v) => savePrefs.mutate({ ...prefs, simplifiedView: v })}
              aria-label={t('top.simplified')}
            />{' '}
            <span className="ba-hide-narrow">{simplified ? t('top.simplified') : t('top.dashboard')}</span>
          </label>
          <label className="ba-header-text">
            <Switch size="small" checked={mode === 'dark'} onChange={(v) => setMode(v ? 'dark' : 'light')} aria-label={t('top.theme')} />{' '}
            <span className="ba-hide-narrow">{mode === 'dark' ? t('top.themeDark') : t('top.themeLight')}</span>
          </label>
          <InstallAppButton />
          <NotificationBell />
          <HelpPanel me={me} />
          <IdleGuard minutes={me.idleTimeoutMinutes} onSignOut={signOut} />
          <KeyboardShortcuts me={me} open={shortcutsOpen} onOpenChange={setShortcutsOpen} />
          <Dropdown menu={accountMenu} trigger={['click']}>
            <Button type="text" className="ba-header-text" icon={<UserOutlined />} aria-label={t('top.accountOf', { name: me.displayName ?? me.userPrincipalName })}>
              <span className="ba-hide-narrow">{me.displayName ?? me.userPrincipalName}</span>
            </Button>
          </Dropdown>
        </Space>
      </Header>
      {me.isSupportSession && <Alert banner type="warning" title={t('top.supportSession')} />}
      <Layout>
        <Sider collapsible collapsed={collapsed} trigger={null} width={264} breakpoint="md" onBreakpoint={setCollapsed} className="ba-sider" aria-label={t('nav.label')}>
          <Button
            type="text"
            block
            icon={collapsed ? <MenuUnfoldOutlined /> : <MenuFoldOutlined />}
            onClick={() => setCollapsed(!collapsed)}
            aria-label={collapsed ? t('top.expand') : t('top.collapse')}
          />
          <nav aria-label={t('nav.label')}>
            <Menu
              mode="inline"
              items={menuItems}
              selectedKeys={selected ? [selected.key] : []}
              onClick={({ key }) => {
                const k = key.startsWith('pin:') ? key.slice(4) : key;
                const item = all.find((n) => n.key === k);
                if (!item) return;
                navigate(item.path);
                // Like a page load: keyboard and screen-reader users continue in the new page, not in the menu.
                requestAnimationFrame(() => document.getElementById('main')?.focus({ preventScroll: true }));
              }}
            />
          </nav>
          {!collapsed && (
            <Space orientation="vertical" className="ba-nav-tools">
              {pinned.length > 0 && (
                <Button type="link" size="small" onClick={() => savePrefs.mutate({ ...prefs, navPinnedOnly: !pinnedOnly })}>
                  {pinnedOnly ? t('nav.showAll') : t('nav.showPinned')}
                </Button>
              )}
              <Button type="link" size="small" icon={<SettingOutlined />} onClick={() => setCustomizing(true)}>
                {t('nav.customize')}
              </Button>
            </Space>
          )}
          {customizing && (
            <CustomizeNav
              navigation={visible}
              pinned={prefs.pinnedNav.filter((k) => all.some((n) => n.key === k))}
              pinnedOnly={prefs.navPinnedOnly}
              onClose={() => setCustomizing(false)}
              onSave={(pinnedNav, navPinnedOnly) => {
                savePrefs.mutate({ ...prefs, pinnedNav, navPinnedOnly });
                setCustomizing(false);
              }}
            />
          )}
        </Sider>
        <Content id="main" tabIndex={-1} className="ba-content">
          <OfflineNotice />
          {children}
        </Content>
      </Layout>
    </Layout>
  );
}
