import { Button, Space, Table, Tag } from 'antd';
import { useTranslation } from 'react-i18next';
import type { Me } from '../../api/me';
import type { SupportRequest } from '../../api/service';
import { formatDateTime } from '../../lib/format';
import { EscalationTag } from './Escalation';
import { NudgeTag } from './Nudge';
import { supportStatusColor } from './SupportThread';

/** Support requests as a table: the organization's (Support page) and every organization's (operator support desk). */
export function SupportTable({ me, rows, loading, onOpen, operator }: { me: Me; rows: SupportRequest[]; loading: boolean; onOpen: (r: SupportRequest) => void; operator?: boolean }) {
  const { t } = useTranslation();
  return (
    <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
    <Table<SupportRequest>
      rowKey="id"
      loading={loading}
      dataSource={rows}
      columns={[
        { title: t('support.col.number'), dataIndex: 'number' },
        {
          title: t('support.col.title'),
          dataIndex: 'title',
          render: (v: string, r) => (
            <Button type="link" className="ba-link-cell" onClick={() => onOpen(r)}>
              {v}
            </Button>
          ),
        },
        ...(operator ? [{ title: t('support.tenant'), key: 'tenant', render: (_: unknown, r: SupportRequest) => r.tenantName ?? r.tenantId }] : []),
        { title: t('support.severity'), dataIndex: 'severity' },
        {
          title: t('support.statusLabel'),
          dataIndex: 'status',
          render: (v: string, r) => (
            <Space wrap>
              <Tag color={supportStatusColor[v]}>{t(`support.status.${v}`)}</Tag>
              {r.overdue && <Tag color="error">{t('support.overdue')}</Tag>}
              {r.nudge && r.nudge.status !== 'Actioned' && <NudgeTag status={r.nudge.status} />}
              {r.escalation && <EscalationTag status={r.escalation.status} />}
            </Space>
          ),
        },
        { title: t('support.created'), dataIndex: 'createdAt', render: (v: string) => formatDateTime(v, me.locale, me.timeZone) },
      ]}
    />
    </div>
  );
}
