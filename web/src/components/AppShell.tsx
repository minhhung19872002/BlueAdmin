import { AdminSearch } from './AdminSearch';
import { useEffect, useMemo, useState, type ReactNode } from 'react';
import { Alert, App, Button, Drawer, Dropdown, Grid, Layout, Menu, Space, Tooltip, Typography, type MenuProps } from 'antd';
import {
  AppstoreOutlined,
  BarChartOutlined,
  BulbOutlined,
  ContainerOutlined,
  CreditCardOutlined,
  CustomerServiceOutlined,
  HeartOutlined,
  HomeOutlined,
  EditOutlined,
  EllipsisOutlined,
  IdcardOutlined,
  MenuOutlined,
  MoonOutlined,
  PushpinFilled,
  PushpinOutlined,
  SafetyOutlined,
  SecurityScanOutlined,
  SearchOutlined,
  SettingOutlined,
  ShopOutlined,
  SunOutlined,
  TeamOutlined,
  ToolOutlined,
  UserOutlined,
} from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useLocation, useNavigate } from 'react-router-dom';
import { can, useSavePrefs, type Me, type NavItem, type Prefs } from '../api/me';
import { http } from '../api/client';
import { errorText } from './Gated';
import { useUiPrefs } from '../app/prefs';
import { arrangeNav, everydayNav, isCenter, navEntryOf } from '../lib/navLayout';
import { keep } from '../lib/hiddenColumns';
import { pageHeading } from '../lib/pageTitle';
import { CustomizeNav } from './CustomizeNav';
import { HelpPanel } from './HelpPanel';
import { IdleGuard } from './IdleGuard';
import { LanguageRegion } from './LanguageRegion';
import { InstallAppButton, OfflineNotice } from './InstallApp';
import { KeyboardShortcuts } from './KeyboardShortcuts';
import { PageTrail } from './PageTrail';
import { NotificationBell } from './NotificationBell';
import { stopPushOnSignOut } from './PushToggle';
import { GiveFeedback } from './GiveFeedback';

const { Header, Sider, Content } = Layout;

function flatten(items: NavItem[]): NavItem[] {
  return items.flatMap((i) => [i, ...flatten(i.children)]);
}

/** Icon of each top-level entry: the folded menu is a rail of these icons, like the Microsoft 365 admin center. */
const navIcons: Record<string, ReactNode> = {
  home: <HomeOutlined />,
  recommendations: <BulbOutlined />,
  users: <UserOutlined />,
  teams: <TeamOutlined />,
  roles: <IdcardOutlined />,
  resources: <ContainerOutlined />,
  'billing.marketplace': <ShopOutlined />,
  billing: <CreditCardOutlined />,
  setup: <ToolOutlined />,
  settings: <SettingOutlined />,
  health: <HeartOutlined />,
  reports: <BarChartOutlined />,
  support: <CustomerServiceOutlined />,
  security: <SecurityScanOutlined />,
  admincenters: <AppstoreOutlined />,
  operator: <SafetyOutlined />,
};

/** "Show all" stays on in this browser. */
const ALL_KEY = 'ba-nav-all';
const readAll = () => {
  try {
    return localStorage.getItem(ALL_KEY) === 'true';
  } catch {
    return false;
  }
};

const matches = (query: string) => typeof window !== 'undefined' && window.matchMedia(query).matches;

/** Top bar + left navigation (spec 6 layout): navigation comes from the server, already pruned by role. */
export function AppShell({ me, children }: { me: Me; children: ReactNode }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const location = useLocation();

  // Each page gets its own tab title from its heading (WCAG 2.4.2); headings load with the page's data, so follow #main.
  // Tabs with an address of their own under one heading say theirs in data-title.
  useEffect(() => {
    const main = document.getElementById('main');
    if (!main) return;
    const update = () => {
      const heading = main.querySelector('h1');
      const page = pageHeading(heading?.dataset.title ?? heading?.textContent);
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
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const [regionOpen, setRegionOpen] = useState(false);
  // As in the Microsoft 365 admin center: wide screens (≥ 992 px) show the menu beside the page, folding to a rail of icons with its
  // menu button; tablets (768–991 px) start with the rail; phones keep the whole width for the page and open the menu as a drawer
  // from the top bar. The first render, before Grid measures, asks the media query.
  const screens = Grid.useBreakpoint();
  const wide = screens.lg ?? matches('(min-width: 992px)');
  const roomy = screens.md ?? matches('(min-width: 768px)');
  const [collapsed, setCollapsed] = useState(!wide);
  const [drawerOpen, setDrawerOpen] = useState(false);
  // Phones: the search is a button that opens its own row under the top bar.
  const [searchOpen, setSearchOpen] = useState(false);
  useEffect(() => setCollapsed(!wide), [wide]);
  useEffect(() => {
    if (roomy) {
      setDrawerOpen(false);
      setSearchOpen(false);
    }
  }, [roomy]);
  const [customizing, setCustomizing] = useState(false);
  const [showAll, setShowAll] = useState(readAll);
  const chooseAll = (v: boolean) => {
    setShowAll(v);
    keep(ALL_KEY, v);
  };
  const [helpAsked, setHelpAsked] = useState(0);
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
    return filter(arrangeNav(me.navigation));
  }, [me.navigation, simplified]);

  const all = useMemo(() => flatten(me.navigation), [me.navigation]);
  // The icon of an entry's top-level section (pinned entries show it in the rail too).
  const iconOf = useMemo(() => {
    const map = new Map<string, ReactNode>();
    for (const top of arrangeNav(me.navigation)) for (const n of flatten([top])) map.set(n.key, navIcons[top.key] ?? navIcons[n.key]);
    for (const n of flatten(me.navigation)) if (!map.has(n.key)) map.set(n.key, navIcons[n.key.split('.')[0]]);
    return (key: string) => map.get(key);
  }, [me.navigation]);
  const pinned = prefs.pinnedNav.map((k) => all.find((n) => n.key === k)).filter((n): n is NavItem => !!n);

  const fail = (e: unknown) => void message.error(errorText(t, e));
  // The server keeps the preferences as one whole: a change made while another is on its way builds on that one.
  const current = savePrefs.isPending ? savePrefs.variables : prefs;
  const save = (change: Partial<Prefs>) => savePrefs.mutate({ ...current, ...change }, { onError: fail });

  const togglePin = (key: string) => {
    const pinnedNav = current.pinnedNav.includes(key) ? current.pinnedNav.filter((k) => k !== key) : [...current.pinnedNav, key];
    save({ pinnedNav });
  };

  // Under the heading "Admin centers" the page of the same name is "All admin centers".
  const name = (n: NavItem) => t(n.key === 'admincenters' ? 'nav.allCenters' : `nav.${n.key}`);
  const label = (n: NavItem) => (
    <span className="ba-nav-item">
      <span>{name(n)}</span>
      {n.children.length === 0 && (!roomy || !collapsed) && (
        <Tooltip title={prefs.pinnedNav.includes(n.key) ? t('nav.unpin') : t('nav.pin')}>
          <Button
            type="text"
            size="small"
            aria-label={`${prefs.pinnedNav.includes(n.key) ? t('nav.unpin') : t('nav.pin')}: ${name(n)}`}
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

  const toItems = (items: NavItem[], top = true): MenuProps['items'] =>
    items.map((n) =>
      n.children.length > 0
        ? { key: n.key, icon: top ? navIcons[n.key] : undefined, label: name(n), children: toItems(n.children, false) }
        : { key: n.key, icon: top ? iconOf(n.key) : undefined, label: label(n) },
    );

  const selected = all
    .filter((n) => n.children.length === 0 && (n.path === '/' ? location.pathname === '/' : location.pathname.startsWith(n.path)))
    .sort((a, b) => b.path.length - a.path.length)[0];

  // The section of the page on screen is open, as in the Microsoft 365 admin center; the others stay as the person left them.
  const entry = navEntryOf(selected?.key, me.navigation);
  const section = arrangeNav(me.navigation).find((n) => n.children.some((c) => c.key === entry))?.key;
  const [openSections, setOpenSections] = useState<string[]>([]);
  useEffect(() => {
    if (section) setOpenSections((o) => (o.includes(section) ? o : [...o, section]));
  }, [section]);

  // "Show pinned" (A-007): only the pinned entries, Home first; "Show all" brings back the whole rail.
  const pinnedOnly = prefs.navPinnedOnly && pinned.length > 0;
  // As in the Microsoft 365 admin center the menu starts short and "Show all" opens the rest. The rail of icons and the
  // simplified view are short already; an admin with pins chooses between "Show pinned" and everything.
  const open = !roomy || !collapsed;
  const everyday = everydayNav(visible, section ?? entry);
  const canShorten = open && !simplified && pinned.length === 0 && everyday.length < visible.length;
  const listed = canShorten && !showAll ? everyday : visible;
  const centers = listed.filter(isCenter);
  const menuItems: MenuProps['items'] = pinnedOnly
    ? [
        ...(pinned.some((n) => n.key === 'home') ? [] : (toItems(visible.filter((n) => n.key === 'home')) ?? [])),
        ...pinned.map((n) => ({ key: `pin:${n.key}`, icon: iconOf(n.key), label: label(n) })),
      ]
    : [
        ...(pinned.length > 0
          ? [{ type: 'group' as const, key: 'pinned', label: t('nav.pinned'), children: pinned.map((n) => ({ key: `pin:${n.key}`, icon: iconOf(n.key), label: t(`nav.${n.key}`) })) }]
          : []),
        ...(toItems(listed.filter((n) => !isCenter(n) && n.key !== 'operator')) ?? []),
        ...(centers.length > 0 ? [{ type: 'divider' as const, key: 'centersLine' }, { type: 'group' as const, key: 'centers', label: t('nav.centers'), children: toItems(centers) }] : []),
        ...(toItems(listed.filter((n) => n.key === 'operator')) ?? []),
      ];

  const trail = entry === selected?.key ? selected : all.find((n) => n.key === entry);

  const leavePartner = async () => {
    try {
      window.location.assign((await http.post<{ url: string }>('/api/session/leave-partner')).url);
    } catch (e) {
      fail(e);
    }
  };
  const signOut = async () => {
    await stopPushOnSignOut();
    try {
      const r = await http.post<{ endSessionUrl: string | null }>('/api/session/signout');
      window.location.assign(r.endSessionUrl ?? '/signed-out');
    } catch (e) {
      fail(e);
    }
  };

  // What the admin sets for themselves: under the gear of the top bar, and in the account menu on a phone, whose bar has no room for both.
  const ownSettings: MenuProps['items'] = [
    { key: 'simplified', label: `${t('top.simplified')}: ${simplified ? t('common.yes') : t('common.no')}` },
    { key: 'theme', label: `${t('top.theme')}: ${mode === 'dark' ? t('top.themeDark') : t('top.themeLight')}` },
    { key: 'region', label: t('region.title') },
    { key: 'shortcuts', label: t('shortcuts.title') },
  ];
  const onTopMenu: MenuProps['onClick'] = ({ key }) => {
    if (key === 'signout') void signOut();
    else if (key === 'shortcuts') setShortcutsOpen(true);
    else if (key === 'api') navigate('/api-access');
    else if (key === 'simplified') save({ simplifiedView: !simplified });
    else if (key === 'theme') setMode(mode === 'dark' ? 'light' : 'dark');
    else if (key === 'region') setRegionOpen(true);
  };
  const accountMenu: MenuProps = {
    items: [
      ...(roomy ? [] : [...ownSettings, { type: 'divider' as const }]),
      { key: 'api', label: t('top.api') },
      { type: 'divider' },
      { key: 'signout', label: t('top.signOut') },
    ],
    onClick: onTopMenu,
  };

  const navigation = (
    <>
      <nav aria-label={t('nav.label')}>
        <Menu
          mode="inline"
          items={menuItems}
          // The rail of icons opens a section as a popup: Ant Design keeps that state itself.
          {...(roomy && collapsed ? {} : { openKeys: openSections, onOpenChange: setOpenSections })}
          selectedKeys={selected ? [entry ?? selected.key, ...(pinnedOnly ? [`pin:${selected.key}`] : [])] : []}
          onClick={({ key }) => {
            const k = key.startsWith('pin:') ? key.slice(4) : key;
            const item = all.find((n) => n.key === k);
            if (!item) return;
            navigate(item.path);
            setDrawerOpen(false);
            // Like a page load: keyboard and screen-reader users continue in the new page, not in the menu.
            requestAnimationFrame(() => document.getElementById('main')?.focus({ preventScroll: true }));
          }}
        />
      </nav>
      {open && (
        <Space orientation="vertical" className="ba-nav-tools">
          <Button type="text" icon={<EditOutlined />} onClick={() => setCustomizing(true)}>
            {t('nav.customize')}
          </Button>
          {pinned.length > 0 && (
            <Button type="text" icon={<EllipsisOutlined />} onClick={() => save({ navPinnedOnly: !pinnedOnly })}>
              {pinnedOnly ? t('nav.showAll') : t('nav.showPinned')}
            </Button>
          )}
          {canShorten && (
            <Button type="text" icon={<EllipsisOutlined />} aria-expanded={showAll} onClick={() => chooseAll(!showAll)}>
              {showAll ? t('nav.showLess') : t('nav.showAll')}
            </Button>
          )}
        </Space>
      )}
    </>
  );

  return (
    <Layout className="ba-root">
      <a className="ba-skip" href="#main">
        {t('app.skipToContent')}
      </a>
      <Header className="ba-header">
        <Space size="small" className="ba-header-left">
          {!roomy && (
            <Button type="text" className="ba-header-text" icon={<MenuOutlined />} aria-expanded={drawerOpen} aria-label={t('top.openNav')} onClick={() => setDrawerOpen(true)} />
          )}
          <Typography.Text strong className="ba-brand">
            {t('app.name')}
          </Typography.Text>
          {roomy && <Typography.Text className="ba-header-text ba-hide-narrow">{t('app.title')}</Typography.Text>}
        </Space>
        <div className="ba-header-center">{roomy && <AdminSearch me={me} />}</div>
        <Space size="middle" className="ba-header-actions">
          {!roomy && (
            <Button
              type="text"
              className="ba-header-text"
              icon={<SearchOutlined />}
              aria-expanded={searchOpen}
              aria-label={t('top.openSearch')}
              onClick={() => setSearchOpen(!searchOpen)}
            />
          )}
          <InstallAppButton />
          <NotificationBell />
          {roomy && (
            <Dropdown menu={{ items: ownSettings, onClick: onTopMenu }} trigger={['click']}>
              <Button type="text" className="ba-header-text" icon={<SettingOutlined />} aria-label={t('top.settings')} />
            </Dropdown>
          )}
          <HelpPanel me={me} asked={helpAsked} />
          <IdleGuard minutes={me.idleTimeoutMinutes} onSignOut={signOut} />
          <KeyboardShortcuts me={me} open={shortcutsOpen} onOpenChange={setShortcutsOpen} />
          <Dropdown menu={accountMenu} trigger={['click']}>
            <Button type="text" className="ba-header-text" icon={<UserOutlined />} aria-label={t('top.accountOf', { name: me.displayName ?? me.userPrincipalName })}>
              {/* Icon only on phones: a hidden label would still give the button text padding. */}
              {roomy && <span className="ba-hide-narrow">{me.displayName ?? me.userPrincipalName}</span>}
            </Button>
          </Dropdown>
        </Space>
      </Header>
      {!roomy && searchOpen && (
        <div className="ba-search-row">
          <AdminSearch me={me} />
        </div>
      )}
      {me.isSupportSession && <Alert banner type="warning" title={t('top.supportSession')} />}
      {me.partner && (
        <Alert
          banner
          type="info"
          title={t('top.partnerSession', { name: me.partner.name })}
          action={
            <Button size="small" onClick={() => void leavePartner()}>
              {t('top.leavePartner')}
            </Button>
          }
        />
      )}
      <Layout>
        {roomy && (
          <Sider collapsible collapsed={collapsed} collapsedWidth={48} trigger={null} width={264} className="ba-sider" aria-label={t('nav.label')}>
            <Button
              type="text"
              className="ba-nav-toggle"
              icon={<MenuOutlined />}
              onClick={() => setCollapsed(!collapsed)}
              aria-expanded={!collapsed}
              aria-label={collapsed ? t('top.expand') : t('top.collapse')}
            />
            {navigation}
          </Sider>
        )}
        {!roomy && (
          <Drawer placement="left" open={drawerOpen} onClose={() => setDrawerOpen(false)} size={280} title={t('app.name')} className="ba-nav-drawer">
            {navigation}
          </Drawer>
        )}
        {regionOpen && <LanguageRegion me={me} onClose={() => setRegionOpen(false)} />}
        {customizing && (
          <CustomizeNav
            navigation={visible}
            pinned={prefs.pinnedNav.filter((k) => all.some((n) => n.key === k))}
            pinnedOnly={prefs.navPinnedOnly}
            onClose={() => setCustomizing(false)}
            onSave={(pinnedNav, navPinnedOnly) => {
              save({ pinnedNav, navPinnedOnly });
              setCustomizing(false);
            }}
          />
        )}
        <Content id="main" tabIndex={-1} className="ba-content">
          <OfflineNotice />
          <div className={trail?.path === '/' ? 'ba-trail-row ba-trail-home' : 'ba-trail-row'}>
            <PageTrail page={trail} />
            {roomy && trail && (
              <Button type="text" size="small" icon={mode === 'dark' ? <SunOutlined /> : <MoonOutlined />} onClick={() => setMode(mode === 'dark' ? 'light' : 'dark')}>
                {mode === 'dark' ? t('top.light') : t('top.dark')}
              </Button>
            )}
          </div>
          {children}
          <GiveFeedback onHelp={can(me, 'SupportRead') || can(me, 'SupportWrite') ? () => setHelpAsked((n) => n + 1) : undefined} />
        </Content>
      </Layout>
    </Layout>
  );
}
