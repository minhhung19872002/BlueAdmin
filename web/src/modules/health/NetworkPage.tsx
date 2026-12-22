import { useState } from 'react';
import { Alert, App, Button, Drawer, Form, Input, Select, Space, Table, Tag, Typography } from 'antd';
import { DownloadOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useNetworkLocations, type NetworkLocation, type NetworkLocationInput } from '../../api/network';
import { ErrorView } from '../../components/Pages';
import { errorText } from '../../components/Gated';
import { NetworkTest } from './NetworkTest';
import { mergeLocations, parseLocationsCsv } from '../../lib/locationsCsv';

const TEMPLATE = 'name,city,country,subnets,egress\r\nHead office,Hanoi,VN,10.1.0.0/16;10.2.0.0/16,203.0.113.0/24\r\n';

/**
 * Network connectivity › Locations (docs/11 M-292): the organization's offices and their address ranges, added one by one or from a CSV or
 * TSV file. Connection quality per office shows when the products report it by address range (docs/yeu-cau, BlueChat).
 */
export function NetworkPage() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { get, save } = useNetworkLocations();
  const [editing, setEditing] = useState<NetworkLocation | 'new' | null>(null);
  const [skipped, setSkipped] = useState<number[]>([]);
  const list = get.data?.locations ?? [];
  const canEdit = get.data?.canEdit ?? false;
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const saveAll = (next: NetworkLocationInput[], done: string) =>
    save.mutateAsync(next).then(() => void message.success(done), (e: unknown) => {
      fail(e);
      throw e;
    });

  const importFile = (file: File) =>
    void file.text().then((text) => {
      const parsed = parseLocationsCsv(text);
      setSkipped(parsed.skipped);
      if (parsed.rows.length === 0) {
        void message.error(t('network.import.empty'));
        return;
      }
      saveAll(mergeLocations(list, parsed.rows), t('network.import.done', { count: parsed.rows.length })).catch(() => undefined);
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.network')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('network.intro')}</Typography.Paragraph>
      <NetworkTest />
      <Alert type="info" showIcon className="ba-gap" title={t('network.qualityPending')} />
      <Typography.Title level={2} className="ba-h3">
        {t('network.locations')}
      </Typography.Title>
      {canEdit && (
        <Space wrap className="ba-toolbar ba-commands">
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing('new')}>
            {t('network.add')}
          </Button>
          <label className="ba-vertical">
            <Typography.Text strong>{t('network.import.button')}</Typography.Text>
            <input
              type="file"
              accept=".csv,.tsv,text/csv,text/tab-separated-values"
              onChange={(e) => {
                const f = e.target.files?.[0];
                e.target.value = '';
                if (f) importFile(f);
              }}
            />
          </label>
          <Button icon={<DownloadOutlined />} href={`data:text/csv;charset=utf-8,${encodeURIComponent(TEMPLATE)}`} download="locations.csv">
            {t('network.import.template')}
          </Button>
        </Space>
      )}
      {skipped.length > 0 && <Alert type="warning" showIcon className="ba-gap" title={t('network.import.skipped', { lines: skipped.join(', ') })} />}
      {get.isError && <ErrorView error={get.error} onRetry={() => void get.refetch()} />}
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('network.locations')}>
        <Table<NetworkLocation>
          rowKey="id"
          loading={get.isFetching || save.isPending}
          dataSource={list}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          locale={{ emptyText: t('network.none') }}
          columns={[
            {
              title: t('network.col.name'),
              dataIndex: 'name',
              render: (v: string, r) =>
                canEdit ? (
                  <Button type="link" className="ba-link-cell" onClick={() => setEditing(r)}>
                    {v}
                  </Button>
                ) : (
                  v
                ),
            },
            { title: t('network.col.city'), dataIndex: 'city' },
            { title: t('network.col.country'), dataIndex: 'country' },
            { title: t('network.col.subnets'), dataIndex: 'subnets', render: (v: string[]) => v.map((s) => <Tag key={s}>{s}</Tag>) },
            { title: t('network.col.egress'), dataIndex: 'egressRanges', render: (v: string[]) => v.map((s) => <Tag key={s}>{s}</Tag>) },
          ]}
        />
      </div>
      {editing && (
        <LocationDrawer
          value={editing === 'new' ? null : editing}
          busy={save.isPending}
          onClose={() => setEditing(null)}
          onSave={(v) =>
            saveAll(editing === 'new' ? [...list, v] : list.map((l) => (l.id === editing.id ? { ...v, id: l.id } : l)), t('network.saved')).then(() => setEditing(null))
          }
          onDelete={
            editing === 'new' ? undefined : () => saveAll(list.filter((l) => l.id !== editing.id), t('network.deleted')).then(() => setEditing(null))
          }
        />
      )}
    </div>
  );
}

function LocationDrawer({
  value,
  busy,
  onClose,
  onSave,
  onDelete,
}: {
  value: NetworkLocation | null;
  busy: boolean;
  onClose: () => void;
  onSave: (v: NetworkLocationInput) => Promise<void>;
  onDelete?: () => Promise<void>;
}) {
  const { t } = useTranslation();
  const [form] = Form.useForm<NetworkLocationInput>();
  return (
    <Drawer
      open
      size="large"
      title={value ? value.name : t('network.add')}
      onClose={onClose}
      footer={
        <Space wrap>
          <Button type="primary" loading={busy} onClick={() => void form.validateFields().then((v) => onSave(v).catch(() => undefined))}>
            {t('network.save')}
          </Button>
          {onDelete && (
            <Button danger loading={busy} onClick={() => void onDelete().catch(() => undefined)}>
              {t('network.delete')}
            </Button>
          )}
          <Button onClick={onClose}>{t('home.cancel')}</Button>
        </Space>
      }
    >
      <Form form={form} layout="vertical" initialValues={value ?? { name: '', city: null, country: null, subnets: [], egressRanges: [] }}>
        <Form.Item name="name" label={t('network.col.name')} rules={[{ required: true, whitespace: true, message: t('network.nameRequired') }, { max: 100 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="city" label={t('network.col.city')} rules={[{ max: 100 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="country" label={t('network.col.country')} rules={[{ max: 100 }]}>
          <Input />
        </Form.Item>
        <Form.Item name="subnets" label={t('network.col.subnets')} extra={t('network.subnetsHelp')}>
          <Select mode="tags" tokenSeparators={[',', ';', ' ']} open={false} suffixIcon={null} aria-label={t('network.col.subnets')} />
        </Form.Item>
        <Form.Item name="egressRanges" label={t('network.col.egress')} extra={t('network.egressHelp')}>
          <Select mode="tags" tokenSeparators={[',', ';', ' ']} open={false} suffixIcon={null} aria-label={t('network.col.egress')} />
        </Form.Item>
      </Form>
    </Drawer>
  );
}
