import { useState } from 'react';
import { Alert, App, Button, Form, Input, Modal, Select, Space, Table, Tag, Typography } from 'antd';
import { ReloadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { useDecideLicenseRequest, useLicenseErrors, useLicenseRequests, useShareLicenseRequest, type LicenseError, type LicenseRequest, type ServicePlan } from '../../api/billing';
import { can, type Me } from '../../api/me';
import { errorText } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';
import { ServicePlans } from '../../components/ServicePlans';
import { SourceState } from '../../components/SourceState';
import { formatDateTime } from '../../lib/format';
import { OwnRequestProcess } from './OwnRequestProcess';

/** The person, linked to their panel for who may open it. */
function Person({ me, id, name, upn }: { me: Me; id: string; name: string | null; upn: string | null }) {
  const text = name || upn || id;
  return (
    <div>
      {can(me, 'UsersRead') ? <Link to={`/users/${id}`}>{text}</Link> : text}
      {upn && upn !== text && (
        <div>
          <Typography.Text type="secondary">{upn}</Typography.Text>
        </div>
      )}
    </div>
  );
}

/** Licenses › Errors and issues (docs/11 M-169). BlueID works the list out when asked: once the cause is gone the row is too, so "Check again" only reads it again. */
export function LicenseErrors({ me }: { me: Me }) {
  const { t } = useTranslation();
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const q = useLicenseErrors(cursors[cursors.length - 1]);
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const page = q.data?.ok ? q.data.value : null;
  return (
    <>
      <Typography.Paragraph>{t('billing.errors.help')}</Typography.Paragraph>
      <div className="ba-command-row">
        <Space wrap className="ba-toolbar ba-commands">
          <Button icon={<ReloadOutlined />} loading={q.isFetching} onClick={() => void q.refetch()}>
            {t('billing.errors.check')}
          </Button>
        </Space>
      </div>
      {q.data && !q.data.ok ? (
        <SourceState result={q.data} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
      ) : (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('billing.errors.title')}>
          <Table<LicenseError>
            rowKey={(r) => `${r.userId}:${r.sku}:${r.groupId ?? ''}`}
            loading={q.isPending}
            dataSource={page?.items ?? []}
            pagination={false}
            locale={{ emptyText: t('billing.errors.none') }}
            columns={[
              { title: t('billing.requests.person'), key: 'person', render: (_, r) => <Person me={me} id={r.userId} name={r.displayName} upn={r.userPrincipalName} /> },
              { title: t('billing.col.sku'), dataIndex: 'sku', className: 'ba-nowrap', render: (v: string) => <Typography.Text code>{v}</Typography.Text> },
              { title: t('billing.errors.via'), key: 'via', render: (_, r) => (r.groupId ? <Link to={`/groups/${r.groupId}`}>{r.groupName ?? r.groupId}</Link> : t('billing.errors.direct')) },
              { title: t('billing.errors.problem'), dataIndex: 'code', render: (v: string) => t(`billing.errors.code.${v}`, { defaultValue: v }) },
              { title: t('billing.errors.since'), dataIndex: 'since', render: (v: string | null) => (v ? formatDateTime(v, me.locale, me.timeZone) : '') },
            ]}
          />
        </div>
      )}
      {(cursors.length > 1 || page?.nextCursor) && (
        <Space className="ba-gap">
          <Button disabled={cursors.length === 1} onClick={() => setCursors((c) => c.slice(0, -1))}>
            {t('common.previous')}
          </Button>
          <Button disabled={!page?.nextCursor} onClick={() => page?.nextCursor && setCursors((c) => [...c, page.nextCursor])}>
            {t('common.next')}
          </Button>
        </Space>
      )}
    </>
  );
}

/** Emails the request to colleagues; answering it stays with who has the role. */
function ShareRequest({ request, onClose }: { request: LicenseRequest; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const share = useShareLicenseRequest();
  const [form] = Form.useForm<{ emails: string[]; note?: string }>();
  return (
    <Modal
      open
      title={t('billing.requests.shareTitle', { name: request.displayName ?? request.userPrincipalName })}
      okText={t('messages.send')}
      cancelText={t('home.cancel')}
      confirmLoading={share.isPending}
      onCancel={onClose}
      onOk={() => form.submit()}
    >
      <Form
        form={form}
        layout="vertical"
        onFinish={(v) =>
          void share.mutateAsync({ id: request.id, ...v }).then(
            () => {
              void message.success(t('billing.requests.shared'));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item name="emails" label={t('messages.shareTo')} rules={[{ required: true, message: t('users.required') }]}>
          <Select mode="tags" tokenSeparators={[',', ' ', ';']} maxCount={10} open={false} aria-label={t('messages.shareTo')} />
        </Form.Item>
        <Form.Item name="note" label={t('billing.requests.shareNote')}>
          <Input.TextArea rows={3} maxLength={2000} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

const statusColor = { PENDING: 'processing', APPROVED: 'success', DENIED: 'default' } as const;

/** Licenses › Requests (docs/11 M-170): approving assigns the license at once; without a free seat the request stays open. */
export function LicenseRequests({ me, free, plans }: { me: Me; free: (sku: string) => number | undefined; plans: (sku: string) => ServicePlan[] | null | undefined }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [status, setStatus] = useState('PENDING');
  const q = useLicenseRequests(status);
  const decide = useDecideLicenseRequest();
  const [open, setOpen] = useState<{ request: LicenseRequest; approve: boolean }>();
  const [sharing, setSharing] = useState<LicenseRequest>();
  const [text, setText] = useState('');
  const [off, setOff] = useState<string[]>([]);
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const start = (request: LicenseRequest, approve: boolean) => {
    decide.reset();
    setText('');
    setOff([]);
    setOpen({ request, approve });
  };
  const send = async () => {
    if (!open) return;
    try {
      const done = await decide.mutateAsync({ id: open.request.id, approve: open.approve, message: text.trim(), disabledPlans: off });
      void message.success(t(open.approve ? 'billing.requests.approved' : 'billing.requests.denied', { name: open.request.displayName ?? open.request.userPrincipalName }));
      if (done.appsError) void message.warning(t('billing.requests.appsFailed', { name: open.request.displayName ?? open.request.userPrincipalName }), 10);
      setOpen(undefined);
    } catch {
      // Shown in the dialog.
    }
  };
  const seats = open ? free(open.request.sku) : undefined;
  return (
    <>
      <Typography.Paragraph>{t('billing.requests.help')}</Typography.Paragraph>
      <OwnRequestProcess />
      <div className="ba-command-row">
        <Space wrap className="ba-toolbar ba-commands">
          <Select
            className="ba-filter-select"
            aria-label={t('billing.filter.label')}
            value={status}
            onChange={setStatus}
            options={['PENDING', 'APPROVED', 'DENIED', ''].map((v) => ({ value: v, label: t(`billing.requests.status.${v || 'ALL'}`) }))}
          />
        </Space>
      </div>
      {q.data && !q.data.ok ? (
        <SourceState result={q.data} systemName={t('systems.ID')} onRetry={() => void q.refetch()} />
      ) : (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('billing.requests.title')}>
          <Table<LicenseRequest>
            rowKey="id"
            loading={q.isPending}
            dataSource={q.data?.value ?? []}
            pagination={{ pageSize: 50, hideOnSinglePage: true, showSizeChanger: false }}
            locale={{ emptyText: t(status === 'PENDING' ? 'billing.requests.nonePending' : 'billing.requests.none') }}
            columns={[
              { title: t('billing.requests.person'), key: 'person', render: (_, r) => <Person me={me} id={r.userId} name={r.displayName} upn={r.userPrincipalName} /> },
              { title: t('billing.col.sku'), dataIndex: 'sku', className: 'ba-nowrap', render: (v: string) => <Typography.Text code>{v}</Typography.Text> },
              { title: t('billing.requests.reason'), dataIndex: 'reason' },
              { title: t('billing.requests.requestedAt'), dataIndex: 'requestedAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
              {
                title: t('billing.requests.state'),
                key: 'status',
                render: (_, r) => (
                  <>
                    <Tag color={statusColor[r.status]}>{t(`billing.requests.status.${r.status}`, { defaultValue: r.status })}</Tag>
                    {r.decisionMessage && (
                      <div>
                        <Typography.Text type="secondary">{r.decisionMessage}</Typography.Text>
                      </div>
                    )}
                  </>
                ),
              },
              ...(can(me, 'LicensesWrite')
                ? [
                    {
                      title: t('billing.col.actions'),
                      key: 'actions',
                      render: (_: unknown, r: LicenseRequest) =>
                        r.status === 'PENDING' && (
                          <Space>
                            <Button size="small" type="primary" aria-label={t('billing.requests.approveFor', { name: r.displayName ?? r.userPrincipalName, sku: r.sku })} onClick={() => start(r, true)}>
                              {t('billing.requests.approve')}
                            </Button>
                            <Button size="small" aria-label={t('billing.requests.denyFor', { name: r.displayName ?? r.userPrincipalName, sku: r.sku })} onClick={() => start(r, false)}>
                              {t('billing.requests.deny')}
                            </Button>
                            <Button size="small" aria-label={t('billing.requests.shareFor', { name: r.displayName ?? r.userPrincipalName, sku: r.sku })} onClick={() => setSharing(r)}>
                              {t('billing.requests.share')}
                            </Button>
                          </Space>
                        ),
                    },
                  ]
                : []),
            ]}
          />
        </div>
      )}
      {sharing && <ShareRequest request={sharing} onClose={() => setSharing(undefined)} />}
      <Modal
        open={!!open}
        title={open && t(open.approve ? 'billing.requests.approveTitle' : 'billing.requests.denyTitle', { name: open.request.displayName ?? open.request.userPrincipalName })}
        okText={t(open?.approve ? 'billing.requests.approve' : 'billing.requests.deny')}
        cancelText={t('home.cancel')}
        confirmLoading={decide.isPending}
        onOk={() => void send()}
        onCancel={() => setOpen(undefined)}
      >
        {open && (
          <>
            <Typography.Paragraph>
              {t(open.approve ? 'billing.requests.approveBody' : 'billing.requests.denyBody', { sku: open.request.sku })}
              {open.approve && seats !== undefined && ` ${t('billing.requests.free', { count: seats })}`}
            </Typography.Paragraph>
            <Form layout="vertical">
              {open.approve && !!plans(open.request.sku)?.length && (
                <Form.Item label={t('billing.apps.choose')}>
                  <ServicePlans name={open.request.sku} plans={plans(open.request.sku)} off={off} onChange={setOff} />
                </Form.Item>
              )}
              <Form.Item label={t('billing.requests.message')} htmlFor="license-request-message">
                <Input.TextArea id="license-request-message" rows={3} maxLength={500} value={text} onChange={(e) => setText(e.target.value)} />
              </Form.Item>
            </Form>
            {decide.isError && <Alert type="error" showIcon title={errorText(t, decide.error)} />}
          </>
        )}
      </Modal>
    </>
  );
}
