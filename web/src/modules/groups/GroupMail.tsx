import { useState } from 'react';
import { App, Button, List, Select, Space, Spin, Switch, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useContacts } from '../../api/contacts';
import { useGroupMail } from '../../api/groupMail';
import { isSettingUp, SourceState } from '../../components/SourceState';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';

/** Mail of a group (docs/11 M-118, M-120): may outsiders write to it, and which contacts get its mail. */
export function GroupMail({ id, name, createdAt, canEdit }: { id: string; name: string; createdAt: string | null; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { mail, update } = useGroupMail(id);
  const [search, setSearch] = useState('');
  const [adding, setAdding] = useState<string>();
  const found = useContacts(search, null).list;
  if (mail.isPending) return <Spin />;
  if (mail.isError) return <ErrorView error={mail.error} onRetry={() => void mail.refetch()} />;
  const d = mail.data;
  if (d.state === 'NotFound' && !isSettingUp(d.state, createdAt)) return <Typography.Text type="secondary">{t('groups.mail.notKept')}</Typography.Text>;
  if (!d.ok || !d.value) return <SourceState result={d} systemName={t('systems.MAIL')} createdAt={createdAt} onRetry={() => void mail.refetch()} />;
  const g = d.value;
  const contacts = g.contacts ?? [];
  const save = (v: { allowExternalSenders?: boolean; copyToMembers?: boolean; contacts?: string[] }) =>
    update.mutateAsync({ ...v, name, etag: g.etag ?? '' }).then(
      () => {
        setAdding(undefined);
        void message.success(t('common.saved'));
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <Space orientation="vertical" className="ba-full" size="middle">
      <Space align="start">
        <Switch
          aria-label={t('groups.mail.allowExternal')}
          checked={g.allowExternalSenders}
          disabled={!canEdit}
          loading={update.isPending && update.variables?.allowExternalSenders !== undefined}
          onChange={(v) => void save({ allowExternalSenders: v })}
        />
        <div>
          <div>{t('groups.mail.allowExternal')}</div>
          <Typography.Text type="secondary">
            {g.whoCanPost === 'MEMBERS' || g.whoCanPost === 'MANAGERS' ? t(`groups.mail.post.${g.whoCanPost}`) : t('groups.mail.allowExternalHelp')}
          </Typography.Text>
        </div>
      </Space>
      {g.copyToMembers != null && (
        <Space align="start">
          <Switch
            aria-label={t('groups.mail.copy')}
            checked={g.copyToMembers}
            disabled={!canEdit}
            loading={update.isPending && update.variables?.copyToMembers !== undefined}
            onChange={(v) => void save({ copyToMembers: v })}
          />
          <div>
            <div>{t('groups.mail.copy')}</div>
            <Typography.Text type="secondary">{t('groups.mail.copyHelp')}</Typography.Text>
          </div>
        </Space>
      )}
      <Typography.Title level={3} className="ba-h3">
        {t('groups.mail.contacts')}
      </Typography.Title>
      <Typography.Text type="secondary">{t('groups.mail.contactsHelp')}</Typography.Text>
      {canEdit && (
        <Space.Compact block>
          <Select
            className="ba-full"
            aria-label={t('groups.mail.pick')}
            placeholder={t('groups.mail.pick')}
            showSearch={{ filterOption: false, onSearch: setSearch }}
            value={adding}
            onChange={setAdding}
            loading={found.isFetching}
            options={(found.data?.contacts.value ?? []).filter((c) => !contacts.some((x) => x.id === c.id)).map((c) => ({ value: c.id, label: `${c.displayName} (${c.email})` }))}
          />
          <Button type="primary" disabled={!adding} loading={update.isPending && update.variables?.contacts !== undefined} onClick={() => void save({ contacts: [...contacts.map((c) => c.id), adding!] })}>
            {t('groups.mail.add')}
          </Button>
        </Space.Compact>
      )}
      <List
        bordered
        size="small"
        dataSource={contacts}
        locale={{ emptyText: t('common.none') }}
        renderItem={(c) => (
          <List.Item
            actions={
              canEdit
                ? [
                    <Button key="r" size="small" type="link" danger aria-label={`${t('groups.removeMember')}: ${c.displayName ?? c.email ?? c.id}`} onClick={() => void save({ contacts: contacts.filter((x) => x.id !== c.id).map((x) => x.id) })}>
                      {t('groups.removeMember')}
                    </Button>,
                  ]
                : []
            }
          >
            <List.Item.Meta title={c.displayName ?? c.id} description={c.email} />
          </List.Item>
        )}
      />
      {(g.otherExternalMembers ?? []).length > 0 && <Typography.Text type="secondary">{t('groups.mail.others', { list: g.otherExternalMembers!.join(', ') })}</Typography.Text>}
    </Space>
  );
}
