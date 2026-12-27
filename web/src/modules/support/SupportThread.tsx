import { useRef, useState } from 'react';
import { App, Button, Drawer, Input, Select, Space, Spin, Tag, Typography, Upload } from 'antd';
import { UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { can, type Me } from '../../api/me';
import { supportBase, useSupportActions, useSupportRequest } from '../../api/service';
import { ExportLink } from '../../components/ExportButton';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { Fact, Facts } from '../../components/Facts';
import { formatBytes, formatDateTime } from '../../lib/format';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { EscalationDetails } from './Escalation';
import { NudgeButton, NudgeDetails } from './Nudge';
import { SupportSession } from './SupportSession';

export const supportStatusColor: Record<string, string> = { New: 'processing', InProgress: 'processing', WaitingCustomer: 'warning', Resolved: 'success', Closed: 'default' };
const statuses = ['New', 'InProgress', 'WaitingCustomer', 'Resolved', 'Closed'];

/** One support request with its thread (spec 6.10); the operator desk (spec 7) adds assignment, status, severity and a BlueID support session. */
export function SupportThread({ me, id, operator, onClose }: { me: Me; id: string; operator: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const request = useSupportRequest(operator, id);
  const a = useSupportActions(operator);
  const [body, setBody] = useState('');
  const guard = useDiscardGuard(onClose);
  const typed = useRef({ reply: false, session: false });
  const mark = (part: 'reply' | 'session', on: boolean) => {
    typed.current[part] = on;
    if (typed.current.reply || typed.current.session) guard.changed();
    else guard.clean();
  };
  const write = (v: string) => {
    setBody(v);
    mark('reply', !!v.trim());
  };
  const r = request.data;
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const closed = r?.status === 'Closed';
  // Reading requests (global reader) does not include answering, attaching or closing them.
  const canWrite = !closed && (operator || can(me, 'SupportWrite'));

  const send = () =>
    a.reply.mutateAsync({ id, body }).then(
      () => write(''),
      fail,
    );

  return (
    <Drawer open size={760} onClose={canWrite || operator ? guard.close : onClose} title={r ? `${r.number} · ${r.title}` : t(request.isError ? 'error.title' : 'app.loading')}>
      {request.isPending && <Spin />}
      {request.isError && <ErrorView error={request.error} onRetry={() => void request.refetch()} />}
      {r && (
        <Space orientation="vertical" className="ba-full" size="middle">
          <Space wrap>
            <Tag color={supportStatusColor[r.status]}>{t(`support.status.${r.status}`)}</Tag>
            <Tag>{t('support.severityLabel', { severity: r.severity })}</Tag>
            <Tag>{t(`support.kind.${r.kind}`)}</Tag>
            {r.overdue && <Tag color="error">{t('support.overdue')}</Tag>}
          </Space>
          <Facts>
            {operator && <Fact label={t('support.tenant')}>{r.tenantName ?? r.tenantId}</Fact>}
            <Fact label={t('support.service')}>{t(`systems.${r.service}`, { defaultValue: r.service })}</Fact>
            <Fact label={t('support.contact')}>{`${r.contact.name} <${r.contact.email}>${r.contact.phone ? ` · ${r.contact.phone}` : ''}`}</Fact>
            <Fact label={t('support.created')}>{formatDateTime(r.createdAt, me.locale, me.timeZone)}</Fact>
            {r.responseDueAt && <Fact label={t('support.responseDue')}>{formatDateTime(r.responseDueAt, me.locale, me.timeZone)}</Fact>}
            {r.assignedToName && <Fact label={t('support.assignedTo')}>{r.assignedToName}</Fact>}
            {r.sku && <Fact label={t('billing.col.sku')}>{`${r.sku} × ${r.seats ?? ''}`}</Fact>}
          </Facts>
          <Typography.Paragraph className="ba-pre">{r.description}</Typography.Paragraph>
          {operator && (
            <Space wrap>
              <Button onClick={() => void a.update.mutateAsync({ id, assignToMe: true }).catch(fail)}>{t('support.assignToMe')}</Button>
              <Select aria-label={t('support.statusLabel')} className="ba-domain-select" value={r.status} onChange={(v: string) => void a.update.mutateAsync({ id, status: v }).catch(fail)}
                options={statuses.map((s) => ({ value: s, label: t(`support.status.${s}`) }))} />
              <Select aria-label={t('support.severity')} className="ba-domain-select" value={r.severity} onChange={(v: string) => void a.update.mutateAsync({ id, severity: v }).catch(fail)}
                options={['A', 'B', 'C'].map((s) => ({ value: s, label: t(`support.severities.${s}`) }))} />
            </Space>
          )}
          <EscalationDetails me={me} request={r} operator={operator} />
          <NudgeDetails me={me} request={r} operator={operator} />
          <Typography.Title level={3} className="ba-h3">
            {t('support.attachments')}
          </Typography.Title>
          <Space orientation="vertical">
            {r.attachments.map((f) => (
              <ExportLink key={f.id} href={`${supportBase(operator)}/${encodeURIComponent(id)}/attachments/${f.id}`}>
                {`${f.fileName} (${formatBytes(f.size, me.locale)})`}
              </ExportLink>
            ))}
            {canWrite && (
              <Upload
                showUploadList={false}
                customRequest={({ file, onSuccess, onError }) => {
                  a.attach.mutateAsync({ id, file: file as File }).then(
                    () => onSuccess?.(null),
                    (e: unknown) => {
                      fail(e);
                      onError?.(e as Error);
                    },
                  );
                }}
              >
                <Button icon={<UploadOutlined />} loading={a.attach.isPending}>
                  {t('support.attach')}
                </Button>
              </Upload>
            )}
          </Space>
          <Typography.Title level={3} className="ba-h3">
            {t('support.thread')}
          </Typography.Title>
          {(r.messages ?? []).map((m) => (
            <div key={m.id} className={m.authorSide === 'Operator' ? 'ba-message ba-message-operator' : 'ba-message'}>
              <Typography.Text strong>
                {m.authorName ?? t(`support.side.${m.authorSide}`)} · {formatDateTime(m.createdAt, me.locale, me.timeZone)}
              </Typography.Text>
              <Typography.Paragraph className="ba-pre">{m.body}</Typography.Paragraph>
            </div>
          ))}
          {canWrite && (
            <Space orientation="vertical" className="ba-full">
              <Input.TextArea rows={4} maxLength={10000} value={body} onChange={(e) => write(e.target.value)} aria-label={t('support.reply')} placeholder={t('support.reply')} />
              <Space wrap>
                <Button type="primary" disabled={!body.trim()} loading={a.reply.isPending} onClick={() => void send()}>
                  {t('support.send')}
                </Button>
                {!operator && r.status !== 'Resolved' && <NudgeButton id={id} attached={r.attachments.length} />}
                {!operator && (
                  <Button
                    loading={a.close.isPending}
                    onClick={() =>
                      void modal.confirm({
                        title: t('support.closeTitle', { number: r.number }),
                        content: t('support.closeBody'),
                        okText: t('support.close'),
                        cancelText: t('home.cancel'),
                        onOk: () => a.close.mutateAsync(id).then(() => undefined, fail),
                      })
                    }
                  >
                    {t('support.close')}
                  </Button>
                )}
              </Space>
            </Space>
          )}
          {operator && <SupportSession me={me} id={id} onTyped={(on) => mark('session', on)} />}
        </Space>
      )}
    </Drawer>
  );
}
