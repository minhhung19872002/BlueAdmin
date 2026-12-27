import { useMemo, useState } from 'react';
import { Alert, Button, Card, Checkbox, Col, Popover, Row, Segmented, Select, Space, Spin, Statistic, Table, Tag, Typography } from 'antd';
import { SettingOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import type { TFunction } from 'i18next';
import { Link, useSearchParams } from 'react-router-dom';
import type { Me } from '../../api/me';
import { reportCsvUrl, useActiveUsers, useReport, useReportCatalog, type ReportColumn, type ReportDefinition } from '../../api/insights';
import { ExportButton } from '../../components/ExportButton';
import { ErrorView } from '../../components/Pages';
import { LineChart } from '../../components/LineChart';
import { SourceState } from '../../components/SourceState';
import { signInFailure } from '../../lib/signInFailure';
import { keep, readHiddenByReport } from '../../lib/hiddenColumns';
import { ActiveUserDetails } from './ActiveUserDetails';
import { GroupActivity } from './GroupActivity';
import { formatBytes, formatDate, formatDateTime, formatNumber } from '../../lib/format';

const periods = ['D7', 'D30', 'D90', 'D180'];
/** BlueAdmin's own report across the products (docs/11 M-251); their activity per person covers 7 or 30 days. */
const BY_PERSON = 'ALL/activeUserDetails';
/** Collaboration groups across the products (docs/11 M-260). */
const BY_GROUP = 'ALL/groupActivity';

/** Columns an admin hid, per report ("product/name"), kept in this browser (docs/11 M-250). */
const HIDDEN_KEY = 'ba-report-hidden-columns';

/** Columns of BlueID's reports whose cells are codes with words of their own; anything else is shown as it came. */
const codeColumns = new Set(['result', 'kind', 'method']);

/** Cell text by the column's declared type (contract 10). Dates are UTC days, shown as dates. */
export function cell(c: ReportColumn, v: unknown, me: Me, t: TFunction): string {
  if (v === null || v === undefined) return '';
  if (typeof v === 'boolean') return t(v ? 'common.yes' : 'common.no');
  if (c.type === 'datetime' && typeof v === 'string') return formatDateTime(v, me.locale, me.timeZone);
  if (typeof v === 'object') {
    const o = v as { displayName?: string; userPrincipalName?: string; url?: string };
    return c.type === 'user' ? `${o.displayName ?? ''}${o.userPrincipalName && o.userPrincipalName !== o.displayName ? ` (${o.userPrincipalName})` : ''}` : (o.displayName ?? o.url ?? '');
  }
  if (typeof v === 'number') return c.type === 'bytes' ? formatBytes(v, me.locale) : c.type === 'percent' ? `${formatNumber(v, me.locale)}%` : formatNumber(v, me.locale);
  if (c.type === 'date' && typeof v === 'string') return formatDate(`${v}T00:00:00Z`, me.locale, 'UTC');
  if (c.labelKey?.startsWith('reports.identity.col.') && codeColumns.has(c.key)) return t(`reports.identity.value.${String(v)}`, { defaultValue: String(v) });
  if (c.labelKey === 'reports.identity.col.failureCode') return signInFailure(t, String(v));
  return String(v);
}

/** Usage reports (spec 6.9): active users of every product and a list of all reports; `?report=product/name` is one report's own page. */
export function ReportsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const colLabel = (c: ReportColumn) => (c.labelKey ? t(c.labelKey, { defaultValue: c.label ?? c.key }) : (c.label ?? c.key));
  const [period, setPeriod] = useState('D30');
  const [params, setParams] = useSearchParams();
  const selected = params.get('report') ?? undefined;
  const setSelected = (v: string) => setParams({ report: v });
  const reportTitle = (r: ReportDefinition) => (r.titleKey ? t(r.titleKey, { defaultValue: r.title ?? r.name }) : (r.title ?? r.name));
  const [asTable, setAsTable] = useState(false);
  const [hidden, setHidden] = useState<Record<string, string[]>>(() => readHiddenByReport(HIDDEN_KEY));
  const catalog = useReportCatalog();
  const active = useActiveUsers(period);
  const day = (v: string) => formatDate(`${v}T00:00:00Z`, me.locale, 'UTC');

  const options = useMemo(
    () => [
      { label: t('reports.details.service'), options: [{ value: BY_PERSON, label: t('reports.details.title') }, { value: BY_GROUP, label: t('reports.groups.title') }] },
      ...(catalog.data?.products ?? [])
        .filter((p) => p.reports.ok)
        .map((p) => ({
          label: t(`systems.${p.product}`, { defaultValue: p.name }),
          options: (p.reports.value ?? []).map((r) => ({ value: `${p.product}/${r.name}`, label: reportTitle(r) })),
        })),
    ],
    [catalog.data, t],
  );
  const byPerson = selected === BY_PERSON;
  const byGroup = selected === BY_GROUP;
  const [product, name] = byPerson || byGroup ? [] : (selected?.split('/') ?? []);
  const def = catalog.data?.products.find((p) => p.product === product)?.reports.value?.find((r) => r.name === name);
  const personPeriod = period === 'D7' ? 'D7' : 'D30';
  const usablePeriod = def && !def.periods.includes(period) ? (def.periods[0] ?? period) : period;
  const report = useReport(product, name, usablePeriod, null);
  const allColumns = report.data?.data.columns ?? [];
  const hiddenHere = selected ? (hidden[selected] ?? []) : [];
  const shownColumns = allColumns.filter((c) => !hiddenHere.includes(c.key));
  const chooseColumns = (visible: string[]) => {
    if (!selected || visible.length === 0) return;
    const next = { ...hidden, [selected]: allColumns.map((c) => c.key).filter((k) => !visible.includes(k)) };
    setHidden(next);
    keep(HIDDEN_KEY, next);
  };

  // Lines share a chart only when they share a unit.
  const chartColumns = (report.data?.data.columns ?? []).filter((c) => c.chart);
  const charts = [
    { unit: undefined, columns: chartColumns.filter((c) => c.type !== 'bytes' && c.type !== 'percent') },
    { unit: 'bytes' as const, columns: chartColumns.filter((c) => c.type === 'bytes') },
    { unit: 'percent' as const, columns: chartColumns.filter((c) => c.type === 'percent') },
  ].filter((g) => g.columns.length > 0);

  const okSeries = (active.data?.series ?? []).filter((s) => s.values.ok);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.reports.usage')}
      </Typography.Title>
      <Space wrap className="ba-toolbar">
        <Select className="ba-filter-select" aria-label={t('reports.period')} value={byPerson ? personPeriod : period} onChange={setPeriod} options={(byPerson ? ['D7', 'D30'] : periods).map((p) => ({ value: p, label: t(`reports.past.${p}`) }))} />
        {!byPerson && !byGroup && (
          <Segmented aria-label={t('reports.view')} value={asTable ? 'table' : 'chart'} onChange={(v) => setAsTable(v === 'table')}
            options={[{ value: 'chart', label: t('reports.chart') }, { value: 'table', label: t('reports.table') }]} />
        )}
      </Space>
      {catalog.data && (
        <Alert
          className="ba-gap"
          type="info"
          showIcon
          title={catalog.data.concealNames ? t('reports.concealed') : t('reports.notConcealed')}
          action={<Link to="/settings/profile?setting=reportPrivacy">{t('reports.privacySetting')}</Link>}
        />
      )}
      {!selected && okSeries.length > 0 && (
        <Row gutter={[16, 16]} className="ba-gap">
          {okSeries.map((s) => {
            const values = s.values.value ?? [];
            const last = values.reduce<number>((at, v, i) => (v === null ? at : i), -1);
            return (
              <Col key={s.product} xs={24} sm={12} xl={6}>
                <Card size="small" title={s.name} extra={<Link to={`/reports?report=${encodeURIComponent(`${s.product}/activeUsers`)}`} aria-label={t('reports.card.moreFor', { product: s.name })}>{t('reports.card.more')}</Link>}>
                  <Statistic title={last < 0 ? t('reports.noData') : t('reports.card.activeOn', { date: day(active.data!.dates[last]) })} value={last < 0 ? '—' : formatNumber(values[last]!, me.locale)} />
                </Card>
              </Col>
            );
          })}
        </Row>
      )}
      {!selected && (
      <Card>
        {active.isError && <ErrorView error={active.error} onRetry={() => void active.refetch()} />}
        {active.isPending && <Spin />}
        {active.data &&
          (asTable ? (
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
            <Table
              size="small"
              rowKey="date"
              pagination={false}
              scroll={{ y: 360 }}
              dataSource={active.data.dates.map((d, i) => ({ date: d, ...Object.fromEntries(okSeries.map((s) => [s.product, s.values.value?.[i] ?? null])) }))}
              columns={[
                { title: t('reports.date'), dataIndex: 'date', render: (v: string) => day(v) },
                ...okSeries.map((s) => ({ title: s.name, dataIndex: s.product, render: (v: number | null) => (v === null ? '' : formatNumber(v, me.locale)) })),
              ]}
            />
            </div>
          ) : (
            <LineChart
              title={t('reports.activeUsers')}
              x={active.data.dates}
              series={okSeries.map((s) => ({ key: s.product, label: s.name, values: s.values.value ?? [] }))}
              locale={me.locale}
              formatX={day}
            />
          ))}
        <Space orientation="vertical" className="ba-full">
          {(active.data?.series ?? [])
            .filter((s) => !s.values.ok)
            .map((s) => (
              <SourceState key={s.product} result={s.values} systemName={s.name} onRetry={() => void active.refetch()} />
            ))}
        </Space>
      </Card>
      )}

      <Typography.Title level={2} className="ba-h3">
        {byPerson ? t('reports.details.title') : byGroup ? t('reports.groups.title') : def ? reportTitle(def) : t('reports.productReports')}
      </Typography.Title>
      {catalog.isError && <ErrorView error={catalog.error} onRetry={() => void catalog.refetch()} />}
      <Space orientation="vertical" className="ba-full">
        {(catalog.data?.products ?? [])
          .filter((p) => !p.reports.ok)
          .map((p) => (
            <SourceState key={p.product} result={p.reports} systemName={p.name} onRetry={() => void catalog.refetch()} />
          ))}
      </Space>
      <div className="ba-command-row">
      <Space wrap className="ba-toolbar ba-commands">
        {selected && <Link to="/reports">{t('reports.all')}</Link>}
        <Select className="ba-report-select" showSearch optionFilterProp="label" placeholder={t('reports.choose')} aria-label={t('reports.choose')} value={def || byPerson || byGroup ? selected : undefined} onChange={setSelected} options={options} />
        {def && product && name && (
          <ExportButton href={reportCsvUrl(product, name, usablePeriod)}>
            {t('reports.exportCsv')}
          </ExportButton>
        )}
        {def && allColumns.length > 0 && (
          <Popover
            trigger="click"
            title={t('reports.columns')}
            content={
              <Checkbox.Group
                className="ba-vertical"
                value={shownColumns.map((c) => c.key)}
                onChange={(v) => chooseColumns(v as string[])}
                options={allColumns.map((c) => ({ value: c.key, label: colLabel(c), disabled: shownColumns.length === 1 && !hiddenHere.includes(c.key) }))}
              />
            }
          >
            <Button icon={<SettingOutlined />}>{t('reports.columns')}</Button>
          </Popover>
        )}
        {def && usablePeriod !== period && <Tag>{t(`reports.periods.${usablePeriod}`)}</Tag>}
      </Space>
      </div>
      {!selected && !catalog.isError && (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('reports.productReports')}>
          <Table
            rowKey="value"
            loading={catalog.isPending}
            pagination={false}
            dataSource={options.flatMap((g) => g.options.map((o) => ({ ...o, service: g.label })))}
            columns={[
              { title: t('reports.col.report'), key: 'report', render: (_, r) => <Link to={`/reports?report=${encodeURIComponent(r.value)}`}>{r.label}</Link> },
              { title: t('reports.col.service'), dataIndex: 'service' },
            ]}
          />
        </div>
      )}
      {def?.description && <Typography.Paragraph type="secondary">{def.description}</Typography.Paragraph>}
      {byPerson && <ActiveUserDetails me={me} period={personPeriod} />}
      {byGroup && <GroupActivity me={me} period={period} />}
      {selected && !byPerson && !byGroup && report.isPending && <Spin />}
      {report.isError && <ErrorView error={report.error} onRetry={() => void report.refetch()} />}
      {report.data && (
        <>
          {report.data.data.dataLatencyHours ? <Typography.Paragraph type="secondary">{t('reports.latency', { hours: report.data.data.dataLatencyHours })}</Typography.Paragraph> : null}
          {def?.kind === 'DAILY' && !asTable && charts.map((g) => (
            <Card key={g.unit ?? 'number'} className="ba-gap">
              <LineChart
                title={charts.length > 1 ? `${reportTitle(def)}: ${g.columns.map(colLabel).join(', ')}` : reportTitle(def)}
                unit={g.unit}
                x={[...report.data.data.rows].reverse().map((r) => String(r.date ?? ''))}
                series={g.columns.map((c) => ({ key: c.key, label: colLabel(c), values: [...report.data!.data.rows].reverse().map((r) => (typeof r[c.key] === 'number' ? (r[c.key] as number) : null)) }))}
                locale={me.locale}
                formatX={day}
              />
            </Card>
          ))}
          {report.data.data.nextCursor && <Alert className="ba-gap" type="info" showIcon title={t('reports.firstRows', { count: report.data.data.rows.length })} />}
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table
            size="small"
            loading={report.isFetching}
            rowKey={(_, i) => String(i)}
            dataSource={report.data.data.rows}
            columns={shownColumns.map((c) => ({ title: colLabel(c), key: c.key, render: (_: unknown, r: Record<string, unknown>) => cell(c, r[c.key], me, t) }))}
          />
          </div>
        </>
      )}
    </div>
  );
}
