import { Button, Modal, Progress, Table, Tag } from 'antd';
import { useTranslation } from 'react-i18next';
import { useOperation, type OperationItem } from '../../api/users';

/** Progress and per-item result of a background operation (bulk action, CSV import). */
export function OperationProgress({ id, onClose, itemLabel, itemReason }: { id: string; onClose: () => void; itemLabel?: (item: OperationItem) => string; itemReason?: (item: OperationItem) => string }) {
  const { t } = useTranslation();
  const op = useOperation(id);
  const o = op.data;
  const running = !o || ['Queued', 'Running'].includes(o.state);
  return (
    <Modal
      open
      width={720}
      title={o ? t(`operation.kind.${o.kind}`, { defaultValue: o.kind }) : t('app.loading')}
      onCancel={onClose}
      footer={[
        <Button key="csv" href={`/api/operations/${id}/results.csv`} disabled={running}>
          {t('operation.download')}
        </Button>,
        <Button key="close" type="primary" onClick={onClose}>
          {t('common.close')}
        </Button>,
      ]}
    >
      {o && (
        <>
          <Progress aria-label={t('operation.progress')} percent={o.total === 0 ? 100 : Math.round((o.done / o.total) * 100)} status={o.failed > 0 ? 'exception' : running ? 'active' : 'success'} />
          <p role="status" aria-live="polite">
            {t(`operation.state.${o.state}`)} — {t('operation.counts', { done: o.done, total: o.total, failed: o.failed })}
          </p>
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table<OperationItem>
            size="small"
            rowKey="key"
            pagination={{ pageSize: 10 }}
            dataSource={o.items}
            columns={[
              { title: t('operation.item'), render: (_, r) => itemLabel?.(r) ?? r.label ?? r.key },
              {
                title: t('operation.result'),
                dataIndex: 'state',
                render: (v: string) => <Tag color={v === 'Succeeded' ? 'success' : v === 'Failed' ? 'error' : 'default'}>{t(`operation.itemState.${v}`)}</Tag>,
              },
              {
                title: t('operation.reason'),
                render: (_, r) => (r.request ? t('state.AwaitingBlueId', { request: r.request }) : itemReason ? itemReason(r) : r.code ? t(`error.${r.code}`, { defaultValue: r.code }) : ''),
              },
            ]}
          />
          </div>
        </>
      )}
    </Modal>
  );
}
