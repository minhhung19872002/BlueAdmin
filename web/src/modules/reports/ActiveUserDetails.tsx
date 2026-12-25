import { useState } from 'react';
import { Alert, Button, Checkbox, Popover, Space, Spin, Table, type TableColumnsType } from 'antd';
import { DownloadOutlined, SettingOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import type { Me } from '../../api/me';
import { activeUserDetailsCsvUrl, useActiveUserDetails, type ActiveUserRow } from '../../api/insights';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { formatDate, formatDateTime, formatNumber } from '../../lib/format';

/** Columns an admin hid, kept in this browser like those of the products' reports (docs/11 M-250). */
const HIDDEN_KEY = 'ba-active-user-hidden-columns';
const readHidden = (): string[] => {
  try {
    return JSON.parse(localStorage.getItem(HIDDEN_KEY) ?? '[]') as string[];
  } catch {
    return [];
  }
};

/** Active users by person (docs/11 M-251): days active in each product, licenses, last sign-in. */
export function ActiveUserDetails({ me, period }: { me: Me; period: string }) {
  const { t } = useTranslation();
  const q = useActiveUserDetails(period);
  const [hidden, setHidden] = useState(readHidden);
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data) return <Spin />;
  const d = q.data;
  const answered = d.products.filter((p) => p.data.ok);
  const optional = [
    { key: 'licenses', title: t('users.col.licenses') },
    { key: 'lastSignInAt', title: t('users.col.lastSignInAt') },
    ...answered.flatMap((p) => [
      { key: `${p.product}:days`, title: t('reports.details.days', { product: p.name }) },
      ...(p.hasLastDay ? [{ key: `${p.product}:last`, title: t('reports.details.last', { product: p.name }) }] : []),
    ]),
  ];
  const text = (r: ActiveUserRow, key: string) => {
    if (key === 'licenses') return r.licenses.join(', ');
    if (key === 'lastSignInAt') return r.lastSignInAt ? formatDateTime(r.lastSignInAt, me.locale, me.timeZone) : '';
    const [product, what] = key.split(':');
    const a = r.activity[product];
    if (what === 'days') return formatNumber(a?.days ?? 0, me.locale);
    return a?.lastDay ? formatDate(`${a.lastDay}T00:00:00Z`, me.locale, 'UTC') : '';
  };
  const order = (a: ActiveUserRow, b: ActiveUserRow, key: string) => {
    if (key === 'lastSignInAt') return (a.lastSignInAt ?? '').localeCompare(b.lastSignInAt ?? '');
    const [product, what] = key.split(':');
    return what === 'days'
      ? (a.activity[product]?.days ?? 0) - (b.activity[product]?.days ?? 0)
      : (a.activity[product]?.lastDay ?? '').localeCompare(b.activity[product]?.lastDay ?? '');
  };
  const columns: TableColumnsType<ActiveUserRow> = [
    {
      title: t('users.col.displayName'),
      key: 'name',
      sorter: (a, b) => a.displayName.localeCompare(b.displayName, me.locale),
      render: (_, r) => (d.concealed ? r.displayName : <Link to={`/users/${r.id}`}>{r.displayName || r.userPrincipalName}</Link>),
    },
    ...(d.concealed ? [] : [{ title: t('users.col.userPrincipalName'), dataIndex: 'userPrincipalName', key: 'upn' }]),
    ...optional
      .filter((c) => !hidden.includes(c.key))
      .map((c) => ({
        title: c.title,
        key: c.key,
        sorter: c.key === 'licenses' ? undefined : (a: ActiveUserRow, b: ActiveUserRow) => order(a, b, c.key),
        render: (_: unknown, r: ActiveUserRow) => text(r, c.key),
      })),
  ];
  return (
    <Space orientation="vertical" className="ba-full">
      <div>{t('reports.details.help', { count: Number(period.slice(1)) })}</div>
      {d.activityOff && (
        <Alert type="info" showIcon title={t('reports.details.off')} action={<Link to="/settings/profile?setting=adoptionScore">{t('reports.privacySetting')}</Link>} />
      )}
      {d.products
        .filter((p) => !p.data.ok)
        .map((p) =>
          p.data.code === 'report_not_found' ? (
            <Alert key={p.product} type="info" showIcon title={t('reports.details.notProvided', { product: p.name })} />
          ) : (
            <SourceState key={p.product} result={p.data} systemName={p.name} onRetry={() => void q.refetch()} />
          ),
        )}
      {!d.people.ok ? (
        <SourceState result={d.people} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
      ) : (
        <>
          <Space wrap>
            <Button icon={<DownloadOutlined />} href={activeUserDetailsCsvUrl(period)}>
              {t('reports.exportCsv')}
            </Button>
            <Popover
              trigger="click"
              title={t('reports.columns')}
              content={
                <Checkbox.Group
                  className="ba-vertical"
                  value={optional.map((c) => c.key).filter((k) => !hidden.includes(k))}
                  options={optional.map((c) => ({ value: c.key, label: c.title }))}
                  onChange={(v) => {
                    const next = optional.map((c) => c.key).filter((k) => !v.includes(k));
                    setHidden(next);
                    try {
                      localStorage.setItem(HIDDEN_KEY, JSON.stringify(next));
                    } catch {
                      // The choice lasts for this visit.
                    }
                  }}
                />
              }
            >
              <Button icon={<SettingOutlined />}>{t('reports.columns')}</Button>
            </Popover>
          </Space>
          {d.truncated && <Alert type="info" showIcon title={t('reports.details.truncated', { count: d.people.value?.length ?? 0 })} />}
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('reports.details.title')}>
            <Table<ActiveUserRow> size="small" rowKey="id" loading={q.isFetching} dataSource={d.people.value ?? []} columns={columns} pagination={{ pageSize: 50, hideOnSinglePage: true, showSizeChanger: false }} />
          </div>
        </>
      )}
    </Space>
  );
}
