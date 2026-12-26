import { useState } from 'react';
import { Alert, App, Button, Drawer, Form, Input, Segmented, Select, Space, Table, Tag, Typography, Upload } from 'antd';
import { DownloadOutlined, PlusOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { readCsvText } from '../../lib/csvInput';
import { useSearchParams } from 'react-router-dom';
import { useNetworkLocations, type NetworkLocation, type NetworkLocationInput } from '../../api/network';
import type { Me } from '../../api/me';
import { Loaded } from '../../components/Loaded';
import { errorText } from '../../components/Gated';
import { NetworkOverview, OfficeDays } from './NetworkOverview';
import { NetworkTest } from './NetworkTest';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { mergeLocations, parseLocationsCsv } from '../../lib/locationsCsv';

const TEMPLATE = 'name,city,country,subnets,egress\r\nHead office,Hanoi,VN,10.1.0.0/16;10.2.0.0/16,203.0.113.0/24\r\n';

/**
 * Network connectivity › Locations (docs/11 M-292): the organization's offices and their address ranges, added one by one or from a CSV or
 * TSV file. The Overview tab and each office's pane show how its calls and meetings went (M-291, M-293).
 */
export function NetworkPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { get, save } = useNetworkLocations();
  const [params, setParams] = useSearchParams();
  const asked = params.get('tab');
  const tab = asked === 'test' || asked === 'locations' ? asked : 'overview';
  const [editing, setEditing] = useState<NetworkLocation | { egressRanges: string[] } | null>(null);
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
    void readCsvText(file).then((text) => {
      const parsed = parseLocationsCsv(text);
      setSkipped(parsed.skipped);
      if (parsed.rows.length === 0) {
        void message.error(t('network.import.empty'));
        return;
      }
      saveAll(mergeLocations(list, parsed.rows), t('network.import.done', { count: parsed.rows.length })).catch(() => undefined);
    }, fail);

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.health.network')}
      </Typography.Title>
      <Typography.Paragraph type="secondary">{t('network.intro')}</Typography.Paragraph>
      <Segmented
        className="ba-pivot"
        aria-label={t('nav.health.network')}
        value={tab}
        onChange={(v) => setParams(v === 'overview' ? {} : { tab: String(v) })}
        options={[
          { value: 'overview', label: t('network.overview') },
          { value: 'locations', label: t('network.locations') },
          { value: 'test', label: t('network.test.title') },
        ]}
      />
      {get.isError && tab !== 'test' && <Loaded query={get} />}
      {tab === 'test' && <NetworkTest />}
      {tab === 'overview' && !(get.isError && !get.data) && (
        <NetworkOverview
          me={me}
          offices={get.data?.locations}
          canEdit={canEdit}
          onOpen={(id) => setEditing(list.find((l) => l.id === id) ?? null)}
          onAdd={(network) => setEditing({ egressRanges: [network] })}
        />
      )}
      {tab === 'locations' && !(get.isError && !get.data) && (
        <>
      {canEdit && (
        <div className="ba-command-row">
        <Space wrap className="ba-toolbar ba-commands">
          <Button type="primary" icon={<PlusOutlined />} onClick={() => setEditing({ egressRanges: [] })}>
            {t('network.add')}
          </Button>
          <Upload
            accept=".csv,.tsv,text/csv,text/tab-separated-values"
            showUploadList={false}
            beforeUpload={(f) => {
              importFile(f);
              return false;
            }}
          >
            <Button icon={<UploadOutlined />}>{t('network.import.button')}</Button>
          </Upload>
          <Button icon={<DownloadOutlined />} href={`data:text/csv;charset=utf-8,${encodeURIComponent(TEMPLATE)}`} download="locations.csv">
            {t('network.import.template')}
          </Button>
        </Space>
        </div>
      )}
      {skipped.length > 0 && <Alert type="warning" showIcon className="ba-gap" title={t('network.import.skipped', { lines: skipped.join(', ') })} />}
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
              render: (v: string, r) => (
                <Button type="link" className="ba-link-cell" onClick={() => setEditing(r)}>
                  {v}
                </Button>
              ),
            },
            { title: t('network.col.city'), dataIndex: 'city' },
            { title: t('network.col.country'), dataIndex: 'country' },
            { title: t('network.col.subnets'), dataIndex: 'subnets', render: (v: string[]) => v.map((s) => <Tag key={s}>{s}</Tag>) },
            { title: t('network.col.egress'), dataIndex: 'egressRanges', render: (v: string[]) => v.map((s) => <Tag key={s}>{s}</Tag>) },
          ]}
        />
      </div>
        </>
      )}
      {editing && (
        <LocationDrawer
          me={me}
          offices={list}
          value={editing}
          canEdit={canEdit}
          busy={save.isPending}
          onClose={() => setEditing(null)}
          onSave={(v) =>
            saveAll(!('id' in editing) ? [...list, v] : list.some((l) => l.id === editing.id) ? list.map((l) => (l.id === editing.id ? { ...v, id: l.id } : l)) : [...list, v], t('network.saved')).then(() => setEditing(null))
          }
          onDelete={
            !('id' in editing) ? undefined : () => saveAll(list.filter((l) => l.id !== editing.id), t('network.deleted')).then(() => setEditing(null))
          }
        />
      )}
    </div>
  );
}

function LocationDrawer({
  me,
  offices,
  value: given,
  canEdit,
  busy,
  onClose,
  onSave,
  onDelete,
}: {
  me: Me;
  offices: NetworkLocation[];
  /** An office, or the ranges a new one starts with. */
  value: NetworkLocation | { egressRanges: string[] };
  canEdit: boolean;
  busy: boolean;
  onClose: () => void;
  onSave: (v: NetworkLocationInput) => Promise<void>;
  onDelete?: () => Promise<void>;
}) {
  const { t } = useTranslation();
  const { modal } = App.useApp();
  const [form] = Form.useForm<NetworkLocationInput>();
  const value = 'id' in given ? given : null;
  const guard = useDiscardGuard(onClose);
  return (
    <Drawer
      open
      size="large"
      title={value ? value.name : t('network.add')}
      onClose={guard.close}
      footer={
        canEdit && (
        <Space wrap>
          <Button type="primary" loading={busy} onClick={() => void form.validateFields().then((v) => onSave(v).catch(() => undefined))}>
            {t('network.save')}
          </Button>
          {onDelete && (
            <Button
              danger
              loading={busy}
              onClick={() =>
                void modal.confirm({
                  title: t('network.deleteTitle', { name: value?.name ?? '' }),
                  content: t('network.deleteBody'),
                  okText: t('network.delete'),
                  okButtonProps: { danger: true },
                  cancelText: t('home.cancel'),
                  onOk: () => onDelete().catch(() => undefined),
                })
              }
            >
              {t('network.delete')}
            </Button>
          )}
          <Button onClick={guard.close}>{t('home.cancel')}</Button>
        </Space>
        )
      }
    >
      {value && <OfficeDays me={me} id={value.id} offices={offices} />}
      <Form form={form} layout="vertical" disabled={!canEdit} onValuesChange={guard.changed} initialValues={value ?? { name: '', city: null, country: null, subnets: [], egressRanges: given.egressRanges }}>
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
