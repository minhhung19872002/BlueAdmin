import { Button, List, Space, Spin, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { can, type Me } from '../../api/me';
import { useBilling, useLicenseRequests, useDomainList, useSetupGuide } from '../../api/billing';
import { useHealth, usePosts, useSupportList } from '../../api/service';
import { useUsers } from '../../api/users';
import { useOrgProfile } from '../../api/products';
import { recText, useHomeSummary, type Metric } from '../../api/insights';
import { SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { formatBytes, formatDate, formatNumber } from '../../lib/format';
import { serviceName, statusColor } from '../health/healthFormat';

const severityColor: Record<string, string> = { CRITICAL: 'error', WARNING: 'warning', INFO: 'processing' };

/** Each card loads its own source, so one failing source only affects its card (spec 13.3). */
export function CardBody({ cardKey, me }: { cardKey: string; me: Me }) {
  switch (cardKey) {
    case 'users':
      return <UsersCard me={me} />;
    case 'billing':
      return <BillingCard me={me} />;
    case 'domains':
      return <DomainsCard />;
    case 'health':
      return <HealthCard />;
    case 'messages':
      return <MessagesCard me={me} />;
    case 'recommended':
      return <RecommendedCard />;
    case 'support':
      return <SupportCard />;
    case 'setup':
      return <SetupCard />;
    case 'products':
      return <ProductsCard me={me} />;
    case 'dataLocation':
      return <DataLocationCard />;
    default:
      return null;
  }
}

/** Where the organization's data is kept (docs/11 M-011): BlueID's read-only dataRegion (contract 1.30, B-25). */
function DataLocationCard() {
  const { t } = useTranslation();
  const q = useOrgProfile();
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const region = q.data.settings.value?.dataRegion ?? q.data.tenant.value?.dataRegion ?? null;
  if (!q.data.tenant.ok && !region) return <SourceState result={q.data.tenant} onRetry={() => void q.refetch()} />;
  return (
    <Space orientation="vertical">
      <Big value={region ?? '—'} label={t('home.cards.dataLocation.region')} />
      <Typography.Text type="secondary">{t('home.cards.dataLocation.help')}</Typography.Text>
    </Space>
  );
}

function Big({ value, label }: { value: string | number; label: string }) {
  return (
    <div>
      <Typography.Text className="ba-big-number">{value}</Typography.Text>
      <Typography.Text type="secondary"> {label}</Typography.Text>
    </div>
  );
}

function UsersCard({ me }: { me: Me }) {
  const { t } = useTranslation();
  const q = useUsers({ view: 'active', search: '', orderBy: 'displayName', top: 1, cursor: null });
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  return (
    <Space orientation="vertical">
      {q.data.users.ok ? <Big value={q.data.count ?? '—'} label={t('home.cards.users.count', { count: q.data.count ?? 0 })} /> : <SourceState result={q.data.users} onRetry={() => void q.refetch()} />}
      <Space wrap>
        {can(me, 'UsersWrite') && <Link to="/users?add=1">{t('home.cards.users.add')}</Link>}
        {can(me, 'UsersResetPassword') && <Link to="/users">{t('home.cards.users.resetPassword')}</Link>}
      </Space>
    </Space>
  );
}

function BillingCard({ me }: { me: Me }) {
  const { t } = useTranslation();
  const q = useBilling();
  const waiting = useLicenseRequests('PENDING', can(me, 'LicensesWrite')).data?.value?.length ?? 0;
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const skus = q.data.products.flatMap((p) => p.skus);
  return (
    <Space orientation="vertical">
      <Big value={skus.length} label={t('home.cards.billing.skus', { count: skus.length })} />
      {skus[0] && !skus[0].seats.ok && <SourceState result={skus[0].seats} onRetry={() => void q.refetch()} />}
      {waiting > 0 && <Link to="/billing/licenses?tab=requests">{t('home.cards.billing.requests', { count: waiting })}</Link>}
    </Space>
  );
}

function DomainsCard() {
  const { t } = useTranslation();
  const q = useDomainList();
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data.domains.ok) return <SourceState result={q.data.domains} onRetry={() => void q.refetch()} />;
  const list = q.data.domains.value ?? [];
  const unverified = list.filter((d) => !d.verified).length;
  return (
    <Space orientation="vertical">
      <Big value={list.length} label={t('home.cards.domains.count', { count: list.length })} />
      {unverified > 0 ? <Tag color="warning">{t('home.cards.domains.unverified', { count: unverified })}</Tag> : <Tag color="success">{t('home.cards.domains.allVerified')}</Tag>}
    </Space>
  );
}

function HealthCard() {
  const { t } = useTranslation();
  const q = useHealth();
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const bad = q.data.services.filter((s) => s.status !== 'Operational');
  return (
    <Space orientation="vertical">
      <Big value={q.data.open.length} label={t('home.cards.health.open', { count: q.data.open.length })} />
      <Space wrap>
        {bad.length === 0 ? (
          <Tag color="success">{t('home.cards.health.allHealthy')}</Tag>
        ) : (
          bad.map((s) => (
            <Tag key={s.service} color={statusColor[s.status]}>
              {`${serviceName(t, s)}: ${t(`health.status.${s.status}`)}`}
            </Tag>
          ))
        )}
      </Space>
    </Space>
  );
}

function MessagesCard({ me }: { me: Me }) {
  const { t } = useTranslation();
  const q = usePosts({ view: 'unread', service: '', category: '', tag: '', q: '', skip: 0 });
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  return (
    <Space orientation="vertical" className="ba-full">
      <Big value={q.data.unread} label={t('home.cards.messages.unread', { count: q.data.unread })} />
      <List
        size="small"
        dataSource={q.data.items.slice(0, 3)}
        renderItem={(p) => (
          <List.Item>
            <Link to={`/messages/${p.id}`}>{p.title}</Link>
            <Typography.Text type="secondary" className="ba-nowrap">{formatDate(p.publishedAt, me.locale, me.timeZone)}</Typography.Text>
          </List.Item>
        )}
      />
    </Space>
  );
}

function RecommendedCard() {
  const { t } = useTranslation();
  const q = useHomeSummary(true);
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const open = q.data.recommendations.filter((r) => !r.dismissed);
  return (
    <Space orientation="vertical" className="ba-full">
      <Big value={open.length} label={t('home.cards.recommended.count', { count: open.length })} />
      <List
        size="small"
        dataSource={open.slice(0, 4)}
        renderItem={(r) => (
          <List.Item>
            <Space>
              <Tag color={severityColor[r.severity]}>{t(`recommended.severity.${r.severity}`)}</Tag>
              {r.path ? (
                <Link to={r.path}>{recText(t, r).title}</Link>
              ) : (
                <Typography.Link href={r.url ?? undefined} target="_blank" rel="noopener noreferrer">
                  {recText(t, r).title}
                </Typography.Link>
              )}
              <Typography.Text type="secondary">{r.productName}</Typography.Text>
            </Space>
          </List.Item>
        )}
      />
    </Space>
  );
}

function SupportCard() {
  const { t } = useTranslation();
  const q = useSupportList(false, { status: 'open' });
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const waiting = q.data.items.filter((r) => r.status === 'WaitingCustomer').length;
  return (
    <Space orientation="vertical">
      <Big value={q.data.more ? `${q.data.items.length}+` : q.data.items.length} label={t('home.cards.support.open', { count: q.data.items.length })} />
      {waiting > 0 && <Tag color="warning">{t('home.cards.support.waiting', { count: waiting })}</Tag>}
      <Link to="/support">{t('support.new')}</Link>
    </Space>
  );
}

function SetupCard() {
  const { t } = useTranslation();
  const q = useSetupGuide();
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  return <Big value={`${q.data.done}/${q.data.total}`} label={t('home.cards.setup.done')} />;
}

function metricText(m: Metric, locale: string) {
  if (m.value === null) return '—';
  const v = m.unit === 'bytes' ? formatBytes(m.value, locale) : m.unit === 'percent' ? `${formatNumber(m.value, locale)}%` : formatNumber(m.value, locale);
  if (m.limit === null || m.limit === undefined) return v;
  return `${v} / ${m.unit === 'bytes' ? formatBytes(m.limit, locale) : formatNumber(m.limit, locale)}`;
}

function ProductsCard({ me }: { me: Me }) {
  const { t } = useTranslation();
  const q = useHomeSummary(true);
  if (q.isPending) return <Spin />;
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  return (
    <Space orientation="vertical" className="ba-full">
      {q.data.products.map((p) => (
        <div key={p.product}>
          <Typography.Text strong>{p.name}</Typography.Text>
          {p.metrics.ok ? (
            (p.metrics.value ?? []).map((m) => (
              <div key={m.key} className="ba-metric">
                <Typography.Text type="secondary">{m.labelKey ? t(m.labelKey, { defaultValue: m.label ?? m.key }) : (m.label ?? m.key)}</Typography.Text>
                <Typography.Text>{metricText(m, me.locale)}</Typography.Text>
              </div>
            ))
          ) : (
            <SourceState result={p.metrics} systemName={p.name} onRetry={() => void q.refetch()} />
          )}
          {p.adminUrl && (
            <Button type="link" size="small" className="ba-link-cell" href={p.adminUrl} target="_blank" rel="noopener noreferrer">
              {p.name}
            </Button>
          )}
        </div>
      ))}
    </Space>
  );
}
