import { useState } from 'react';
import { App, Button, Form, Input, InputNumber, Modal, Space, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useCapabilities, useGuests, type Guest } from '../../api/users';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';
import { formatDateTime } from '../../lib/format';
import { useDiscardGuard } from '../../lib/useDiscardGuard';

const stateColor: Record<string, string> = { PENDING: 'warning', ACCEPTED: 'success', EXPIRED: 'default' };

/** Guests (spec 6.2.6): invited through BlueID, kept for a number of days, reviewed or removed (contract 1.23). */
export function GuestsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const caps = useCapabilities();
  const cap = caps.data?.guests;
  const g = useGuests();
  const [inviting, setInviting] = useState(false);
  const [reviewing, setReviewing] = useState<Guest>();
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const remove = (x: Guest) =>
    modal.confirm({
      title: t('users.guests.removeTitle', { name: x.displayName }),
      content: t('users.guests.removeBody'),
      okText: t('users.guests.remove'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => g.remove.mutateAsync(x.id).catch(fail),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.users.guests')}
      </Typography.Title>
      <Typography.Paragraph>{t('users.guests.help')}</Typography.Paragraph>
      <Space className="ba-toolbar ba-commands">
        <GatedButton type="primary" capability={cap} onClick={() => setInviting(true)}>
          {t('users.guests.invite')}
        </GatedButton>
      </Space>
      {g.list.data && g.list.data.state !== 'Ok' && <SourceState result={g.list.data} systemName={t('systems.ID')} onRetry={() => void g.list.refetch()} />}
      <Loaded query={g.list}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
        <Table<Guest>
          rowKey="id"
          loading={g.list.isPending}
          dataSource={g.list.data?.value ?? []}
          locale={{ emptyText: g.list.data && !g.list.data.ok ? '–' : t('users.guests.empty') }}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          columns={[
            { title: t('users.col.displayName'), dataIndex: 'displayName' },
            { title: t('users.guests.colMail'), dataIndex: 'mail' },
            {
              title: t('users.guests.colState'),
              dataIndex: 'invitationState',
              render: (v: string | null) => (v ? <Tag color={stateColor[v] ?? 'default'}>{t(`users.guests.state.${v}`, { defaultValue: v })}</Tag> : ''),
            },
            { title: t('users.guests.colExpires'), dataIndex: 'expiresAt', render: (v: string | null) => (v ? formatDateTime(v, me.locale, me.timeZone) : t('users.guests.never')) },
            { title: t('users.col.lastSignInAt'), dataIndex: 'lastSignInAt', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
            {
              key: 'actions',
              render: (_, x) =>
                cap?.available && (
                  <Space>
                    <Button onClick={() => setReviewing(x)}>{t('users.guests.review')}</Button>
                    <Button danger onClick={() => remove(x)}>
                      {t('users.guests.remove')}
                    </Button>
                  </Space>
                ),
            },
          ]}
        />
      </div>
      </Loaded>
      {inviting && (
        <DaysModal
          title={t('users.guests.invite')}
          okText={t('users.guests.send')}
          withEmail
          loading={g.invite.isPending}
          onClose={() => setInviting(false)}
          onSubmit={(v) =>
            g.invite.mutateAsync({ email: v.email!, displayName: v.displayName, expiresInDays: v.days }).then(() => {
              void message.success(t('users.guests.sent', { email: v.email }));
              setInviting(false);
            }, fail)
          }
        />
      )}
      {reviewing && (
        <DaysModal
          title={t('users.guests.reviewTitle', { name: reviewing.displayName })}
          okText={t('users.guests.keep')}
          loading={g.review.isPending}
          onClose={() => setReviewing(undefined)}
          onSubmit={(v) =>
            g.review.mutateAsync({ id: reviewing.id, expiresInDays: v.days }).then(() => {
              void message.success(t('common.saved'));
              setReviewing(undefined);
            }, fail)
          }
        />
      )}
    </div>
  );
}

type DaysValues = { email?: string; displayName?: string; days: number };

function DaysModal(props: { title: string; okText: string; withEmail?: boolean; loading: boolean; onClose: () => void; onSubmit: (v: DaysValues) => Promise<void> }) {
  const { t } = useTranslation();
  const [form] = Form.useForm<DaysValues>();
  const guard = useDiscardGuard(props.onClose);
  return (
    <Modal open title={props.title} okText={props.okText} cancelText={t('home.cancel')} confirmLoading={props.loading} onOk={() => form.submit()} onCancel={guard.close} destroyOnHidden>
      <Form form={form} name="guest" layout="vertical" initialValues={{ days: 90 }} onValuesChange={guard.changed} onFinish={(v) => void props.onSubmit(v)}>
        {props.withEmail && (
          <>
            <Form.Item name="email" label={t('users.guests.colMail')} rules={[{ required: true, message: t('users.required') }, { type: 'email', message: t('error.email_invalid') }]}>
              <Input type="email" maxLength={254} />
            </Form.Item>
            <Form.Item name="displayName" label={t('users.col.displayName')}>
              <Input maxLength={256} />
            </Form.Item>
          </>
        )}
        <Form.Item name="days" label={t('users.guests.days')} rules={[{ required: true, message: t('users.required') }]}>
          <InputNumber min={1} max={365} precision={0} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
