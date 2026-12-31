import { useState } from 'react';
import { Alert, App, Button, Card, Drawer, Form, Input, InputNumber, Segmented, Select, Space, Table, Tag, Typography } from 'antd';
import { DownloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNavigate, useSearchParams } from 'react-router-dom';
import { useBilling, useLicenseErrors, useLicenseRequests, usePrices, usePurchaseRequest, type PurchaseRequestBody, type ScheduledChange, type Sku } from '../../api/billing';
import { can, type Me } from '../../api/me';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';
import { formatDateTime } from '../../lib/format';
import { AutoClaimCard } from './AutoClaimCard';
import { BuyOnline } from './BuyOnline';
import { LicenseErrors, LicenseRequests } from './LicenseIssues';
import { AssignLicenseModal } from './AssignLicenseModal';
import { skuStatus, type SkuStatus } from '../../lib/skuStatus';

/** Your products and licenses (spec 6.5). Seat counts come only from BlueID (B-11); buying is a request to the operator. */
export function BillingPage({ me, licenses }: { me: Me; licenses?: boolean }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const { message } = App.useApp();
  const billing = useBilling();
  const purchase = usePurchaseRequest();
  // Subscriptions with a price can be bought at once; the others, and any other change, are a request (M-151).
  const prices = usePrices(!!billing.data?.purchaseRequest.available && can(me, 'BillingManage'));
  // ?buy=<sku> opens the request directly (Marketplace, A-043).
  const [params, setParams] = useSearchParams();
  // Errors, requests and the auto-claim policy are tabs of their own, as in the Microsoft 365 admin center.
  const tab = licenses ? (licenseTabs.find((x) => x === params.get('tab')) ?? 'licenses') : 'products';
  const list = tab === 'licenses' || tab === 'products';
  const [buySku, setBuySku] = useState<string | null>(params.get('buy'));
  // Kind the request form opens with: Reactivate opens a renewal (M-162).
  const [buyKind, setBuyKind] = useState('more');
  const [assignSku, setAssignSku] = useState<string | null>(null);
  const [form] = Form.useForm<PurchaseRequestBody>();
  const kind = Form.useWatch('kind', form);
  const [status, setStatus] = useState<'all' | SkuStatus>('all');
  if (billing.isError) return <ErrorView error={billing.error} onRetry={() => void billing.refetch()} />;
  const d = billing.data;
  const online = (sku: string | null) => (prices.data?.prices.value ?? []).filter((p) => p.sku === sku);
  const rows = (d?.products ?? []).flatMap((p) => p.skus.map((s) => ({ key: s.sku, product: p, sku: s })));
  const shown = status === 'all' ? rows : rows.filter((r) => skuStatus(r.sku) === status);

  const submit = async (v: PurchaseRequestBody) => {
    try {
      const r = await purchase.mutateAsync(v);
      void message.success(t('billing.requestSent', { number: r.number }));
      setBuySku(null);
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t(licenses ? 'nav.billing.licenses' : 'nav.billing.products')}
      </Typography.Title>
      <Typography.Paragraph>{t(licenses ? 'billing.licensesHelp' : 'billing.help')}</Typography.Paragraph>
      {licenses && (
        <Segmented
          className="ba-pivot"
          aria-label={t('nav.billing.licenses')}
          value={tab}
          onChange={(v) => setParams(v === 'licenses' ? {} : { tab: v })}
          options={licenseTabs.map((v) => ({ value: v, label: v === 'errors' || v === 'requests' ? <TabCount kind={v} /> : t(v === 'licenses' ? 'nav.billing.licenses' : 'billing.autoClaim.title') }))}
        />
      )}
      {d && list && (
        <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands" wrap>
          {licenses && <GatedButton capability={d.groupLicensing} onClick={() => navigate('/groups')}>{t('billing.groupLicensing')}</GatedButton>}
          <Button icon={<DownloadOutlined />} href="/api/billing/licenses/export">
            {t(licenses ? 'billing.exportLicenses' : 'billing.exportProducts')}
          </Button>
          <Select
            className="ba-filter-select"
            aria-label={t('billing.filter.label')}
            value={status}
            onChange={setStatus}
            options={(['all', 'active', 'trial', 'expiring', 'ended', 'notBought', 'unknown'] as const).map((v) => ({ value: v, label: t(`billing.filter.${v}`) }))}
          />
        </Space>
        </div>
      )}
      {tab === 'errors' && <LicenseErrors me={me} />}
      {tab === 'requests' && <LicenseRequests me={me} free={(sku) => seatsLeft(rows, sku)} plans={(sku) => rows.find((r) => r.sku.sku === sku)?.sku.seats.value?.servicePlans} />}
      {d && tab === 'auto-claim' && (
        <AutoClaimCard skus={rows.filter((r) => r.sku.seats.ok && r.sku.seats.value).map((r) => ({ sku: r.sku.sku, product: r.product.name }))} />
      )}
      {d && !licenses && <SourceState result={d.subscriptions} systemName={t('systems.ID')} onRetry={() => void billing.refetch()} />}
      {list && (
        <>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t(licenses ? 'nav.billing.licenses' : 'nav.billing.products')}>
      <Table
        rowKey="key"
        loading={billing.isFetching}
        pagination={false}
        dataSource={shown}
        columns={[
          { title: t('billing.col.product'), key: 'product', render: (_, r) => r.product.name },
          { title: t('billing.col.sku'), key: 'sku', className: 'ba-nowrap', render: (_, r) => <Typography.Text code>{r.sku.sku}</Typography.Text> },
          { title: t('billing.col.seats'), key: 'seats', render: (_, r) => <Seats me={me} sku={r.sku} onRetry={() => void billing.refetch()} /> },
          {
            title: t('billing.col.actions'),
            key: 'actions',
            render: (_, r) => (
              <Space wrap>
                {licenses && can(me, 'LicensesWrite') && r.sku.seats.state === 'Ok' && r.sku.seats.value && (
                  <Button size="small" onClick={() => setAssignSku(r.sku.sku)}>
                    {t('billing.assign.button')}
                  </Button>
                )}
                {d?.purchaseRequest.available && isLapsed(r.sku) && (
                  <Button size="small" type="primary" onClick={() => { setBuyKind('renew'); setBuySku(r.sku.sku); }}>
                    {t('billing.reactivate')}
                  </Button>
                )}
                {d?.purchaseRequest.available && (
                  <Button size="small" onClick={() => { setBuyKind('more'); setBuySku(r.sku.sku); }}>
                    {t('billing.buyMore')}
                  </Button>
                )}
                {can(me, 'UsersRead') && r.sku.seats.state === 'Ok' && r.sku.seats.value && (
                  <Button
                    size="small"
                    href={`/api/users/export?view=licensed&sku=${encodeURIComponent(r.sku.sku)}&columns=displayName,userPrincipalName,accountEnabled,licenses,department`}
                    aria-label={t('billing.exportUsersOf', { product: r.product.name, sku: r.sku.sku })}
                  >
                    {t('billing.exportUsers')}
                  </Button>
                )}
                {r.product.adminCenterUrl && (
                  <Typography.Link href={r.product.adminCenterUrl} target="_blank" rel="noopener noreferrer">
                    {t('billing.openAdmin', { product: r.product.name })}
                  </Typography.Link>
                )}
              </Space>
            ),
          },
        ]}
      />
      </div>
      {prices.data?.prices && !prices.data.prices.ok && prices.data.prices.state !== 'NotConfigured' && (
        <SourceState result={prices.data.prices} systemName={t('systems.BILLING')} onRetry={() => void prices.refetch()} />
      )}
      <Card size="small" className="ba-gap">
        <Typography.Text type="secondary">{t(prices.data?.prices.value?.length ? 'billing.someOnline' : 'billing.noPayment')}</Typography.Text>
      </Card>
        </>
      )}
      <Drawer open={!!buySku} size={480} title={t(buyKind === 'renew' ? 'billing.reactivate' : 'billing.buyMore')} onClose={() => setBuySku(null)} destroyOnHidden>
        {buySku && buyKind === 'more' && online(buySku).length > 0 && (
          <BuyOnline key={buySku} sku={buySku} prices={online(buySku)} provider={prices.data?.portalName ?? t('systems.BILLING')} />
        )}
        <Form<PurchaseRequestBody>
          form={form}
          layout="vertical"
          initialValues={{ sku: buySku, seats: lapsedSeats(rows, buySku) ?? 1, kind: buyKind, contactName: me.displayName ?? '', contactEmail: me.email ?? '' }}
          onFinish={(v) => void submit({ ...v, sku: buySku!, seats: v.kind === 'cancel' ? 0 : v.seats })}
        >
          <Form.Item label={t('billing.col.sku')}>
            <Typography.Text code>{buySku}</Typography.Text>
          </Form.Item>
          <Form.Item name="kind" label={t('billing.kind')}>
            <Select options={['more', 'fewer', 'renew', 'trial_convert', 'change', 'cancel'].map((k) => ({ value: k, label: t(`billing.kinds.${k}`) }))} />
          </Form.Item>
          {kind === 'change' && (
            <Form.Item name="targetSku" label={t('billing.targetSku')} rules={[{ required: true, message: t('users.required') }]}>
              <Select
                showSearch
                options={rows.filter((r) => r.sku.sku !== buySku).map((r) => ({ value: r.sku.sku, label: `${r.product.name} · ${r.sku.sku}` }))}
              />
            </Form.Item>
          )}
          {kind === 'cancel' ? (
            <>
              <Alert type="warning" showIcon className="ba-gap" title={t('billing.cancelWarning')} />
              <Form.Item
                name="confirm"
                label={t('billing.cancelConfirm', { sku: buySku })}
                rules={[{ validator: (_, v?: string) => (v?.trim() === buySku ? Promise.resolve() : Promise.reject(new Error(t('error.cancel_not_confirmed')))) }]}
              >
                <Input autoComplete="off" />
              </Form.Item>
            </>
          ) : (
            <Form.Item
              name="seats"
              label={t(kind === 'fewer' ? 'billing.seatsToRemove' : 'billing.seats')}
              rules={[{ required: true, message: t('users.required') }]}
            >
              <InputNumber min={1} max={100000} />
            </Form.Item>
          )}
          <Form.Item name="note" label={t('billing.note')}>
            <Input.TextArea maxLength={4000} rows={3} />
          </Form.Item>
          <Form.Item name="contactName" label={t('billing.contactName')} rules={[{ required: true, message: t('users.required') }]}>
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item name="contactEmail" label={t('billing.contactEmail')} rules={[{ required: true, type: 'email', message: t('error.contact_email_invalid') }]}>
            <Input maxLength={320} />
          </Form.Item>
          <Form.Item name="contactPhone" label={t('billing.contactPhone')}>
            <Input maxLength={40} />
          </Form.Item>
          <Button type="primary" htmlType="submit" loading={purchase.isPending}>
            {t('billing.send')}
          </Button>
        </Form>
      </Drawer>
      {assignSku && d && <AssignLicenseModal sku={assignSku} plans={rows.find((r) => r.sku.sku === assignSku)?.sku.seats.value?.servicePlans} groupLicensing={d.groupLicensing} onClose={() => { setAssignSku(null); void billing.refetch(); }} />}
    </div>
  );
}

const licenseTabs = ['licenses', 'errors', 'requests', 'auto-claim'] as const;

/** A tab's name with how many rows wait there. */
function TabCount({ kind }: { kind: 'errors' | 'requests' }) {
  const { t } = useTranslation();
  const errors = useLicenseErrors(null);
  const requests = useLicenseRequests('PENDING');
  const n = kind === 'errors' ? (errors.data?.value?.count ?? errors.data?.value?.items.length ?? 0) : (requests.data?.value?.length ?? 0);
  return <>{n > 0 ? t('billing.tabCount', { name: t(`billing.${kind}.title`), count: n }) : t(`billing.${kind}.title`)}</>;
}

/** Free seats of a SKU as BlueID counts them; undefined when it did not say. */
function seatsLeft(rows: { sku: Sku }[], sku: string): number | undefined {
  const s = rows.find((r) => r.sku.sku === sku)?.sku.seats;
  return s?.state === 'Ok' && s.value ? Math.max(0, s.value.seats - s.value.used) : undefined;
}

/** A subscription BlueID reports as suspended or expired: it can be reactivated by a renewal request (M-162). */
function isLapsed(sku: Sku): boolean {
  const s = sku.seats.state === 'Ok' ? sku.seats.value : null;
  return !!s?.status && s.status !== 'ACTIVE';
}

/** Seats a lapsed subscription had, so the renewal request starts from them. */
function lapsedSeats(rows: { sku: Sku }[], sku: string | null): number | undefined {
  const row = rows.find((r) => r.sku.sku === sku);
  if (!row || !isLapsed(row.sku) || row.sku.seats.state !== 'Ok') return undefined;
  return row.sku.seats.value?.seats || undefined;
}

/** Seats of one SKU as BlueID counts them (contract 1.23, B-11): used of bought, trial, end date. */
function Seats({ me, sku, onRetry }: { me: Me; sku: Sku; onRetry: () => void }) {
  const { t } = useTranslation();
  if (sku.seats.state !== 'Ok') return <SourceState result={sku.seats} systemName={t('systems.ID')} onRetry={onRetry} />;
  const s = sku.seats.value;
  if (!s) return <Typography.Text type="secondary">{t('billing.notBought')}</Typography.Text>;
  // The end of the subscription is the date shown beside the seats.
  const planned = (s.scheduledChanges ?? []).filter((c) => c.kind !== 'END');
  return (
    <>
    <Space wrap size="small">
      <Typography.Text>{t('billing.seatsUsed', { used: s.used, seats: s.seats })}</Typography.Text>
      {s.status && s.status !== 'ACTIVE' && <Tag color="error">{t(`billing.subscriptionStatus.${s.status}`, { defaultValue: s.status })}</Tag>}
      {s.isTrial && <Tag>{t('billing.trial')}</Tag>}
      {s.expiresSoon && <Tag color="warning">{t('billing.expiresSoon')}</Tag>}
      {s.validTo && <Typography.Text type="secondary">{t('billing.validTo', { date: formatDateTime(s.validTo, me.locale, me.timeZone) })}</Typography.Text>}
    </Space>
    {planned.length > 0 && (
      <div>
        <Typography.Text strong>{t('billing.scheduled.title')}</Typography.Text>
        {planned.map((c, i) => (
          <PlannedChange key={c.id ?? i} me={me} change={c} />
        ))}
      </div>
    )}
    </>
  );
}

/** One planned change of a subscription (docs/11 M-163), and why it could not be made. */
function PlannedChange({ me, change: c }: { me: Me; change: ScheduledChange }) {
  const { t } = useTranslation();
  const values = { date: formatDateTime(c.effectiveAt, me.locale, me.timeZone), seats: c.seats, sku: c.toSku };
  const text = t(`billing.scheduled.${c.kind}`, { ...values, defaultValue: t('billing.scheduled.other', values) });
  if (c.status !== 'FAILED') return <div>{text}</div>;
  return (
    <div>
      <Typography.Text type="danger">
        {t('billing.scheduled.failed', { change: text, reason: t(`billing.scheduled.reason.${c.failureCode}`, { defaultValue: c.failureCode ?? '' }) })}
      </Typography.Text>
    </div>
  );
}
