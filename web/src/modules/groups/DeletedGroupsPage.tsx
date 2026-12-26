import { App, Button, Space, Table, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { useDeletedGroups, type DeletedGroup } from '../../api/groups';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';
import { formatDateTime } from '../../lib/format';

/** Deleted groups (spec 6.3): BlueID keeps them 30 days; restore brings back what the deletion took (contract 1.25, B-19). */
export function DeletedGroupsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const d = useDeletedGroups();
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const restore = (g: DeletedGroup) =>
    void d.restore.mutateAsync(g.id).then((r) => {
      // Nestings that would now loop or go too deep are left out by BlueID.
      if (r.skippedNestings.length > 0) void message.warning(t('groups.deleted.restoredSkipped', { name: g.displayName, count: r.skippedNestings.length }));
      else void message.success(t('groups.deleted.restored', { name: g.displayName }));
    }, fail);
  const purge = (g: DeletedGroup) =>
    modal.confirm({
      title: t('groups.deleted.purgeTitle', { name: g.displayName }),
      content: t('groups.deleted.purgeBody'),
      okText: t('groups.deleted.purge'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () => d.purge.mutateAsync(g.id).catch(fail),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.groups.deleted')}
      </Typography.Title>
      <Typography.Paragraph>{t('groups.deleted.help')}</Typography.Paragraph>
      <Loaded query={d.list}>
      {d.list.data && d.list.data.state !== 'Ok' ? (
        <SourceState result={d.list.data} systemName={t('systems.ID')} onRetry={() => void d.list.refetch()} />
      ) : (
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.groups.deleted')}>
        <Table<DeletedGroup>
          rowKey="id"
          loading={d.list.isPending}
          dataSource={d.list.data?.value ?? []}
          locale={{ emptyText: t('groups.deleted.empty') }}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          columns={[
            { title: t('groups.deleted.colName'), dataIndex: 'displayName' },
            { title: t('groups.deleted.colMail'), dataIndex: 'mail', render: (v: string | null) => v ?? '' },
            { title: t('users.deleted.colDeleted'), dataIndex: 'deletedAt', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
            { title: t('users.deleted.colRestoreUntil'), dataIndex: 'restoreUntil', render: (v: string | null) => formatDateTime(v, me.locale, me.timeZone) },
            {
              key: 'actions',
              render: (_, g) => (
                <Space>
                  <Button loading={d.restore.isPending && d.restore.variables === g.id} onClick={() => restore(g)} aria-label={t('groups.deleted.restoreName', { name: g.displayName })}>
                    {t('groups.deleted.restore')}
                  </Button>
                  <Button danger onClick={() => purge(g)} aria-label={t('groups.deleted.purgeName', { name: g.displayName })}>
                    {t('groups.deleted.purge')}
                  </Button>
                </Space>
              ),
            },
          ]}
        />
        </div>
      )}
      </Loaded>
    </div>
  );
}
