import { useState } from 'react';
import { App, Button, Descriptions, Drawer, Input, Select, Space, Spin, Tag, Typography, Upload } from 'antd';
import { UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { supportBase, useSupportActions, useSupportRequest } from '../../api/service';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { formatBytes, formatDateTime } from '../../lib/format';

export const supportStatusColor: Record<string, string> = { New: 'processing', InProgress: 'processing', WaitingCustomer: 'warning', Resolved: 'success', Closed: 'default' };
const statuses = ['New', 'InProgress', 'WaitingCustomer', 'Resolved', 'Closed'];

/** One support request with its thread (spec 6.10); the operator desk (spec 7) adds assignment, status, severity and a BlueID support session. */
export function SupportThread({ me, id, operator, onClose }: { me: Me; id: string; operator: boolean; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const request = useSupportRequest(operator, id);
  const a = useSupportActions(operator);
  const [body, setBody] = useState('');
  const [sessionUser, setSessionUser] = useState('');
  const [sessionReason, setSessionReason] = useState('');
  const r = request.data;
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const closed = r?.status === 'Closed';

  const send = () =>
    a.reply.mutateAsync({ id, body }).then(
      () => setBody(''),
      fail,
    );

  return (
    <Drawer open size={760} onClose={onClose} title={r ? `${r.number} · ${r.title}` : t('app.loading')}>
      {request.isPending && <Spin />}
      {request.isError && <ErrorView error={request.error} />}
      {r && (
        <Space orientation="vertical" className="ba-full" size="middle">
          <Space wrap>
            <Tag color={supportStatusColor[r.status]}>{t(`support.status.${r.status}`)}</Tag>
            <Tag>{t('support.severityLabel', { severity: r.severity })}</Tag>
            <Tag>{t(`support.kind.${r.kind}`)}</Tag>
            {r.overdue && <Tag color="error">{t('support.overdue')}</Tag>}
          </Space>
          <Descriptions size="small" column={1}>
            {operator && <Descriptions.Item label={t('support.tenant')}>{r.tenantName ?? r.tenantId}</Descriptions.Item>}
            <Descriptions.Item label={t('support.service')}>{t(`systems.${r.service}`, { defaultValue: r.service })}</Descriptions.Item>
            <Descriptions.Item label={t('support.contact')}>{`${r.contact.name} <${r.contact.email}>${r.contact.phone ? ` · ${r.contact.phone}` : ''}`}</Descriptions.Item>
            <Descriptions.Item label={t('support.created')}>{formatDateTime(r.createdAt, me.locale, me.timeZone)}</Descriptions.Item>
            {r.responseDueAt && <Descriptions.Item label={t('support.responseDue')}>{formatDateTime(r.responseDueAt, me.locale, me.timeZone)}</Descriptions.Item>}
            {r.assignedToName && <Descriptions.Item label={t('support.assignedTo')}>{r.assignedToName}</Descriptions.Item>}
            {r.sku && <Descriptions.Item label={t('billing.col.sku')}>{`${r.sku} × ${r.seats ?? ''}`}</Descriptions.Item>}
          </Descriptions>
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
          <Typography.Title level={3} className="ba-h3">
            {t('support.attachments')}
          </Typography.Title>
          <Space orientation="vertical">
            {r.attachments.map((f) => (
              <Typography.Link key={f.id} href={`${supportBase(operator)}/${encodeURIComponent(id)}/attachments/${f.id}`}>
                {`${f.fileName} (${formatBytes(f.size, me.locale)})`}
              </Typography.Link>
            ))}
            {!closed && (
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
          {!closed && (
            <Space orientation="vertical" className="ba-full">
              <Input.TextArea rows={4} maxLength={10000} value={body} onChange={(e) => setBody(e.target.value)} aria-label={t('support.reply')} placeholder={t('support.reply')} />
              <Space>
                <Button type="primary" disabled={!body.trim()} loading={a.reply.isPending} onClick={() => void send()}>
                  {t('support.send')}
                </Button>
                {!operator && (
                  <Button onClick={() => void a.close.mutateAsync(id).catch(fail)} loading={a.close.isPending}>
                    {t('support.close')}
                  </Button>
                )}
              </Space>
            </Space>
          )}
          {operator && (
            <>
              <Typography.Title level={3} className="ba-h3">
                {t('support.session')}
              </Typography.Title>
              <Typography.Text type="secondary">{t('support.sessionHelp')}</Typography.Text>
              <Space wrap>
                <Input aria-label={t('support.sessionUser')} placeholder={t('support.sessionUser')} value={sessionUser} onChange={(e) => setSessionUser(e.target.value)} />
                <Input aria-label={t('support.sessionReason')} placeholder={t('support.sessionReason')} value={sessionReason} onChange={(e) => setSessionReason(e.target.value)} />
                <Button
                  disabled={!sessionUser || !sessionReason}
                  loading={a.session.isPending}
                  onClick={() =>
                    void a.session.mutateAsync({ id, userId: sessionUser, reason: sessionReason, minutes: 60 }).then(() => message.success(t('support.sessionOpened')), fail)
                  }
                >
                  {t('support.openSession')}
                </Button>
              </Space>
            </>
          )}
        </Space>
      )}
    </Drawer>
  );
}
