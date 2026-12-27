import { useMemo, useState } from 'react';
import { AutoComplete, Button, DatePicker, Drawer, Form, Input, Select, Space, Table, Tag, Typography } from 'antd';
import { ExportButton } from '../../components/ExportButton';
import { Fact, Facts } from '../../components/Facts';
import dayjs, { type Dayjs } from 'dayjs';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import { auditQuery, useAuditSearch, type AuditEntry, type AuditFilter } from '../../api/insights';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { actionCode, actionName, actionOptions } from '../../lib/auditActions';
import { detailLabel, detailValue } from '../../lib/auditDetails';
import { formatDateTime } from '../../lib/format';
import { toWall, wallRange } from '../../lib/zonedPicker';

/** The longest search the server takes. */
const MAX_DAYS = 90;
const services = ['ADMIN', 'ID', 'MAIL', 'CHAT', 'DRIVE'];

interface FormValues {
  range: [Dayjs, Dayjs];
  actor?: string;
  action?: string;
  services?: string[];
  q?: string;
}

/** Unified audit log search (spec 6.9): BlueAdmin, BlueID and every product in one list, newest first. */
export function AuditPage({ me }: { me: Me }) {
  // The range typed so far is on the clock of one time zone: another one starts over.
  return <AuditSearch key={me.timeZone} me={me} />;
}

function AuditSearch({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const [form] = Form.useForm<FormValues>();
  const initial = (): AuditFilter => ({ from: dayjs().subtract(7, 'day').toISOString(), to: dayjs().toISOString(), actor: '', action: '', services: [], q: '' });
  const [filter, setFilter] = useState<AuditFilter>(initial);
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const [open, setOpen] = useState<AuditEntry | null>(null);
  const search = useAuditSearch(filter, cursors[cursors.length - 1]);
  const [onOption, setOnOption] = useState(false);
  const actions = useMemo(() => actionOptions(t, i18n.language), [t, i18n.language]);
  const name = (s: string) => t(`systems.${s}`, { defaultValue: s });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.reports.audit')}
      </Typography.Title>
      <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands">
          <ExportButton href={`/api/audit/search/export.csv?${auditQuery(filter)}`}>
            {t('reports.exportCsv')}
          </ExportButton>
        </Space>
      </div>
      <Form<FormValues>
        form={form}
        layout="inline"
        className="ba-toolbar"
        initialValues={{ range: [toWall(filter.from, me.timeZone), toWall(filter.to, me.timeZone)] }}
        onFinish={(v) => {
          setCursors([null]);
          setFilter({ ...wallRange(v.range[0], v.range[1], me.timeZone, MAX_DAYS), actor: v.actor ?? '', action: actionCode(v.action), services: v.services ?? [], q: v.q?.trim() ?? '' });
        }}
      >
        <Form.Item name="range" label={t('audit.range')} rules={[{ required: true, message: t('users.required') }]}>
          <DatePicker.RangePicker showTime={{ format: 'HH:mm' }} format="YYYY-MM-DD HH:mm" disabledDate={(d) => d.isAfter(toWall(new Date(), me.timeZone), 'day')} />
        </Form.Item>
        <Form.Item name="actor" label={t('audit.actor')} tooltip={t('audit.actorHelp')}>
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item name="action" label={t('audit.action')} tooltip={t('audit.actionHelp')}>
          <AutoComplete
            allowClear
            className="ba-domain-select"
            popupMatchSelectWidth={320}
            // Enter searches for what was typed, not for the first name in the list.
            defaultActiveFirstOption={false}
            options={actions}
            onActive={(v: unknown) => setOnOption(v !== null)}
            showSearch={{ filterOption: (typed, o) => !!o && [o.value, o.code].some((s) => s.toLowerCase().includes(typed.trim().toLowerCase())) }}
          >
            {/* Without an option chosen by the arrow keys the list points at one that is not there. */}
            <Input maxLength={200} {...(onOption ? {} : { 'aria-activedescendant': undefined })} />
          </AutoComplete>
        </Form.Item>
        <Form.Item name="services" label={t('audit.services')}>
          <Select mode="multiple" allowClear className="ba-domain-select" options={services.map((s) => ({ value: s, label: name(s) }))} />
        </Form.Item>
        <Form.Item name="q" label={t('audit.text')}>
          <Input maxLength={200} />
        </Form.Item>
        <Button type="primary" htmlType="submit">
          {t('audit.search')}
        </Button>
      </Form>
      <Typography.Paragraph type="secondary">{t('audit.rangeHelp')}</Typography.Paragraph>
      <Space orientation="vertical" className="ba-full">
        {(search.data?.sources ?? [])
          .filter((s) => !s.source.ok)
          .map((s) => (
            <SourceState key={s.service} result={s.source} systemName={s.name} onRetry={() => void search.refetch()} />
          ))}
      </Space>
      <Loaded query={search}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<AuditEntry>
        rowKey="id"
        size="small"
        loading={search.isFetching}
        dataSource={search.data?.items ?? []}
        pagination={false}
        columns={[
          { title: t('audit.col.at'), dataIndex: 'occurredAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
          { title: t('audit.col.service'), dataIndex: 'service', render: (v: string) => name(v) },
          { title: t('audit.col.actor'), key: 'actor', render: (_, r) => r.actorName ?? r.actorId ?? t(`audit.actorType.${r.actorType}`, { defaultValue: r.actorType }) },
          {
            title: t('audit.col.action'),
            key: 'action',
            render: (_, r) => (
              <Button type="link" className="ba-link-cell" onClick={() => setOpen(r)}>
                {actionName(t, r)}
              </Button>
            ),
          },
          { title: t('audit.col.target'), key: 'target', render: (_, r) => r.targetName ?? r.targetId ?? '' },
          { title: t('audit.col.result'), dataIndex: 'result', render: (v: string) => <Tag color={v === 'SUCCESS' ? 'success' : 'error'}>{t(`audit.result.${v}`, { defaultValue: v })}</Tag> },
        ]}
      />
      </div>
      </Loaded>
      <Space className="ba-toolbar">
        <Button disabled={cursors.length <= 1} onClick={() => setCursors(cursors.slice(0, -1))}>
          {t('common.previous')}
        </Button>
        <Button disabled={!search.data?.nextCursor} onClick={() => setCursors([...cursors, search.data!.nextCursor])}>
          {t('common.next')}
        </Button>
      </Space>
      <Drawer open={!!open} size={560} title={open && actionName(t, open)} onClose={() => setOpen(null)}>
        {open && (
          <Facts>
            <Fact label={t('audit.col.at')}>{formatDateTime(open.occurredAt, me.locale, me.timeZone)}</Fact>
            <Fact label={t('audit.col.service')}>{name(open.service)}</Fact>
            <Fact label={t('audit.col.actor')}>{`${open.actorName ?? ''} ${open.actorId ? `(${open.actorId})` : ''}`}</Fact>
            <Fact label={t('audit.action')}>{open.action}</Fact>
            <Fact label={t('audit.col.target')}>{`${open.targetType ?? ''} ${open.targetName ?? ''} ${open.targetId ? `(${open.targetId})` : ''}`}</Fact>
            <Fact label={t('audit.col.result')}>{t(`audit.result.${open.result}`, { defaultValue: open.result })}</Fact>
            <Fact label={t('audit.ip')}>{open.ip ?? ''}</Fact>
            {Object.entries(open.details).map(([k, v]) => (
              <Fact key={k} label={detailLabel(t, k)}>
                {detailValue(t, k, v)}
              </Fact>
            ))}
          </Facts>
        )}
      </Drawer>
    </div>
  );
}
