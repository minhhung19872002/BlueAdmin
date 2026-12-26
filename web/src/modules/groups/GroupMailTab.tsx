import { useState } from 'react';
import { Alert, App, Button, List, Popconfirm, Select, Space, Spin, Switch, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useContacts } from '../../api/contacts';
import { useGroupMail } from '../../api/groupMail';
import { errorText } from '../../components/Gated';
import { pickerText } from '../../components/Loaded';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';

const MAX_CONTACTS = 500;

/** Outside senders and mail contacts of a group (docs/11 M-110, M-118, M-120), kept by BlueMail. */
export function GroupMailTab({ id }: { id: string }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { mail, save } = useGroupMail(id);
  const [adding, setAdding] = useState<string>();
  const [search, setSearch] = useState('');
  const found = useContacts(search, null).list;
  if (mail.isPending) return <Spin />;
  if (mail.isError) return <ErrorView error={mail.error} onRetry={() => void mail.refetch()} />;
  const system = t('systems.MAIL');
  if (mail.data.code === 'group_not_found') return <Alert role="status" type="info" showIcon title={t('groups.mail.notYet', { system })} />;
  const d = mail.data.value;
  if (!mail.data.ok || !d) return <SourceState result={mail.data} systemName={system} onRetry={() => void mail.refetch()} />;

  const contacts = d.contacts ?? [];
  const others = d.otherExternalMembers ?? [];
  const change = (v: { allowExternalSenders?: boolean; contacts?: string[] }) =>
    save.mutateAsync({ etag: d.etag ?? '', ...v }).then(
      () => {
        setAdding(undefined);
        void message.success(t('common.saved'));
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  const membersOnly = d.whoCanPost === 'MEMBERS' || d.whoCanPost === 'MANAGERS';

  return (
    <Space orientation="vertical" className="ba-full" size="middle">
      <div>
        <Space>
          <Switch
            aria-label={t('groups.mail.external')}
            checked={d.allowExternalSenders}
            loading={save.isPending && save.variables?.allowExternalSenders !== undefined}
            disabled={save.isPending}
            onChange={(on) => void change({ allowExternalSenders: on })}
          />
          <span>{t('groups.mail.external')}</span>
        </Space>
        <div>
          <Typography.Text type="secondary">{t('groups.mail.externalHelp')}</Typography.Text>
        </div>
      </div>
      {membersOnly && <Alert role="status" type="info" showIcon title={t(`groups.mail.only.${d.whoCanPost}`, { system })} />}
      <Typography.Title level={3} className="ba-h3">
        {t('groups.mail.contacts')}
      </Typography.Title>
      <Typography.Text type="secondary">{t('groups.mail.contactsHelp')}</Typography.Text>
      <Space.Compact block>
        <Select
          showSearch
          allowClear
          className="ba-full"
          aria-label={t('groups.mail.choose')}
          placeholder={t('groups.mail.choose')}
          value={adding}
          disabled={contacts.length >= MAX_CONTACTS}
          onChange={(v: string | undefined) => setAdding(v)}
          onSearch={setSearch}
          filterOption={false}
          loading={found.isFetching}
          notFoundContent={pickerText(t, found, found.data?.contacts.ok)}
          options={(found.data?.contacts.value ?? []).filter((c) => !contacts.some((x) => x.id === c.id)).map((c) => ({ value: c.id, label: `${c.displayName} (${c.email})` }))}
        />
        <Button type="primary" disabled={!adding || save.isPending} loading={save.isPending && !!adding} onClick={() => void change({ contacts: [...contacts.map((c) => c.id), adding!] })}>
          {t('groups.mail.add')}
        </Button>
      </Space.Compact>
      <List
        bordered
        size="small"
        dataSource={contacts}
        pagination={contacts.length > 50 && { pageSize: 50, showSizeChanger: false, size: 'small' }}
        locale={{ emptyText: t('groups.mail.none') }}
        renderItem={(c) => (
          <List.Item
            actions={[
              <Popconfirm
                key="r"
                title={t('groups.removeMemberConfirm', { name: c.displayName })}
                okText={t('groups.removeMember')}
                cancelText={t('home.cancel')}
                onConfirm={() => change({ contacts: contacts.filter((x) => x.id !== c.id).map((x) => x.id) })}
              >
                <Button size="small" type="link" danger disabled={save.isPending} aria-label={t('orgUnits.removeName', { name: c.displayName })}>
                  {t('groups.removeMember')}
                </Button>
              </Popconfirm>,
            ]}
          >
            <List.Item.Meta title={c.displayName} description={c.email} />
          </List.Item>
        )}
      />
      {others.length > 0 && (
        <>
          <Typography.Title level={3} className="ba-h3">
            {t('groups.mail.others')}
          </Typography.Title>
          <Typography.Text type="secondary">{t('groups.mail.othersHelp', { system })}</Typography.Text>
          <List bordered size="small" dataSource={others} renderItem={(a) => <List.Item>{a}</List.Item>} />
        </>
      )}
    </Space>
  );
}
