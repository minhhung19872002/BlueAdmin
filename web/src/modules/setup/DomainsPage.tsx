import { useState } from 'react';
import { Alert, Button, Space, Switch, Table, Tag, Typography } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { useDnsRecords, useDomainList, type DnsRecords, type Domain } from '../../api/billing';
import { SourceState } from '../../components/SourceState';
import { GatedButton } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';

const statusColor: Record<string, string> = { OK: 'success', MISSING: 'error', MISMATCH: 'warning', UNKNOWN: 'default' };

/** Domains of the tenant (BlueID) and the DNS records every product needs, merged in one table (spec 6.6). */
export function DomainsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { domain } = useParams();
  const list = useDomainList();
  if (domain) return <DomainRecords domain={domain} />;
  if (list.isError) return <ErrorView error={list.error} onRetry={() => void list.refetch()} />;
  const d = list.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.setup.domains')}
      </Typography.Title>
      {d && (
        <Space className="ba-toolbar">
          <GatedButton type="primary" capability={d.capabilities.add}>
            {t('domains.add')}
          </GatedButton>
        </Space>
      )}
      {d && !d.domains.ok && <SourceState result={d.domains} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      <Table<Domain>
        rowKey="name"
        loading={list.isFetching}
        pagination={false}
        dataSource={d?.domains.value ?? []}
        columns={[
          {
            title: t('domains.col.name'),
            dataIndex: 'name',
            render: (v: string, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => navigate(`/setup/domains/${encodeURIComponent(v)}`)}>
                {r.unicodeName ?? v}
              </Button>
            ),
          },
          { title: t('domains.col.status'), dataIndex: 'verified', render: (v: boolean) => <Tag color={v ? 'success' : 'warning'}>{t(v ? 'domains.verified' : 'domains.unverified')}</Tag> },
          { title: t('domains.col.default'), dataIndex: 'isDefault', render: (v: boolean) => (v ? <Tag>{t('domains.default')}</Tag> : '') },
          { title: t('domains.col.services'), dataIndex: 'supportedServices', render: (v: string[] | null) => (v ?? []).map((s) => <Tag key={s}>{t(`domains.service.${s}`, { defaultValue: s })}</Tag>) },
        ]}
      />
    </div>
  );
}

function DomainRecords({ domain }: { domain: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [check, setCheck] = useState(true);
  const dns = useDnsRecords(domain, check);
  const list = useDomainList();
  const caps = list.data?.capabilities;
  if (dns.isError) return <ErrorView error={dns.error} onRetry={() => void dns.refetch()} />;
  const d: DnsRecords | undefined = dns.data;
  return (
    <div className="ba-page">
      <Button type="link" className="ba-link-cell" onClick={() => navigate('/setup/domains')}>
        {t('common.back')}
      </Button>
      <Typography.Title level={1} className="ba-h1">
        {domain}
      </Typography.Title>
      <Space wrap className="ba-toolbar">
        <Switch checked={check} onChange={setCheck} aria-label={t('domains.checkNow')} />
        <Typography.Text>{t('domains.checkNow')}</Typography.Text>
        <Button onClick={() => void dns.refetch()} loading={dns.isFetching}>
          {t('users.refresh')}
        </Button>
        <Button icon={<DownloadOutlined />} href={`/api/domains/${encodeURIComponent(domain)}/records.txt`}>
          {t('domains.download')}
        </Button>
        {caps && (
          <>
            <GatedButton capability={caps.verify}>{t('domains.verify')}</GatedButton>
            <GatedButton capability={caps.chooseServices}>{t('domains.chooseServices')}</GatedButton>
            <GatedButton capability={caps.setDefault}>{t('domains.setDefault')}</GatedButton>
            <GatedButton capability={caps.remove} danger>
              {t('domains.remove')}
            </GatedButton>
          </>
        )}
      </Space>
      {d && check && (
        <Alert
          className="ba-gap"
          type={d.missing + d.mismatch > 0 ? 'warning' : 'success'}
          showIcon
          message={t('domains.summary', { ok: d.ok, missing: d.missing, mismatch: d.mismatch, unknown: d.unknown })}
        />
      )}
      {d?.sources.filter((s) => !s.records.ok).map((s) => <SourceState key={s.product} result={s.records} systemName={s.name} onRetry={() => void dns.refetch()} />)}
      <Table
        rowKey={(r) => `${r.product}:${r.record.id}`}
        loading={dns.isFetching}
        pagination={false}
        dataSource={d?.records ?? []}
        scroll={{ x: true }}
        columns={[
          { title: t('domains.col.product'), dataIndex: 'productName' },
          { title: t('domains.col.type'), key: 'type', render: (_, r) => r.record.type },
          { title: t('domains.col.host'), key: 'name', render: (_, r) => <Typography.Text copyable>{r.record.name}</Typography.Text> },
          {
            title: t('domains.col.value'),
            key: 'value',
            render: (_, r) => (
              <Typography.Text copyable code>
                {[r.record.priority, r.record.weight, r.record.port].filter((x) => x !== null && x !== undefined).join(' ')} {r.record.value}
              </Typography.Text>
            ),
          },
          { title: t('domains.col.ttl'), key: 'ttl', render: (_, r) => r.record.ttl ?? 3600 },
          { title: t('domains.col.purpose'), key: 'purpose', render: (_, r) => (r.record.purposeKey ? t(r.record.purposeKey, { defaultValue: r.record.purpose ?? '' }) : (r.record.purpose ?? '')) },
          { title: t('domains.col.required'), key: 'required', render: (_, r) => t(r.record.required ? 'domains.required' : 'domains.optional') },
          {
            title: t('domains.col.status'),
            key: 'check',
            render: (_, r) =>
              r.record.check ? (
                <Tag color={statusColor[r.record.check.status] ?? 'default'}>{t(`domains.check.${r.record.check.status}`, { defaultValue: r.record.check.status })}</Tag>
              ) : (
                ''
              ),
          },
        ]}
      />
    </div>
  );
}
