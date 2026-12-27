import { useState } from 'react';
import { Alert, App, Button, Checkbox, Drawer, Form, Input, Modal, Select, Space, Steps, Switch, Table, Tag, Typography } from 'antd';
import { PlusOutlined, ReloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useParams } from 'react-router-dom';
import { useDnsRecords, useDomainAdmin, useDomainList, type DnsRecords, type Domain, type PlatformDomains } from '../../api/billing';
import { ExportButton } from '../../components/ExportButton';
import { Loaded } from '../../components/Loaded';
import { WizardFooter, WizardFrame } from '../../components/WizardFrame';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { mixesScripts } from '../../lib/scripts';
import { ErrorView } from '../../components/Pages';
import { dnsSummaryType } from '../../lib/dnsSummary';
import { recordValue, withService } from '../../lib/dnsRecord';

const domainSteps = ['name', 'verify', 'records', 'finish'] as const;

const statusColor: Record<string, string> = { OK: 'success', MISSING: 'error', MISMATCH: 'warning', UNKNOWN: 'default' };

/** Domains of the tenant (BlueID) and the DNS records every product needs, merged in one table (spec 6.6). */
export function DomainsPage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { domain } = useParams();
  const list = useDomainList();
  const [adding, setAdding] = useState(false);
  const [addingPlatform, setAddingPlatform] = useState(false);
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
          <GatedButton type="primary" icon={<PlusOutlined />} capability={d.capabilities.add} onClick={() => setAdding(true)}>
            {t('domains.add')}
          </GatedButton>
          {d.platform && (
            <GatedButton capability={d.capabilities.add} onClick={() => setAddingPlatform(true)}>
              {t('domains.platform.add')}
            </GatedButton>
          )}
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
        <AddDomainDrawer
          onClose={() => setAdding(false)}
          onAdded={(name) => {
            setAdding(false);
            navigate(`/setup/domains/${encodeURIComponent(name)}`);
          }}
        />
      )}
      {addingPlatform && d?.platform && <AddPlatformDomainModal platform={d.platform} onClose={() => setAddingPlatform(false)} />}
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
          { title: t('domains.col.default'), dataIndex: 'isDefault', render: (v: boolean, r) => (
              <>
                {v && <Tag>{t('domains.default')}</Tag>}
                {r.isFallback && <Tag>{t('domains.platform.fallback')}</Tag>}
              </>
            ) },
          { title: t('domains.col.services'), dataIndex: 'supportedServices', render: (v: string[] | null) => (v ?? []).map((s) => <Tag key={s}>{t(`domains.service.${s}`, { defaultValue: s })}</Tag>) },
        ]}
      />
      </div>
    </div>
  );
}

/** The first step of the setup of a domain, as in the Microsoft 365 admin center: the page of the domain goes on with the others. */
function AddDomainDrawer({ onClose, onAdded }: { onClose: () => void; onAdded: (name: string) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const admin = useDomainAdmin();
  const [form] = Form.useForm<{ domain: string; email: boolean; mixed?: boolean }>();
  const guard = useDiscardGuard(onClose);
  const mixed = mixesScripts(Form.useWatch('domain', form) ?? '');
  return (
    <Drawer open size={800} onClose={guard.close} title={t('domains.add')}>
      <WizardFrame steps={domainSteps.map((k) => t(`domains.steps.${k}`))} current={0} title={t('domains.steps.name')} help={t('domains.addHelp')}>
      <Form
        form={form}
        layout="vertical"
        initialValues={{ email: true }}
        onValuesChange={guard.changed}
        onFinish={(v) =>
          void admin.add.mutateAsync({ domain: v.domain, supportedServices: v.email ? ['email'] : [], confirmMixedScript: mixed && !!v.mixed }).then(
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
        {mixed && (
          <>
            <Alert type="warning" showIcon className="ba-gap" title={t('domains.mixedScript')} />
            <Form.Item name="mixed" valuePropName="checked" rules={[{ validator: (_, v?: boolean) => (v ? Promise.resolve() : Promise.reject(new Error(t('domains.mixedScriptRule')))) }]}>
              <Checkbox>{t('domains.mixedScriptConfirm')}</Checkbox>
            </Form.Item>
          </>
        )}
      </Form>
      <WizardFooter onCancel={guard.close} busy={admin.add.isPending}>
        <Button type="primary" loading={admin.add.isPending} onClick={() => form.submit()}>
          {t('domains.useThis')}
        </Button>
      </WizardFooter>
      </WizardFrame>
    </Drawer>
  );
}

/** Another domain from the platform: a name under its suffix, ready at once (docs/11 M-195). */
function AddPlatformDomainModal({ platform, onClose }: { platform: PlatformDomains; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const admin = useDomainAdmin();
  const [form] = Form.useForm<{ name: string }>();
  const full = platform.used >= platform.max;
  return (
    <Modal
      open
      title={t('domains.platform.add')}
      okText={t('domains.platform.addOk')}
      cancelText={t('home.cancel')}
      confirmLoading={admin.addPlatform.isPending}
      okButtonProps={{ disabled: full }}
      onOk={() => form.submit()}
      onCancel={onClose}
    >
      <Typography.Paragraph type="secondary">{t('domains.platform.help', { used: platform.used, max: platform.max })}</Typography.Paragraph>
      {full && <Alert className="ba-gap" type="info" showIcon title={t('error.platform_domain_limit')} />}
      <Form
        form={form}
        layout="vertical"
        disabled={full}
        onFinish={(v) =>
          void admin.addPlatform.mutateAsync(v.name.trim().toLowerCase()).then(
            (d) => {
              void message.success(t('domains.platform.added', { name: d.name }));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item
          name="name"
          label={t('domains.platform.name')}
          extra={t('domains.platform.suffix', { suffix: platform.suffix })}
          rules={[
            { required: true, message: t('users.required') },
            { pattern: /^\s*[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?\s*$/, message: t('error.slug_invalid') },
          ]}
        >
          <Input maxLength={63} autoComplete="off" />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/**
 * Where the setup of a domain stands, in the steps of the Microsoft 365 admin center's wizard; gone once nothing is left to do. The
 * page under it stays the same, so an admin can leave and come back at any step.
 */
function DomainSteps({ verified, dns }: { verified: boolean; dns?: DnsRecords }) {
  const { t } = useTranslation();
  const open = dns ? dns.missing + dns.mismatch : 0;
  if (verified && open === 0) return null;
  return (
    <section aria-label={t('domains.steps.label')}>
      <Steps size="small" className="ba-steps ba-gap" current={verified ? 2 : 1} items={domainSteps.map((k) => ({ title: t(`domains.steps.${k}`) }))} />
    </section>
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
  const fallback = list.data?.domains.value?.find((x) => x.isFallback);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  if (dns.isError) return <ErrorView error={dns.error} onRetry={() => void dns.refetch()} />;
  const d: DnsRecords | undefined = dns.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {info?.unicodeName ?? domain}
      </Typography.Title>
      <div className="ba-command-row">
      <Space wrap className="ba-toolbar ba-commands">
        <Switch checked={check} onChange={setCheck} aria-label={t('domains.checkNow')} />
        <Typography.Text>{t('domains.checkNow')}</Typography.Text>
        <Button icon={<ReloadOutlined />} onClick={() => void dns.refetch()} loading={dns.isFetching}>
          {t('users.refresh')}
        </Button>
        <ExportButton href={`/api/domains/${encodeURIComponent(domain)}/records.txt`}>
          {t('domains.download')}
        </ExportButton>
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
                  onChange={(on) => {
                    const save = () => admin.services.mutateAsync({ name: domain, services: withService(info.supportedServices, 'email', on) }).then(() => undefined, fail);
                    if (on) return void save();
                    // Everyone with an address on the domain is affected.
                    void modal.confirm({
                      title: t('domains.emailOffTitle', { name: info.unicodeName ?? domain }),
                      content: t('domains.emailOffBody'),
                      okText: t('domains.emailOff'),
                      okButtonProps: { danger: true },
                      cancelText: t('home.cancel'),
                      onOk: save,
                    });
                  }}
                />
                <Typography.Text>{t('domains.useForEmail')}</Typography.Text>
              </Space>
            )}
            {info.verified && !info.isDefault && (
              <GatedButton capability={caps.setDefault} loading={admin.setDefault.isPending} onClick={() => void admin.setDefault.mutateAsync(domain).catch(fail)}>
                {t('domains.setDefault')}
              </GatedButton>
            )}
            {info.isPlatform && !info.isFallback && (
              <GatedButton
                capability={caps.setDefault}
                loading={admin.setFallback.isPending}
                onClick={() => void admin.setFallback.mutateAsync(domain).then(() => void message.success(t('domains.platform.nowFallback', { name: domain })), fail)}
              >
                {t('domains.platform.setFallback')}
              </GatedButton>
            )}
            {!info.isFallback && (!info.isDefault || fallback) && (
              <GatedButton
                capability={caps.remove}
                danger
                onClick={() =>
                  modal.confirm({
                    title: t('domains.removeTitle', { name: domain }),
                    content: info.isDefault && fallback ? t('domains.platform.removeDefaultBody', { fallback: fallback.name }) : t('domains.removeBody'),
                    okText: t('domains.remove'),
                    okButtonProps: { danger: true },
                    cancelText: t('home.cancel'),
                    onOk: () => admin.remove.mutateAsync({ name: domain, useFallback: info.isDefault }).then(() => navigate('/setup/domains'), fail),
                  })
                }
              >
                {t('domains.remove')}
              </GatedButton>
            )}
          </>
        )}
      </Space>
      </div>
      <Loaded query={list} />
      {info && !info.isPlatform && <DomainSteps verified={info.verified} dns={check ? d : undefined} />}
      {info?.isFallback && <Alert className="ba-gap" type="info" showIcon title={t('domains.platform.fallbackHelp')} />}
      {info?.isPlatform && <Typography.Paragraph type="secondary">{t('domains.platform.dns')}</Typography.Paragraph>}
      {info && !info.verified && <Alert className="ba-gap" type="warning" showIcon title={t('domains.verifyHelp')} />}
      {d && check && (
        <Alert
          className="ba-gap"
          type={dnsSummaryType(d)}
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
          { title: t('domains.col.host'), key: 'name', className: 'ba-col-text', render: (_, r) => <Typography.Text copyable>{r.record.name}</Typography.Text> },
          {
            title: t('domains.col.value'),
            key: 'value',
            className: 'ba-col-text',
            render: (_, r) => (
              <Typography.Text copyable code>
                {recordValue(r.record)}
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
