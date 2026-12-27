import { useState } from 'react';
import { App, Button, Collapse, Form, Input, Modal, Select, Tag, Timeline, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { escalationSteps, useSupportActions, type EscalationStep, type SupportRequest } from '../../api/service';
import { errorText } from '../../components/Gated';
import { Fact, Facts } from '../../components/Facts';
import { formatDateTime } from '../../lib/format';

const color: Record<EscalationStep, string> = { Escalated: 'warning', InProgress: 'processing', FixPlanned: 'processing', Completed: 'success' };

export function EscalationTag({ status }: { status: EscalationStep }) {
  const { t } = useTranslation();
  return <Tag color={color[status]}>{t(`escalation.status.${status}`)}</Tag>;
}

/** What engineering does with a request (docs/11 M-188): the organization reads it, the operator desk moves it on. */
export function EscalationDetails({ me, request, operator }: { me: Me; request: SupportRequest; operator: boolean }) {
  const { t } = useTranslation();
  const [editing, setEditing] = useState(false);
  const e = request.escalation;
  const open = !!e && e.status !== 'Completed';
  const canEdit = operator && (open || !['Resolved', 'Closed'].includes(request.status));
  if (!e && !canEdit) return null;
  const when = (v: string) => formatDateTime(v, me.locale, me.timeZone);
  return (
    <>
      <Typography.Title level={3} className="ba-h3">
        {t('escalation.title')}
      </Typography.Title>
      {e && (
        <Facts>
          <Fact label={t('escalation.statusLabel')}>
            <EscalationTag status={e.status} />
          </Fact>
          <Fact label={t('escalation.reference')}>{e.reference ?? t('common.none')}</Fact>
          <Fact label={t('escalation.since')}>{when(e.escalatedAt)}</Fact>
          <Fact label={t('escalation.last')}>{when(e.lastAt)}</Fact>
        </Facts>
      )}
      {canEdit && (
        <div>
          <Button onClick={() => setEditing(true)}>{t(open ? 'escalation.update' : 'escalation.action')}</Button>
        </div>
      )}
      {e && (
        <Collapse
          items={[
            {
              key: 'timeline',
              label: t('escalation.timeline'),
              children: (
                <Timeline
                  items={e.timeline.map((s) => ({
                    children: (
                      <>
                        <Typography.Text strong>{t(`escalation.status.${s.step}`)}</Typography.Text>
                        <div>
                          <Typography.Text type="secondary">{`${s.byName ?? t('support.side.Operator')} · ${when(s.at)}`}</Typography.Text>
                        </div>
                        {s.note && <div className="ba-pre">{s.note}</div>}
                      </>
                    ),
                  }))}
                />
              ),
            },
          ]}
        />
      )}
      {editing && <EscalationForm request={request} open={open} onClose={() => setEditing(false)} />}
    </>
  );
}

function EscalationForm({ request, open, onClose }: { request: SupportRequest; open: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const a = useSupportActions(true);
  const [form] = Form.useForm<{ step: string; reference?: string; note?: string }>();
  const steps = open ? escalationSteps.filter((s) => s !== 'Escalated' && s !== request.escalation?.status) : ['Escalated'];
  const save = (v: { step: string; reference?: string; note?: string }) =>
    a.update.mutateAsync({ id: request.id, escalation: v }).then(onClose, (e: unknown) => void message.error(errorText(t, e)));
  return (
    <Modal open title={t(open ? 'escalation.update' : 'escalation.action')} okText={t('escalation.save')} cancelText={t('home.cancel')} confirmLoading={a.update.isPending} onOk={() => form.submit()} onCancel={onClose}>
      <Form form={form} layout="vertical" initialValues={{ step: steps[0], reference: open ? (request.escalation?.reference ?? undefined) : undefined }} onFinish={(v) => void save(v)}>
        <Form.Item name="step" label={t('escalation.step')}>
          <Select options={steps.map((s) => ({ value: s, label: t(`escalation.status.${s}`) }))} />
        </Form.Item>
        <Form.Item name="reference" label={t('escalation.reference')}>
          <Input maxLength={100} autoComplete="off" />
        </Form.Item>
        <Form.Item name="note" label={t('escalation.note')} extra={t('escalation.noteHelp')}>
          <Input.TextArea rows={3} maxLength={1000} />
        </Form.Item>
      </Form>
    </Modal>
  );
}
