import { useState } from 'react';
import { Alert, App, Button, Checkbox, Form, Input, Modal } from 'antd';
import { useTranslation } from 'react-i18next';
import { useLicenseRequestProcess, type LicenseRequestProcess } from '../../api/billing';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { errorText } from '../../components/Gated';

/** "Connect your request process" (docs/11 M-170): people see the organization's message instead of asking here. Nothing on an older BlueID. */
export function OwnRequestProcess() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const process = useLicenseRequestProcess();
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<LicenseRequestProcess>();
  const own = Form.useWatch('ownProcess', form);
  const d = process.get.data;
  if (process.get.isError && !d) return <Loaded query={process.get} />;
  if (d && !d.process.ok && d.process.state !== 'AwaitingBlueId') return <SourceState result={d.process} systemName={t('systems.ID')} onRetry={() => void process.get.refetch()} />;
  if (!d?.process.ok || !d.process.value) return null;
  const value = d.process.value;
  const save = (v: LicenseRequestProcess) =>
    process.save.mutateAsync({ ownProcess: !!v.ownProcess, message: v.message ?? null, url: v.url ?? null }).then(
      () => {
        void message.success(t('common.saved'));
        setOpen(false);
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <>
      {value.ownProcess && <Alert className="ba-gap" type="info" showIcon title={t('billing.ownProcess.on')} description={value.message} />}
      {d.canEdit && (
        <Button className="ba-gap" onClick={() => setOpen(true)}>
          {t(value.ownProcess ? 'billing.ownProcess.change' : 'billing.ownProcess.connect')}
        </Button>
      )}
      <Modal
        open={open}
        title={t('billing.ownProcess.title')}
        okText={t('common.save')}
        cancelText={t('home.cancel')}
        confirmLoading={process.save.isPending}
        onOk={() => form.submit()}
        onCancel={() => setOpen(false)}
        destroyOnHidden
      >
        <Form form={form} layout="vertical" preserve={false} initialValues={{ ownProcess: value.ownProcess, message: value.message ?? '', url: value.url ?? '' }} onFinish={(v) => void save(v)}>
          <Form.Item name="ownProcess" valuePropName="checked" extra={t('billing.ownProcess.help')}>
            <Checkbox>{t('billing.ownProcess.use')}</Checkbox>
          </Form.Item>
          <Form.Item name="message" label={t('billing.ownProcess.message')} dependencies={['ownProcess']} rules={[{ required: !!own, whitespace: true, message: t('error.license_request_policy_message_invalid') }]}>
            <Input.TextArea rows={4} maxLength={1000} />
          </Form.Item>
          <Form.Item name="url" label={t('billing.ownProcess.url')} rules={[{ pattern: /^\s*(https:\/\/\S+)?\s*$/i, message: t('error.license_request_policy_url_invalid') }]}>
            <Input maxLength={2048} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  );
}
