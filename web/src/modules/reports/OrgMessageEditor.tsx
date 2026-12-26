import { useEffect, useState } from 'react';
import { Button, Card, Checkbox, DatePicker, Drawer, Form, Input, Radio, Select, Space, Typography } from 'antd';
import type { Dayjs } from 'dayjs';
import type { i18n as I18n } from 'i18next';
import { useTranslation } from 'react-i18next';
import { useGroups } from '../../api/groups';
import { orgMessageObjectives, orgMessageRepeats, type OrgMessageInput, type OrgMessages, type Texts } from '../../api/orgMessages';
import { pickerText } from '../../components/Loaded';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { fromWall, toWall } from '../../lib/zonedPicker';

const locales = ['en', 'vi'] as const;
export const templates = ['mfa', 'storage', 'profile', 'phishing'] as const;

/** A ready-made message in both languages; the writer adds the link, the products and the dates. */
export function templateMessage(i18n: I18n, key: string, timeZone: string): OrgMessageInput {
  const all = (part: 'title' | 'body'): Texts => Object.fromEntries(locales.map((l) => [l, i18n.getFixedT(l)(`orgMessages.templates.${key}.${part}`)]));
  return { ...blank(timeZone), title: all('title'), body: all('body'), objective: key === 'storage' ? 'ADOPTION' : key === 'profile' ? 'ONBOARDING' : 'SECURITY' };
}

const blank = (timeZone: string): OrgMessageInput => ({
  title: {}, body: {}, buttonText: {}, buttonUrl: null, products: [], groups: [], urgent: false, objective: 'OTHER', repeatDays: 0,
  startAt: new Date().toISOString(), endAt: fromWall(toWall(new Date(), timeZone).add(14, 'day').endOf('day'), timeZone),
});

type Values = Omit<OrgMessageInput, 'startAt' | 'endAt' | 'groups' | 'buttonUrl'> & {
  buttonUrl: string;
  startAt: Dayjs;
  endAt: Dayjs;
  audience: 'everyone' | 'groups';
  groups: { value: string; label: string }[];
};

const clean = (v: Texts | undefined): Texts => Object.fromEntries(Object.entries(v ?? {}).filter(([, s]) => s?.trim()));

export function OrgMessageEditor({ timeZone, value, products, canApprove, busy, onClose, onSave }: {
  /** The admin's own: the dates are typed and shown on its clock. */
  timeZone: string;
  value?: OrgMessageInput;
  products: OrgMessages['products'];
  canApprove: boolean;
  busy: boolean;
  onClose: () => void;
  onSave: (v: OrgMessageInput, submit: boolean) => void;
}) {
  const { t } = useTranslation();
  const guard = useDiscardGuard(onClose);
  // A new value: the draft was saved, though sending it was refused and the editor stays.
  const { clean: saved } = guard;
  useEffect(() => saved(), [value, saved]);
  const [form] = Form.useForm<Values>();
  const [first] = useState(() => {
    const v = value ?? blank(timeZone);
    // A copy of a finished message starts now.
    const over = Date.parse(v.endAt) < Date.now();
    const dates = over ? blank(timeZone) : v;
    return {
      title: v.title, body: v.body, buttonText: v.buttonText, buttonUrl: v.buttonUrl ?? '', products: v.products, urgent: v.urgent, objective: v.objective, repeatDays: v.repeatDays,
      startAt: toWall(dates.startAt, timeZone), endAt: toWall(dates.endAt, timeZone), audience: v.groups.length ? 'groups' : 'everyone',
      groups: v.groups.map((g) => ({ value: g.id, label: g.name })),
    } as Values;
  });
  const audience = Form.useWatch('audience', form) ?? first.audience;
  const save = (submit: boolean) =>
    void form.validateFields().then(
      (v) =>
        onSave(
          {
            title: clean(v.title), body: clean(v.body), buttonText: clean(v.buttonText), buttonUrl: v.buttonUrl?.trim() || null, products: v.products ?? [], urgent: !!v.urgent, objective: v.objective, repeatDays: v.repeatDays,
            groups: v.audience === 'groups' ? (v.groups ?? []).map((g) => ({ id: g.value, name: g.label })) : [],
            startAt: fromWall(v.startAt, timeZone), endAt: fromWall(v.endAt, timeZone),
          },
          submit,
        ),
      () => undefined,
    );
  return (
    <Drawer
      open
      size="large"
      title={t('orgMessages.editorTitle')}
      onClose={guard.close}
      footer={
        <Space wrap>
          <Button type="primary" loading={busy} onClick={() => save(true)}>
            {t(canApprove ? 'orgMessages.schedule' : 'orgMessages.submit')}
          </Button>
          <Button loading={busy} onClick={() => save(false)}>
            {t('orgMessages.saveDraft')}
          </Button>
          <Button onClick={guard.close}>{t('home.cancel')}</Button>
        </Space>
      }
    >
      <Form form={form} layout="vertical" initialValues={first} onValuesChange={guard.changed}>
        <Form.Item name="objective" label={t('orgMessages.objective')}>
          <Select options={orgMessageObjectives.map((o) => ({ value: o, label: t(`orgMessages.objectives.${o}`) }))} />
        </Form.Item>
        <Typography.Paragraph type="secondary">{t('orgMessages.languages')}</Typography.Paragraph>
        {locales.map((l) => (
          <Card key={l} size="small" className="ba-gap" title={<h3 className="ba-card-title">{t(`orgMessages.locale.${l}`)}</h3>}>
            <Form.Item
              name={['title', l]}
              label={t('orgMessages.titleIn', { language: t(`orgMessages.locale.${l}`) })}
              dependencies={[['title', 'en'], ['title', 'vi']]}
              rules={[{ validator: () => (locales.some((x) => (form.getFieldValue(['title', x]) as string | undefined)?.trim()) ? Promise.resolve() : Promise.reject(new Error(t('orgMessages.titleRequired')))) }]}
            >
              <Input maxLength={60} showCount />
            </Form.Item>
            <Form.Item name={['body', l]} label={t('orgMessages.bodyIn', { language: t(`orgMessages.locale.${l}`) })}>
              <Input.TextArea rows={3} maxLength={300} showCount />
            </Form.Item>
            <Form.Item name={['buttonText', l]} label={t('orgMessages.buttonIn', { language: t(`orgMessages.locale.${l}`) })}>
              <Input maxLength={30} showCount />
            </Form.Item>
          </Card>
        ))}
        <Form.Item name="buttonUrl" label={t('orgMessages.buttonUrl')} rules={[{ pattern: /^\s*(https:\/\/\S+)?\s*$/i, message: t('error.url_invalid') }]}>
          <Input maxLength={2048} />
        </Form.Item>
        <Form.Item name="products" label={t('orgMessages.products')}>
          <Checkbox.Group
            options={products.map((p) => ({ value: p.product, label: p.showsMessages ? t(`systems.${p.product}`) : t('orgMessages.notYet', { product: t(`systems.${p.product}`) }) }))}
          />
        </Form.Item>
        <Form.Item name="audience" label={t('orgMessages.recipients')}>
          <Radio.Group options={[{ value: 'everyone', label: t('orgMessages.everyone') }, { value: 'groups', label: t('orgMessages.groupsOnly') }]} />
        </Form.Item>
        {audience === 'groups' && (
          <Form.Item name="groups" label={t('orgMessages.groups')} extra={t('orgMessages.groupsHelp')} rules={[{ required: true, message: t('orgMessages.groupsRequired') }]}>
            <GroupsSelect />
          </Form.Item>
        )}
        <Form.Item name="startAt" label={t('orgMessages.start')} rules={[{ required: true, message: t('orgMessages.dateRequired') }]}>
          <DatePicker showNow={false} showTime={{ format: 'HH:mm' }} format="YYYY-MM-DD HH:mm" />
        </Form.Item>
        <Form.Item
          name="endAt"
          label={t('orgMessages.end')}
          dependencies={['startAt']}
          rules={[
            { required: true, message: t('orgMessages.dateRequired') },
            { validator: (_, v: Dayjs | null) => (!v || v.isAfter(form.getFieldValue('startAt') as Dayjs) ? Promise.resolve() : Promise.reject(new Error(t('error.org_message_dates_invalid')))) },
          ]}
        >
          <DatePicker showNow={false} showTime={{ format: 'HH:mm' }} format="YYYY-MM-DD HH:mm" />
        </Form.Item>
        <Form.Item name="repeatDays" label={t('orgMessages.repeat')} extra={t('orgMessages.repeatHelp')}>
          <Select options={orgMessageRepeats.map((r) => ({ value: r, label: t(`orgMessages.repeats.${r}`) }))} />
        </Form.Item>
        <Form.Item name="urgent" valuePropName="checked" extra={t('orgMessages.urgentHelp')}>
          <Checkbox>{t('orgMessages.urgent')}</Checkbox>
        </Form.Item>
      </Form>
    </Drawer>
  );
}

/** Several groups, searched at BlueID while typing; the name goes along so the list reads without asking again. */
function GroupsSelect(props: { id?: string; value?: { value: string; label: string }[]; onChange?: (v: { value: string; label: string }[]) => void }) {
  const { t } = useTranslation();
  const [search, setSearch] = useState('');
  const found = useGroups('', search, null);
  const list = found.data?.groups.ok ? (found.data.groups.value ?? []) : [];
  return (
    <Select
      {...props}
      mode="multiple"
      labelInValue
      maxCount={20}
      showSearch={{ filterOption: false, onSearch: setSearch }}
      loading={found.isFetching}
      options={list.map((g) => ({ value: g.id, label: g.displayName }))}
      notFoundContent={pickerText(t, found, found.data?.groups.ok ?? true)}
    />
  );
}
