import { useState } from 'react';
import { App, Button, Card, Masonry, Space, Typography } from 'antd';
import { ArrowDownOutlined, ArrowUpOutlined, EyeInvisibleOutlined, EyeOutlined } from '@ant-design/icons';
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

/** Home (spec 6.1): cards the admin can reorder and hide; the layout is kept per person on the server. */
export function HomePage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const savePrefs = useSavePrefs();
  const [editing, setEditing] = useState(false);
  const [draft, setDraft] = useState<HomeCard[]>(me.prefs.homeLayout);
  const layout = (editing ? draft : me.prefs.homeLayout).filter((c) => cardTargets[c.key] && can(me, cardTargets[c.key].permission));

  const move = (i: number, d: -1 | 1) => {
    const next = [...draft];
    const a = next.findIndex((c) => c.key === layout[i].key);
    const b = next.findIndex((c) => c.key === layout[i + d]?.key);
    if (a < 0 || b < 0) return;
    [next[a], next[b]] = [next[b], next[a]];
    setDraft(next);
  };
  const toggle = (key: string) => setDraft(draft.map((c) => (c.key === key ? { ...c, visible: !c.visible } : c)));

  return (
    <div className="ba-page">
      <Space className="ba-page-head" wrap>
        <Typography.Title level={1} className="ba-h1">
          {t('home.greeting', { name: me.displayName ?? me.userPrincipalName ?? '' })}
        </Typography.Title>
        {editing ? (
          <Space>
            <Button onClick={() => setDraft(defaultLayout)}>{t('home.reset')}</Button>
            <Button onClick={() => setEditing(false)}>{t('home.cancel')}</Button>
            <Button
              type="primary"
              loading={savePrefs.isPending}
              onClick={() => savePrefs.mutate({ ...me.prefs, homeLayout: draft }, { onSuccess: () => setEditing(false), onError: (e) => void message.error(errorText(t, e)) })}
            >
              {t('home.save')}
            </Button>
          </Space>
        ) : (
          <Button
            onClick={() => {
              setDraft(me.prefs.homeLayout);
              setEditing(true);
            }}
          >
            {t('home.customize')}
          </Button>
        )}
      </Space>
      {!editing && <QuickActions me={me} />}
      {!editing && me.prefs.simplifiedView && <SimplifiedHome me={me} />}
      {/* Cards of different heights pack without holes, in the admin's order. */}
      <Masonry
        fresh // card data loads later and changes the heights
        className="ba-home-cards"
        columns={{ xs: 1, md: 2, xl: 3 }}
        gutter={16}
        items={layout.filter((c) => editing || c.visible).map((c, i) => ({ key: c.key, data: { c, i } }))}
        itemRender={({ data: { c, i } }) => (
              <Card
                title={<h2 className="ba-card-title">{t(`home.cards.${c.key}.title`)}</h2>}
                className={c.visible ? undefined : 'ba-card-hidden'}
                extra={
                  editing ? (
                    <Space>
                      <Button size="small" icon={<ArrowUpOutlined />} aria-label={t('home.moveUp')} disabled={i === 0} onClick={() => move(i, -1)} />
                      <Button size="small" icon={<ArrowDownOutlined />} aria-label={t('home.moveDown')} disabled={i === layout.length - 1} onClick={() => move(i, 1)} />
                      <Button
                        size="small"
                        icon={c.visible ? <EyeInvisibleOutlined /> : <EyeOutlined />}
                        aria-label={c.visible ? t('home.hideCard') : t('home.showCard')}
                        onClick={() => toggle(c.key)}
                      />
                    </Space>
                  ) : (
                    <Link to={cardTargets[c.key].path}>{t('home.open')}</Link>
                  )
                }
              >
                {editing ? <Typography.Paragraph>{t(`home.cards.${c.key}.body`)}</Typography.Paragraph> : <CardBody cardKey={c.key} me={me} />}
              </Card>
        )}
      />
    </div>
  );
}
