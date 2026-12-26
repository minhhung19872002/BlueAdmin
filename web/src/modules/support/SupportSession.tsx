import { useState } from 'react';
import { Alert, App, Button, Input, Select, Space, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import type { SupportAccessRequest } from '../../api/products';
import { useSessionRequests, useSupportActions, type SupportSessionStart } from '../../api/service';
import { errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';
import { SupportRequestStatus } from '../../components/SupportRequestStatus';
import { formatDateTime } from '../../lib/format';

/**
 * The operator signs in as someone of the customer's organization (BlueID contract 9). BlueID's link works once and in this browser
 * only, so it is offered as a link to press, not opened behind the operator's back. An organization that approves sessions first
 * (contract 1.47) gets a request; once approved, the session starts from the list. `onTyped` tells the panel around it whether a user or
 * a reason is waiting to be sent.
 */
export function SupportSession({ me, id, onTyped }: { me: Me; id: string; onTyped: (typed: boolean) => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const a = useSupportActions(true);
  const requests = useSessionRequests(id);
  const [user, setUser] = useState('');
  const [reason, setReason] = useState('');
  const [minutes, setMinutes] = useState(60);
  const [ready, setReady] = useState<SupportSessionStart | null>(null);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const when = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  const show = (s: SupportSessionStart) => {
    setReady(s);
    setReason('');
    onTyped(false);
  };
  const type = (nextUser: string, nextReason: string) => {
    setUser(nextUser);
    setReason(nextReason);
    onTyped(!!nextUser.trim() || !!nextReason.trim());
  };
  const rows = requests.data?.value ?? [];
  return (
    <>
      <Typography.Title level={3} className="ba-h3">
        {t('support.session')}
      </Typography.Title>
      <Typography.Text type="secondary">{t('support.sessionHelp')}</Typography.Text>
      <Space wrap>
        <Input aria-label={t('support.sessionUser')} placeholder={t('support.sessionUser')} value={user} onChange={(e) => type(e.target.value, reason)} />
        <Input aria-label={t('support.sessionReason')} placeholder={t('support.sessionReason')} maxLength={480} value={reason} onChange={(e) => type(user, e.target.value)} />
        <Select
          aria-label={t('support.sessionMinutes')}
          value={minutes}
          onChange={setMinutes}
          options={[15, 30, 60, 120].map((n) => ({ value: n, label: t('support.minutes', { count: n }) }))}
        />
        <Button disabled={!user.trim() || !reason.trim()} loading={a.session.isPending} onClick={() => void a.session.mutateAsync({ id, userId: user.trim(), reason, minutes }).then(show, fail)}>
          {t('support.openSession')}
        </Button>
      </Space>
      {ready &&
        (ready.url ? (
          <Alert
            type="success"
            showIcon
            title={t('support.sessionReady', { until: ready.endsAt ? when(ready.endsAt) : '' })}
            action={
              <Button type="primary" href={ready.url} target="_blank" rel="noopener noreferrer" onClick={() => setTimeout(() => setReady(null), 0)}>
                {t('support.sessionGo')}
              </Button>
            }
          />
        ) : (
          <Alert type="info" showIcon title={t('support.sessionWaiting', { until: ready.request ? when(ready.request.expiresAt) : '' })} />
        ))}
      <Loaded query={requests} />
      {requests.data && !requests.data.ok && <Alert type="warning" showIcon title={t('support.sessionRequestsFailed')} />}
      {rows.length > 0 && (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('supportAccess.requests')}>
          <Table<SupportAccessRequest>
            rowKey="id"
            size="small"
            pagination={false}
            dataSource={rows}
            columns={[
              { title: t('supportAccess.user'), key: 'user', render: (_, r) => r.userPrincipalName ?? r.userId },
              { title: t('supportAccess.sent'), dataIndex: 'requestedAt', render: when },
              {
                title: t('supportAccess.state'),
                key: 'state',
                render: (_, r) =>
                  r.status === 'APPROVED' && !r.startedAt ? (
                    <Button size="small" type="primary" loading={a.startSession.isPending} onClick={() => void a.startSession.mutateAsync({ id, sessionRequestId: r.id }).then(show, fail)}>
                      {t('support.sessionStart')}
                    </Button>
                  ) : (
                    <SupportRequestStatus request={r} />
                  ),
              },
            ]}
          />
        </div>
      )}
    </>
  );
}
