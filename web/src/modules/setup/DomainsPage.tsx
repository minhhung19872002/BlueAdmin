import { useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Input, Modal, Select, Space, Switch, Table, Tag, Typography } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { useDnsRecords, useDomainAdmin, useDomainList, type DnsRecords, type Domain } from '../../api/billing';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';

const statusColor: Record<string, string> = { OK: 'success', MISSING: 'error', MISMATCH: 'warning', UNKNOWN: 'default' };

/** Domains of the tenant (BlueID) and the DNS records every product needs, merged in one table (spec 6.6). */
export function DomainsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { domain } = useParams();
  const list = useDomainList();
  const [adding, setAdding] = useState(false);
  const [status, setStatus] = useState<'all' | 'verified' | 'unverified'>('all');
  const [search, setSearch] = useState('');
  if (domain) return <DomainRecords domain={domain} />;
  if (list.isError) return <ErrorView error={list.error} onRetry={() => void list.refetch()} />;
  const d = list.data;
  const words = search.trim().toLowerCase();
  const shown = (d?.domains.value ?? []).filter(
    (x) =>
      (status === 'all' || x.verified === (status === 'verified')) &&
      (!words || x.name.toLowerCase().includes(words) || (x.unicodeName ?? '').toLowerCase().includes(words)),
  );
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.setup.domains')}
      </Typography.Title>
      {d && (
        <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands" wrap size={4}>
          <GatedButton type="primary" capability={d.capabilities.add} onClick={() => setAdding(true)}>
            {t('domains.add')}
          </GatedButton>
          <Select
            className="ba-filter-select"
            aria-label={t('domains.filter.label')}
            value={status}
            onChange={setStatus}
            options={[
              { value: 'all', label: t('domains.filter.all') },
              { value: 'verified', label: t('domains.verified') },
              { value: 'unverified', label: t('domains.unverified') },
            ]}
          />
        </Space>
          <Input.Search
            className="ba-search-inline"
            allowClear
            placeholder={t('domains.filter.search')}
            aria-label={t('domains.filter.search')}
            value={search}
            onChange={(e) => setSearch(e.target.value)}
            onSearch={setSearch}
          />
        </div>
      )}
      {adding && (
        <AddDomainModal
          onClose={() => setAdding(false)}
          onAdded={(name) => {
            setAdding(false);
            navigate(`/setup/domains/${encodeURIComponent(name)}`);
          }}
        />
      )}
      {d && !d.domains.ok && <SourceState result={d.domains} systemName={t('systems.ID')} onRetry={() => void list.refetch()} />}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<Domain>
        rowKey="name"
        loading={list.isFetching}
        pagination={false}
        dataSource={shown}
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
    </div>
  );
}

function AddDomainModal({ onClose, onAdded }: { onClose: () => void; onAdded: (name: string) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const admin = useDomainAdmin();
  const [form] = Form.useForm<{ domain: string; email: boolean }>();
  return (
    <Modal open title={t('domains.add')} okText={t('domains.add')} cancelText={t('home.cancel')} confirmLoading={admin.add.isPending} onOk={() => form.submit()} onCancel={onClose}>
      <Typography.Paragraph type="secondary">{t('domains.addHelp')}</Typography.Paragraph>
      <Form
        form={form}
        layout="vertical"
        initialValues={{ email: true }}
        onFinish={(v) =>
          void admin.add.mutateAsync({ domain: v.domain, supportedServices: v.email ? ['email'] : [] }).then(
            (d) => onAdded(d.name),
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item name="domain" label={t('domains.col.name')} rules={[{ required: true, message: t('users.required') }]}>
          <Input placeholder={t('domains.example')} maxLength={253} />
        </Form.Item>
        <Form.Item name="email" valuePropName="checked">
          <Checkbox>{t('domains.useForEmail')}</Checkbox>
        </Form.Item>
      </Form>
    </Modal>
  );
}

function DomainRecords({ domain }: { domain: string }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { message, modal } = App.useApp();
  const [check, setCheck] = useState(true);
  const dns = useDnsRecords(domain, check);
  const list = useDomainList();
  const admin = useDomainAdmin();
  const caps = list.data?.capabilities;
  const info = list.data?.domains.value?.find((x) => x.name === domain);
  const fail = (e: unknown) => void message.error(errorText(t, e));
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
        {caps && info && (
          <>
            {!info.verified && (
              <GatedButton
                type="primary"
                capability={caps.verify}
                loading={admin.verify.isPending}
                onClick={() => void admin.verify.mutateAsync(domain).then(() => void message.success(t('domains.nowVerified')), fail)}
              >
                {t('domains.verify')}
              </GatedButton>
            )}
            {caps.chooseServices.available && (
              <Space size="small">
                <Switch
                  aria-label={t('domains.useForEmail')}
                  checked={(info.supportedServices ?? []).includes('email')}
                  loading={admin.services.isPending}
                  onChange={(on) => void admin.services.mutateAsync({ name: domain, services: on ? ['email'] : [] }).catch(fail)}
                />
                <Typography.Text>{t('domains.useForEmail')}</Typography.Text>
              </Space>
            )}
            {info.verified && !info.isDefault && (
              <GatedButton capability={caps.setDefault} onClick={() => void admin.setDefault.mutateAsync(domain).catch(fail)}>
                {t('domains.setDefault')}
              </GatedButton>
            )}
            {!info.isDefault && (
              <GatedButton
                capability={caps.remove}
                danger
                onClick={() =>
                  modal.confirm({
                    title: t('domains.removeTitle', { name: domain }),
                    content: t('domains.removeBody'),
                    okText: t('domains.remove'),
                    okButtonProps: { danger: true },
                    cancelText: t('home.cancel'),
                    onOk: () => admin.remove.mutateAsync(domain).then(() => navigate('/setup/domains'), fail),
                  })
                }
              >
                {t('domains.remove')}
              </GatedButton>
            )}
          </>
        )}
      </Space>
      {info && !info.verified && <Alert className="ba-gap" type="warning" showIcon title={t('domains.verifyHelp')} />}
      {d && check && (
        <Alert
          className="ba-gap"
          type={d.missing + d.mismatch > 0 ? 'warning' : 'success'}
          showIcon
          title={t('domains.summary', { ok: d.ok, missing: d.missing, mismatch: d.mismatch, unknown: d.unknown })}
        />
      )}
      {d?.sources.filter((s) => !s.records.ok).map((s) => <SourceState key={s.product} result={s.records} systemName={s.name} onRetry={() => void dns.refetch()} />)}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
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
    </div>
  );
}
