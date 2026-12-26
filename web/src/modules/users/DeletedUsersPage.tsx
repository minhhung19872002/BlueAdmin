import { useState } from 'react';
import { App, Button, Space, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { can, type Me } from '../../api/me';
import { ApiError, signInUrl } from '../../api/client';
import { useCapabilities, useDeletedUsers, useUserMutations, type DeletedUser } from '../../api/users';
import { ExportButton } from '../../components/ExportButton';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';
import { Loaded } from '../../components/Loaded';
import { formatDateTime } from '../../lib/format';
import { useLabelledSelection } from '../../components/labelledSelection';
import { OperationProgress } from './OperationProgress';
import { ResetPasswordDialog } from './ResetPasswordDialog';

/** Deleted users (spec 6.2.5): BlueID keeps them for a while (restoreUntil); restore or delete for good (contract 1.23, 8.7). */
export function DeletedUsersPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const caps = useCapabilities();
  const cap = caps.data?.deletedUsers;
  const d = useDeletedUsers(cap?.available === true);
  const m = useUserMutations();
  const rows = d.list.data?.value ?? [];
  const [selected, setSelected] = useState<string[]>([]);
  const [operationId, setOperationId] = useState<string>();
  const [resetting, setResetting] = useState<DeletedUser | null>(null);
  const selection = useLabelledSelection(rows, (u) => u.id, (u) => u.displayName, selected, setSelected);
  const canRestore = can(me, 'UsersDelete');

  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };
  const restore = (u: DeletedUser) =>
    void d.restore.mutateAsync(u.id).then(() => {
      setSelected((s) => s.filter((id) => id !== u.id));
      if (!can(me, 'UsersResetPassword') || !caps.data?.resetPassword.available) return void message.success(t('users.deleted.restored', { name: u.displayName }));
      // The old password works again: offer a new one straight away, as Microsoft asks for one while restoring (docs/11 M-100).
      modal.confirm({
        title: t('users.deleted.restored', { name: u.displayName }),
        content: t('users.deleted.newPassword'),
        okText: t('users.deleted.setPassword'),
        cancelText: t('users.deleted.keepPassword'),
        onOk: () => setResetting(u),
      });
    }, fail);
  // Several at once, in the background, with a result per person (as in the Microsoft 365 admin center, docs/11 M-100).
  const restoreSelected = () =>
    void m.bulk
      .mutateAsync({ action: 'restore', userIds: selected })
      .then((op) => {
        setOperationId(op.id);
        setSelected([]);
      }, fail);
  const purge = (u: DeletedUser) =>
    modal.confirm({
      title: t('users.deleted.purgeTitle', { name: u.displayName }),
      content: t('users.deleted.purgeBody'),
      okText: t('users.deleted.purge'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => d.purge.mutateAsync(u.id).then(() => setSelected((s) => s.filter((id) => id !== u.id)), fail),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.users.deleted')}
      </Typography.Title>
      <Typography.Paragraph>{t('users.deleted.help')}</Typography.Paragraph>
      {cap?.available && (
        <Space className="ba-toolbar ba-commands">
          {canRestore && (
            <Button type="primary" disabled={selected.length === 0} loading={m.bulk.isPending} onClick={restoreSelected}>
              {selected.length > 0 ? t('users.deleted.restoreSelected', { count: selected.length }) : t('users.deleted.restoreNone')}
            </Button>
          )}
          <ExportButton href="/api/users/deleted/export">
            {t('users.deleted.export')}
          </ExportButton>
        </Space>
      )}
      <Loaded query={caps} />
      {cap?.awaitingRequest && <SourceState result={{ state: 'AwaitingBlueId', system: 'ID', request: cap.awaitingRequest }} systemName={t('systems.ID')} />}
      {d.list.data && d.list.data.state !== 'Ok' && <SourceState result={d.list.data} systemName={t('systems.ID')} onRetry={() => void d.list.refetch()} />}
      {cap?.available && (
        <Loaded query={d.list}>
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
        <Table<DeletedUser>
          rowKey="id"
          loading={d.list.isPending}
          rowSelection={canRestore ? selection : undefined}
          dataSource={rows}
          locale={{ emptyText: d.list.data && !d.list.data.ok ? '–' : t('users.deleted.empty') }}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          columns={[
            { title: t('users.col.displayName'), dataIndex: 'displayName' },
            { title: t('users.col.userPrincipalName'), dataIndex: 'userPrincipalName' },
            { title: t('users.deleted.colDeleted'), dataIndex: 'deletedAt', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
            { title: t('users.deleted.colRestoreUntil'), dataIndex: 'restoreUntil', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
            {
              key: 'actions',
              render: (_, u) => (
                <Space>
                  <Button onClick={() => restore(u)}>{t('users.deleted.restore')}</Button>
                  <Button danger onClick={() => purge(u)}>
                    {t('users.deleted.purge')}
                  </Button>
                </Space>
              ),
            },
          ]}
        />
        </div>
        </Loaded>
      )}
      {resetting && <ResetPasswordDialog userId={resetting.id} name={resetting.displayName} onClose={() => setResetting(null)} />}
      {operationId && (
        <OperationProgress
          id={operationId}
          onClose={() => {
            setOperationId(undefined);
            void d.list.refetch();
          }}
        />
      )}
    </div>
  );
}
