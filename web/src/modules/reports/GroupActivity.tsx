import { Alert, Space, Spin, Table, type TableColumnsType } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import type { Me } from '../../api/me';
import { groupActivityCsvUrl, useGroupActivity, type GroupActivityRow } from '../../api/insights';
import { ExportButton } from '../../components/ExportButton';
import { ErrorView } from '../../components/Pages';
import { PartialNotice } from '../../components/PartialNotice';
import { SourceState } from '../../components/SourceState';
import { formatBytes, formatDate, formatNumber } from '../../lib/format';

/** Activity of the collaboration groups across the products (docs/11 M-260, contract 10.6). */
export function GroupActivity({ me, period }: { me: Me; period: string }) {
  const { t } = useTranslation();
  const q = useGroupActivity(period);
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data) return <Spin />;
  const d = q.data;
  const columns: TableColumnsType<GroupActivityRow> = [
    {
      title: t('groups.col.name'),
      key: 'name',
      sorter: (a, b) => a.displayName.localeCompare(b.displayName, me.locale),
      render: (_, r) => (d.concealed ? r.displayName : <Link to={`/groups/${r.id}`}>{r.displayName}</Link>),
    },
    { title: t('groups.col.visibility'), dataIndex: 'visibility', key: 'visibility', render: (v: string | null) => (v ? t(`groups.visibility.${v}`, { defaultValue: v }) : '') },
    {
      title: t('reports.groups.lastActivity'),
      key: 'last',
      sorter: (a, b) => (a.lastActivity ?? '').localeCompare(b.lastActivity ?? ''),
      render: (_, r) => (r.lastActivity ? formatDate(`${r.lastActivity}T00:00:00Z`, me.locale, 'UTC') : ''),
    },
    ...d.products
      .filter((p) => p.data.ok)
      .flatMap((p) => p.columns)
      .map((c) => ({
        title: t(`reports.groups.${c}`),
        key: c,
        sorter: (a: GroupActivityRow, b: GroupActivityRow) => (a.values[c] ?? -1) - (b.values[c] ?? -1),
        render: (_: unknown, r: GroupActivityRow) => {
          const v = r.values[c];
          if (v === undefined) return '—';
          return c === 'storageUsed' ? formatBytes(v, me.locale) : formatNumber(v, me.locale);
        },
      })),
  ];
  return (
    <Space orientation="vertical" className="ba-full">
      <div>{t('reports.groups.help', { count: Number(period.slice(1)) })}</div>
      {d.products
        .filter((p) => !p.data.ok)
        .map((p) =>
          p.data.code === 'report_not_found' ? (
            <Alert key={p.product} type="info" showIcon title={t('reports.groups.notProvided', { product: p.name })} />
          ) : (
            <SourceState key={p.product} result={p.data} systemName={p.name} onRetry={() => void q.refetch()} />
          ),
        )}
      {!d.groups.ok ? (
        <SourceState result={d.groups} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
      ) : (
        <>
          <ExportButton href={groupActivityCsvUrl(period)}>{t('reports.exportCsv')}</ExportButton>
          <PartialNotice products={d.products.filter((p) => p.partial).map((p) => p.name)} />
          {d.truncated && <Alert type="info" showIcon title={t('reports.groups.truncated', { count: d.groups.value?.length ?? 0 })} />}
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('reports.groups.title')}>
            <Table<GroupActivityRow>
              size="small"
              rowKey="id"
              loading={q.isFetching}
              dataSource={d.groups.value ?? []}
              columns={columns}
              locale={{ emptyText: t('reports.groups.none') }}
              pagination={{ pageSize: 50, hideOnSinglePage: true, showSizeChanger: false }}
            />
          </div>
        </>
      )}
    </Space>
  );
}
