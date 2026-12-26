import { useState } from 'react';
import { App, Button, Collapse, Form, Input, Modal, Radio, Space, Tag, Timeline, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { nudgeReasons, useSupportActions, type NudgeStep, type SupportRequest } from '../../api/service';
import { errorText } from '../../components/Gated';
import { Fact, Facts } from '../../components/Facts';
import { formatDateTime } from '../../lib/format';

const color: Record<NudgeStep, string> = { Nudged: 'warning', Acknowledged: 'processing', Actioned: 'success' };

export function NudgeTag({ status }: { status: NudgeStep }) {
  const { t } = useTranslation();
  return <Tag color={color[status]}>{t(`nudge.status.${status}`)}</Tag>;
}

/** Nudge status, count, who and when, and the timeline (docs/11 M-188); the operator desk marks a nudge seen or done. */
export function NudgeDetails({ me, request, operator }: { me: Me; request: SupportRequest; operator: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const a = useSupportActions(operator);
  const n = request.nudge;
  if (!n) return null;
  const when = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  const answer = (nudge: NudgeStep) => void a.update.mutateAsync({ id: request.id, nudge }).catch((e: unknown) => message.error(errorText(t, e)));
  return (
    <>
      <Typography.Title level={3} className="ba-h3">
        {t('nudge.title')}
      </Typography.Title>
      <Facts>
        <Fact label={t('nudge.statusLabel')}>
          <NudgeTag status={n.status} />
        </Fact>
        <Fact label={t('nudge.count')}>{n.count}</Fact>
        <Fact label={t('nudge.lastBy')}>{n.lastByName ?? t('support.side.Customer')}</Fact>
        <Fact label={t('nudge.lastAt')}>{when(n.lastAt)}</Fact>
      </Facts>
      {operator && n.status !== 'Actioned' && (
        <Space wrap>
          {n.status === 'Nudged' && (
            <Button loading={a.update.isPending} onClick={() => answer('Acknowledged')}>
              {t('nudge.acknowledge')}
            </Button>
          )}
          <Button loading={a.update.isPending} onClick={() => answer('Actioned')}>
            {t('nudge.markDone')}
          </Button>
        </Space>
      )}
      <Collapse
        items={[
          {
            key: 'timeline',
            label: t('nudge.timeline'),
            children: (
              <Timeline
                items={n.timeline.map((e) => ({
                  children: (
                    <>
                      <Typography.Text strong>{t(`nudge.event.${e.step}`, { name: e.byName ?? t(`support.side.${e.step === 'Nudged' ? 'Customer' : 'Operator'}`) })}</Typography.Text>
                      <div>
                        <Typography.Text type="secondary">{when(e.at)}</Typography.Text>
                      </div>
                      {e.reason && <div>{t(`nudge.reason.${e.reason}`)}</div>}
                      {e.note && <div className="ba-pre">{e.note}</div>}
                    </>
                  ),
                }))}
              />
            ),
          },
        ]}
      />
    </>
  );
}

/** Asks support to move on: why, and a note (required for "Other"). */
export function NudgeButton({ id }: { id: string }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const a = useSupportActions(false);
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<{ reason: string; note?: string }>();
  const reason = Form.useWatch('reason', form);
  const submit = (v: { reason: string; note?: string }) =>
    a.nudge.mutateAsync({ id, ...v }).then(
      () => {
        setOpen(false);
        form.resetFields();
        void message.success(t('nudge.sent'));
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <>
      <Button onClick={() => setOpen(true)}>{t('nudge.action')}</Button>
      <Modal open={open} title={t('nudge.action')} okText={t('nudge.submit')} confirmLoading={a.nudge.isPending} onOk={() => form.submit()} onCancel={() => setOpen(false)} destroyOnHidden>
        <Typography.Paragraph type="secondary">{t('nudge.help')}</Typography.Paragraph>
        <Form form={form} layout="vertical" initialValues={{ reason: 'NoUpdate' }} onFinish={(v) => void submit(v)}>
          <Form.Item name="reason" label={t('nudge.reasonLabel')}>
            <Radio.Group orientation="vertical" options={nudgeReasons.map((r) => ({ value: r, label: t(`nudge.reason.${r}`) }))} />
          </Form.Item>
          <Form.Item name="note" label={t('nudge.note')} rules={[{ required: reason === 'Other', whitespace: true, message: t('users.required') }]}>
            <Input.TextArea rows={3} maxLength={1000} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  );
}
