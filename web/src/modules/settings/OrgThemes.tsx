import { useState } from 'react';
import { App, Button, Card, ColorPicker, Drawer, Form, Input, List, Select, Space, Spin, Typography } from 'antd';
import { ArrowDownOutlined, ArrowUpOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useGroups } from '../../api/groups';
import { useOrgThemes, type OrgTheme } from '../../api/products';
import { errorText } from '../../components/Gated';
import { pickerText } from '../../components/Loaded';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { showRefused } from '../../lib/refusedField';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { readableWithWhite } from '../../lib/contrast';
import { ImageRow } from './ImageRow';

const maxThemes = 5;
const maxGroups = 20;

/** Custom themes (docs/11 M-237): the Blue apps take the first theme that fits one of the person's groups. */
export function OrgThemesCard({ canEdit }: { canEdit: boolean }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const themes = useOrgThemes();
  const [open, setOpen] = useState<string | 'new' | null>(null);
  if (themes.list.isPending) return <Spin />;
  if (themes.list.isError) return <ErrorView error={themes.list.error} onRetry={() => void themes.list.refetch()} />;
  if (!themes.list.data.ok) return <SourceState result={themes.list.data} systemName={t('systems.ID')} onRetry={() => void themes.list.refetch()} />;
  const rows = themes.list.data.value ?? [];
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const move = (i: number, by: number) => {
    const ids = rows.map((r) => r.id);
    [ids[i], ids[i + by]] = [ids[i + by]!, ids[i]!];
    void themes.order.mutateAsync(ids).catch(fail);
  };
  return (
    <Card>
      <Typography.Paragraph type="secondary">{t('themes.help')}</Typography.Paragraph>
      <List
        dataSource={rows}
        locale={{ emptyText: t('themes.none') }}
        renderItem={(r, i) => (
          <List.Item
            actions={
              canEdit
                ? [
                    <Button key="up" size="small" icon={<ArrowUpOutlined />} disabled={i === 0 || themes.order.isPending} aria-label={t('themes.up', { name: r.name })} onClick={() => move(i, -1)} />,
                    <Button key="down" size="small" icon={<ArrowDownOutlined />} disabled={i === rows.length - 1 || themes.order.isPending} aria-label={t('themes.down', { name: r.name })} onClick={() => move(i, 1)} />,
                    <Button
                      key="delete"
                      size="small"
                      type="link"
                      danger
                      aria-label={t('themes.deleteName', { name: r.name })}
                      onClick={() =>
                        modal.confirm({
                          title: t('themes.deleteTitle', { name: r.name }),
                          content: t('themes.deleteBody'),
                          okText: t('common.delete'),
                          okButtonProps: { danger: true },
                          onOk: () => themes.remove.mutateAsync(r.id).catch(fail),
                        })
                      }
                    >
                      {t('common.delete')}
                    </Button>,
                  ]
                : []
            }
          >
            <List.Item.Meta
              avatar={<span className="ba-swatch" aria-hidden="true" style={{ background: r.accentColor ?? undefined }} />}
              title={
                canEdit ? (
                  <Button type="link" className="ba-link-cell" onClick={() => setOpen(r.id)}>
                    {r.name}
                  </Button>
                ) : (
                  r.name
                )
              }
              description={r.groups.map((g) => g.displayName ?? g.id).join(', ') || t('themes.noGroups')}
            />
          </List.Item>
        )}
      />
      {canEdit && (
        <Button icon={<PlusOutlined />} disabled={rows.length >= maxThemes} onClick={() => setOpen('new')}>
          {t('themes.add')}
        </Button>
      )}
      {open && <ThemeDrawer key={open} theme={rows.find((r) => r.id === open)} onSaved={(id) => setOpen(id)} onClose={() => setOpen(null)} />}
    </Card>
  );
}

interface ThemeForm {
  name: string;
  accentColor: string;
  groups: { value: string; label: string }[];
}

/** Name, color and groups; the logos once BlueID has the theme. */
function ThemeDrawer({ theme, onSaved, onClose }: { theme: OrgTheme | undefined; onSaved: (id: string) => void; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const themes = useOrgThemes();
  const [form] = Form.useForm<ThemeForm>();
  const guard = useDiscardGuard(onClose);
  const [search, setSearch] = useState('');
  const found = useGroups('', search, null);
  return (
    <Drawer open size={480} title={theme?.name ?? t('themes.add')} onClose={guard.close}>
      <Form<ThemeForm>
        form={form}
        onValuesChange={guard.changed}
        layout="vertical"
        initialValues={{ name: theme?.name ?? '', accentColor: theme?.accentColor ?? undefined, groups: (theme?.groups ?? []).map((g) => ({ value: g.id, label: g.displayName ?? g.id })) }}
        onFinish={(v) =>
          void themes.save.mutateAsync({ id: theme?.id, name: v.name, accentColor: v.accentColor, groupIds: v.groups.map((g) => g.value) }).then(
            (saved) => {
              void message.success(t('common.saved'));
              guard.clean();
              onSaved(saved.id);
            },
            (e: unknown) => {
              if (!showRefused(form, t, e, { groupIds: 'groups' })) void message.error(errorText(t, e));
            },
          )
        }
      >
        <Form.Item name="name" label={t('themes.name')} rules={[{ required: true, whitespace: true, message: t('users.required') }]}>
          <Input maxLength={64} />
        </Form.Item>
        {/* No required mark: antd would put aria-required on the trigger, which has no role (WCAG 4.1.2). */}
        <Form.Item
          name="accentColor"
          label={t('settings.profile.field.accentColor')}
          extra={t('themes.colorHelp')}
          rules={[
            { validator: (_, v?: string) => (!v ? Promise.reject(new Error(t('error.color_invalid'))) : readableWithWhite(v) ? Promise.resolve() : Promise.reject(new Error(t('error.branding_color_contrast')))) },
          ]}
          getValueFromEvent={(c: { toHexString: () => string } | null) => c?.toHexString() ?? null}
        >
          <ColorPicker format="hex" showText disabledAlpha aria-label={t('settings.profile.field.accentColor')} />
        </Form.Item>
        {/* A validator rather than required: antd would put aria-required on the Select wrapper, which has no role (WCAG 4.1.2). */}
        <Form.Item
          name="groups"
          label={t('themes.groups')}
          extra={t('themes.groupsHelp')}
          required
          rules={[{ validator: (_, v?: unknown[]) => (v?.length && v.length <= maxGroups ? Promise.resolve() : Promise.reject(new Error(t('error.theme_groups_invalid')))) }]}
        >
          <Select
            mode="multiple"
            labelInValue
            filterOption={false}
            onSearch={setSearch}
            aria-label={t('themes.groups')}
            loading={found.isFetching}
            notFoundContent={pickerText(t, found, found.data?.groups.ok)}
            options={(found.data?.groups.value ?? []).map((g) => ({ value: g.id, label: g.displayName }))}
          />
        </Form.Item>
        <Button type="primary" htmlType="submit" loading={themes.save.isPending}>
          {t('common.save')}
        </Button>
      </Form>
      {theme && (
        <Space orientation="vertical" className="ba-full ba-gap">
          <Typography.Title level={3} className="ba-h3">
            {t('themes.logos')}
          </Typography.Title>
          <Typography.Text type="secondary">{t('themes.logosHelp')}</Typography.Text>
          <ImageRow name={t('settings.profile.logo')} has={theme.hasLogo} accept="image/png" canEdit save={(image) => themes.logo.mutateAsync({ id: theme.id, kind: 'logo', image })} />
          <ImageRow name={t('settings.profile.logo-dark')} has={theme.hasDarkLogo} accept="image/png" canEdit save={(image) => themes.logo.mutateAsync({ id: theme.id, kind: 'logo-dark', image })} />
        </Space>
      )}
    </Drawer>
  );
}
