import { useMemo } from 'react';
import { App, Button, Form, Modal, Select, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useSavePrefs, type Me } from '../api/me';
import { normalizeLocale, supportedLocales } from '../i18n';
import { currentName, timeZoneOptions } from '../lib/timeZones';
import { errorText } from './Gated';

/** The admin's own language and time zone: every page and date of the admin center uses them. */
export function LanguageRegion({ me, onClose }: { me: Me; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const save = useSavePrefs();
  const [form] = Form.useForm<{ locale: string; timeZone: string }>();
  const zones = useMemo(() => timeZoneOptions(me.timeZone), [me.timeZone]);
  const here = currentName(Intl.DateTimeFormat().resolvedOptions().timeZone);
  const chosen = Form.useWatch('timeZone', form) ?? me.timeZone;
  return (
    <Modal
      open
      title={t('region.title')}
      okText={t('common.save')}
      cancelText={t('home.cancel')}
      confirmLoading={save.isPending}
      onCancel={onClose}
      onOk={() => form.submit()}
    >
      <Typography.Paragraph type="secondary">{t('region.help')}</Typography.Paragraph>
      <Form
        form={form}
        name="region"
        layout="vertical"
        initialValues={{ locale: normalizeLocale(me.locale), timeZone: me.timeZone }}
        onFinish={(v) =>
          void save.mutateAsync({ ...me.prefs, locale: v.locale, timeZone: v.timeZone }).then(
            () => {
              void message.success(t('common.saved'));
              onClose();
            },
            (e: unknown) => void message.error(errorText(t, e)),
          )
        }
      >
        <Form.Item name="locale" label={t('top.language')}>
          {/* Each language in its own words, so people find theirs whatever is on screen. */}
          <Select options={supportedLocales.map((l) => ({ value: l, label: t(`region.name.${l}`) }))} />
        </Form.Item>
        <Form.Item
          name="timeZone"
          label={t('region.timeZone')}
          extra={
            here !== chosen && (
              <Button type="link" size="small" className="ba-inline-link ba-wrap-link" onClick={() => form.setFieldValue('timeZone', here)}>
                {t('region.useThis', { zone: here.replace(/_/g, ' ') })}
              </Button>
            )
          }
        >
          <Select showSearch={{ optionFilterProp: 'label' }} options={zones} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
