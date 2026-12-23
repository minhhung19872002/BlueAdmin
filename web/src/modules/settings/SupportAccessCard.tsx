import { App, Button, Card, Space, Spin, Switch, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import type { Me } from '../../api/me';
import { useSupportAccess, type SupportAccessRequest } from '../../api/products';
import { errorText } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { SupportRequestStatus } from '../../components/SupportRequestStatus';
import { formatDateTime } from '../../lib/format';

/** Support access (docs/11 M-231, like Customer Lockbox): the switch and the sessions the platform's support asked for. */
export function SupportAccessCard({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const s = useSupportAccess();
  if (s.get.isPending) return <Spin />;
  if (s.get.isError) return <ErrorView error={s.get.error} onRetry={() => void s.get.refetch()} />;
  const d = s.get.data;
  const retry = () => void s.get.refetch();
  if (!d.approvalRequired.ok) return <SourceState result={d.approvalRequired} systemName={t('systems.ID')} onRetry={retry} />;
  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };
  const when = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  const decide = (r: SupportAccessRequest, approve: boolean) =>
    modal.confirm({
      title: t(approve ? 'supportAccess.approveTitle' : 'supportAccess.denyTitle', { name: r.operatorName ?? '' }),
      content: approve ? t('supportAccess.approveBody', { user: r.userPrincipalName ?? r.userId, minutes: r.minutes, until: when(r.expiresAt) }) : t('supportAccess.denyBody'),
      okText: t(approve ? 'supportAccess.approve' : 'supportAccess.deny'),
      onOk: () => s.decide.mutateAsync({ id: r.id, approve }).then(() => void message.success(t(approve ? 'supportAccess.approved' : 'supportAccess.denied')), fail),
    });
  return (
    <Card>
      <Space orientation="vertical" className="ba-full" size="middle">
        <Space>
          <Switch
            checked={d.approvalRequired.value === true}
            disabled={!d.canEdit}
            loading={s.save.isPending}
            aria-label={t('supportAccess.required')}
            onChange={(v) => void s.save.mutateAsync(v).then(() => message.success(t('common.saved')), fail)}
          />
          <Typography.Text>{t('supportAccess.required')}</Typography.Text>
        </Space>
        <Typography.Text type="secondary">{t(d.approvalRequired.value ? 'supportAccess.onHelp' : 'supportAccess.offHelp')}</Typography.Text>
        <Typography.Title level={3} className="ba-h3">
          {t('supportAccess.requests')}
        </Typography.Title>
        {!d.requests.ok ? (
          <SourceState result={d.requests} systemName={t('systems.ID')} onRetry={retry} />
        ) : (
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('supportAccess.requests')}>
            <Table<SupportAccessRequest>
              rowKey="id"
              size="small"
              pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }}
              dataSource={d.requests.value ?? []}
              locale={{ emptyText: t('supportAccess.none') }}
              columns={[
                {
                  title: t('supportAccess.who'),
                  key: 'who',
                  render: (_, r) => (
                    <>
                      <div>{r.operatorName}</div>
                      <Typography.Text type="secondary">{t('supportAccess.as', { user: r.userPrincipalName ?? r.userId, minutes: r.minutes })}</Typography.Text>
                    </>
                  ),
                },
                { title: t('supportAccess.reason'), dataIndex: 'reason' },
                { title: t('supportAccess.sent'), dataIndex: 'requestedAt', render: when },
                {
                  title: t('supportAccess.state'),
                  key: 'state',
                  render: (_, r) =>
                    r.status === 'PENDING' && d.canEdit ? (
                      <Space>
                        <Button size="small" type="primary" onClick={() => decide(r, true)}>
                          {t('supportAccess.approve')}
                        </Button>
                        <Button size="small" onClick={() => decide(r, false)}>
                          {t('supportAccess.deny')}
                        </Button>
                      </Space>
                    ) : (
                      <SupportRequestStatus request={r} />
                    ),
                },
              ]}
            />
          </div>
        )}
      </Space>
    </Card>
  );
}
