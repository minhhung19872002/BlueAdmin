import { useEffect, useState } from 'react';
import { App, Button, List, Select, Space, Typography } from 'antd';
import { ArrowDownOutlined, ArrowUpOutlined, DeleteOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useSetBlueIdPolicy, type ProfileCardPolicy } from '../../api/products';
import { errorText } from '../../components/Gated';

/** What a person's card shows in the Blue apps (docs/11 M-224, BlueID 1.52): which fields, in which order. */
export function ProfileCardForm({ policy, canEdit }: { policy: ProfileCardPolicy; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const save = useSetBlueIdPolicy();
  const [fields, setFields] = useState(policy.fields);
  useEffect(() => setFields(policy.fields), [policy]);
  const label = (name: string) => policy.available.find((f) => f.name === name)?.label ?? t(`profileCard.field.${name.replace('.', '_')}`, { defaultValue: name.replace(/^extensions\./, '') });
  const rest = policy.available.filter((f) => !fields.includes(f.name));
  const changed = fields.join() !== policy.fields.join();
  const submit = (value: string[] | null) =>
    void save.mutateAsync({ kind: 'profile-card', values: { fields: value } }).then(
      () => void message.success(t('settings.security.saved')),
      (e: unknown) => void message.error(errorText(t, e)),
    );
  const move = (i: number, by: number) => {
    const next = [...fields];
    [next[i], next[i + by]] = [next[i + by]!, next[i]!];
    setFields(next);
  };
  return (
    <Space orientation="vertical" className="ba-full">
      <Typography.Paragraph type="secondary">{t('profileCard.help')}</Typography.Paragraph>
      {policy.isDefault && <Typography.Text>{t('profileCard.usual')}</Typography.Text>}
      <List
        size="small"
        bordered
        dataSource={fields}
        rowKey={(f) => f}
        locale={{ emptyText: t('profileCard.none') }}
        renderItem={(f, i) => (
          <List.Item
            actions={
              canEdit
                ? [
                    <Button key="up" size="small" icon={<ArrowUpOutlined />} disabled={i === 0} aria-label={t('profileCard.up', { name: label(f) })} onClick={() => move(i, -1)} />,
                    <Button key="down" size="small" icon={<ArrowDownOutlined />} disabled={i === fields.length - 1} aria-label={t('profileCard.down', { name: label(f) })} onClick={() => move(i, 1)} />,
                    <Button key="remove" size="small" icon={<DeleteOutlined />} aria-label={t('profileCard.remove', { name: label(f) })} onClick={() => setFields(fields.filter((x) => x !== f))} />,
                  ]
                : []
            }
          >
            {label(f)}
          </List.Item>
        )}
      />
      {canEdit && (
        <>
          <Select<string>
            className="ba-full"
            value={null}
            disabled={rest.length === 0}
            placeholder={t('profileCard.add')}
            aria-label={t('profileCard.add')}
            options={rest.map((f) => ({ value: f.name, label: label(f.name) }))}
            onChange={(f) => setFields([...fields, f])}
          />
          <Space wrap>
            <Button type="primary" disabled={!changed} loading={save.isPending} onClick={() => submit(fields)}>
              {t('common.save')}
            </Button>
            <Button disabled={policy.isDefault && !changed} onClick={() => (policy.isDefault ? setFields(policy.fields) : submit(null))}>
              {t('profileCard.reset')}
            </Button>
          </Space>
        </>
      )}
    </Space>
  );
}
