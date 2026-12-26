import { useRef, useState } from 'react';
import { App, Button, Card, Drawer, Dropdown, List, Masonry, Space, Typography } from 'antd';
import { AppstoreAddOutlined, DownOutlined, EllipsisOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { can, useSavePrefs, type HomeCard, type Me } from '../../api/me';
import { errorText } from '../../components/Gated';
import { CardBody } from './HomeCards';
import { QuickActions } from './QuickActions';
import { SimplifiedHome } from './SimplifiedHome';

/** Where each home card leads and who may see it (same permissions as the server navigation). */
const cardTargets: Record<string, { path: string; permission: string }> = {
  users: { path: '/users', permission: 'UsersRead' },
  billing: { path: '/billing', permission: 'BillingRead' },
  domains: { path: '/setup/domains', permission: 'DomainsRead' },
  health: { path: '/health', permission: 'HealthRead' },
  messages: { path: '/messages', permission: 'MessagesRead' },
  recommended: { path: '/recommendations', permission: 'AdminCenter' },
  support: { path: '/support', permission: 'SupportRead' },
  setup: { path: '/setup', permission: 'DomainsRead' },
  products: { path: '/admin-centers', permission: 'AdminCenter' },
  dataLocation: { path: '/settings/profile', permission: 'SettingsRead' },
};

const defaultLayout: HomeCard[] = Object.keys(cardTargets).map((key) => ({ key, visible: true }));

/** Moves a card next to where another one is shown; hidden cards keep their place between them. */
function moved(layout: HomeCard[], from: string, to: string): HomeCard[] {
  const target = layout.findIndex((c) => c.key === to);
  const card = layout.find((c) => c.key === from);
  if (!card || target < 0 || from === to) return layout;
  const next = layout.filter((c) => c.key !== from);
  next.splice(target, 0, card);
  return next;
}

/**
 * Home (spec 6.1), as in the Microsoft 365 admin center: one row of commands (view, everyday actions, "Add cards"), then cards that
 * are moved, removed and added in place; the layout is kept per person on the server. The simplified view shows the everyday lists
 * instead of the cards.
 */
export function HomePage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const savePrefs = useSavePrefs();
  const [adding, setAdding] = useState(false);
  const [dragged, setDragged] = useState<string | null>(null);
  const addButton = useRef<HTMLButtonElement>(null);
  // A change made while another is on its way builds on that one.
  const prefs = savePrefs.isPending ? savePrefs.variables : me.prefs;
  const save = (change: Partial<Me['prefs']>) => savePrefs.mutate({ ...prefs, ...change }, { onError: (e) => void message.error(errorText(t, e)) });
  const saveLayout = (homeLayout: HomeCard[]) => save({ homeLayout });

  const allowed = prefs.homeLayout.filter((c) => cardTargets[c.key] && can(me, cardTargets[c.key].permission));
  const shown = allowed.filter((c) => c.visible);
  const hidden = allowed.filter((c) => !c.visible);
  const simplified = me.prefs.simplifiedView;
  const title = (key: string) => t(`home.cards.${key}.title`);

  const show = (key: string, visible: boolean) => saveLayout(prefs.homeLayout.map((c) => (c.key === key ? { ...c, visible } : c)));

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('home.greeting', { name: me.displayName ?? me.userPrincipalName ?? '' })}
      </Typography.Title>
      <div className="ba-command-row">
        <Space wrap className="ba-toolbar ba-commands">
          <Dropdown
            trigger={['click']}
            menu={{
              selectedKeys: [simplified ? 'simplified' : 'dashboard'],
              items: [
                { key: 'dashboard', label: t('top.dashboard') },
                { key: 'simplified', label: t('top.simplified') },
              ],
              onClick: ({ key }) => save({ simplifiedView: key === 'simplified' }),
            }}
          >
            <Button icon={<DownOutlined />} iconPlacement="end" aria-label={`${t('home.view')}: ${simplified ? t('top.simplified') : t('top.dashboard')}`}>
              {simplified ? t('top.simplified') : t('top.dashboard')}
            </Button>
          </Dropdown>
          <QuickActions me={me} />
          {!simplified && (
            <Button ref={addButton} icon={<AppstoreAddOutlined />} onClick={() => setAdding(true)}>
              {t('home.addCards')}
            </Button>
          )}
        </Space>
      </div>
      {simplified ? (
        <>
          <SimplifiedHome me={me} />
          {shown.some((c) => c.key === 'recommended') && (
            <Card title={<h2 className="ba-card-title">{title('recommended')}</h2>} extra={<Link to={cardTargets.recommended.path}>{t('home.open')}</Link>} className="ba-gap">
              <CardBody cardKey="recommended" me={me} />
            </Card>
          )}
        </>
      ) : (
        /* Cards of different heights pack without holes, in the admin's order. */
        <Masonry
          fresh // card data loads later and changes the heights
          className="ba-home-cards"
          columns={{ xs: 1, md: 2, xl: 3 }}
          gutter={16}
          items={shown.map((c, i) => ({ key: c.key, data: { c, i } }))}
          itemRender={({ data: { c, i } }) => (
            <Card
              onDragOver={(e) => {
                if (dragged) e.preventDefault();
              }}
              onDrop={(e) => {
                e.preventDefault();
                if (dragged && dragged !== c.key) saveLayout(moved(prefs.homeLayout, dragged, c.key));
                setDragged(null);
              }}
              title={
                <h2
                  className="ba-card-title ba-card-drag"
                  title={t('home.drag')}
                  draggable
                  onDragStart={(e) => {
                    e.dataTransfer.setData('text/plain', c.key);
                    setDragged(c.key);
                  }}
                  onDragEnd={() => setDragged(null)}
                >
                  {title(c.key)}
                </h2>
              }
              extra={
                <Space size="small">
                  <Link to={cardTargets[c.key].path}>{t('home.open')}</Link>
                  <Dropdown
                    trigger={['click']}
                    menu={{
                      items: [
                        { key: 'up', label: t('home.moveUp'), disabled: i === 0 },
                        { key: 'down', label: t('home.moveDown'), disabled: i === shown.length - 1 },
                        { key: 'remove', label: t('home.removeCard') },
                      ],
                      onClick: ({ key }) => {
                        if (key !== 'remove') return saveLayout(moved(prefs.homeLayout, c.key, shown[i + (key === 'up' ? -1 : 1)].key));
                        show(c.key, false);
                        // The card takes its button with it: the keyboard goes on where the card can be put back.
                        addButton.current?.focus();
                      },
                    }}
                  >
                    <Button type="text" size="small" icon={<EllipsisOutlined />} aria-label={t('home.cardMore', { name: title(c.key) })} />
                  </Dropdown>
                </Space>
              }
            >
              <CardBody cardKey={c.key} me={me} />
            </Card>
          )}
        />
      )}
      <Drawer
        open={adding}
        onClose={() => setAdding(false)}
        title={t('home.addCards')}
        size={420}
        destroyOnHidden
        footer={
          <Button onClick={() => saveLayout(defaultLayout)} loading={savePrefs.isPending}>
            {t('home.reset')}
          </Button>
        }
      >
        <Typography.Paragraph type="secondary">{t('home.addCardsHelp')}</Typography.Paragraph>
        <List
          dataSource={hidden}
          locale={{ emptyText: t('home.noMoreCards') }}
          renderItem={(c) => (
            <List.Item actions={[<Button key="add" type="text" icon={<PlusOutlined />} aria-label={t('home.addCard', { name: title(c.key) })} onClick={() => show(c.key, true)} />]}>
              <List.Item.Meta title={title(c.key)} description={t(`home.cards.${c.key}.body`)} />
            </List.Item>
          )}
        />
      </Drawer>
    </div>
  );
}
