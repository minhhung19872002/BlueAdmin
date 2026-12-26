import { useState } from 'react';
import { Alert, Button, Drawer, Input, Select, Space, Steps, Table, Typography, Upload } from 'antd';
import { PlusOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { readCommaCsv } from '../../lib/csvInput';
import { useDiscardGuard } from '../../lib/useDiscardGuard';
import { useLicenseOptions, useUserMutations, type ImportIssue, type ImportRow } from '../../api/users';
import { ExportButton } from '../../components/ExportButton';
import { errorText } from '../../components/Gated';
import { pickerText } from '../../components/Loaded';
import { OperationProgress } from './OperationProgress';

const editable = ['userPrincipalName', 'displayName', 'jobTitle', 'department'] as const;

const shownFields = new Set<string>([...editable, 'licenses', 'password']);

/** Most rows of one import (spec 6.2.3), the same for typed rows and a CSV file. */
const maxRows = 1000;

const pageSize = 20;
const pageOf = (index: number) => Math.floor(index / pageSize) + 1;

const emptyRow = (row: number): ImportRow => ({
  row, userPrincipalName: '', displayName: '', givenName: null, familyName: null, jobTitle: null, department: null,
  office: null, mobilePhone: null, usageLocation: null, licenses: [], password: null,
});

/**
 * Add many users (spec 6.2.3): from a CSV file or typed as rows on the page (docs/11 M-064), licenses for every row before adding
 * (M-066), row checks, fix in place, run in the background, download results.
 */
export function ImportUsers({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUserMutations();
  const [rows, setRows] = useState<ImportRow[]>([]);
  const [issues, setIssues] = useState<ImportIssue[]>([]);
  const [operationId, setOperationId] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);
  const [commonSkus, setCommonSkus] = useState<string[]>([]);
  // Rows typed or changed since the last check must be checked again before adding.
  const [checked, setChecked] = useState(false);
  const licenseOptions = useLicenseOptions();
  const [page, setPage] = useState(1);
  const guard = useDiscardGuard(onClose);

  const validate = async (body: { csv?: string; rows?: ImportRow[] }) => {
    setError(null);
    try {
      const r = await m.validateImport.mutateAsync(body);
      setRows(r.rows);
      setIssues(r.issues);
      setChecked(true);
      if (r.rows.length > 0) guard.changed();
      // The first problem may be many pages away.
      const first = r.rows.findIndex((x) => r.issues.some((i) => i.row === x.row));
      if (first >= 0) setPage(pageOf(first));
      else if (body.csv !== undefined) setPage(1);
    } catch (e) {
      setError(e);
    }
  };

  const issuesOf = (row: number, field?: string) => issues.filter((i) => i.row === row && (!field || i.field === field));
  const update = (row: number, field: (typeof editable)[number], value: string) => {
    setRows(rows.map((r) => (r.row === row ? { ...r, [field]: value } : r)));
    guard.changed();
    setChecked(false);
  };

  const addRow = () => {
    setRows([...rows, emptyRow(rows.reduce((n, r) => Math.max(n, r.row), 1) + 1)]);
    setPage(pageOf(rows.length));
    setChecked(false);
  };

  // Licenses for every row ("Licenses" step of Add multiple users): added to what each row already has, then checked again.
  const applyCommonLicenses = () => {
    const next = rows.map((r) => ({ ...r, licenses: [...new Set([...r.licenses, ...commonSkus])] }));
    setRows(next);
    setCommonSkus([]);
    void validate({ rows: next });
  };

  const run = async () => {
    try {
      const op = await m.runImport.mutateAsync(rows);
      guard.clean();
      setOperationId(op.id);
    } catch (e) {
      setError(e);
    }
  };

  return (
    <Drawer open size={960} title={t('users.import.title')} onClose={guard.close} destroyOnHidden>
      <Steps size="small" current={rows.length === 0 ? 0 : issues.length > 0 ? 1 : 2} className="ba-steps"
        items={['upload', 'check', 'run'].map((k) => ({ title: t(`users.import.step.${k}`) }))} />
      <Space wrap className="ba-toolbar">
        <ExportButton href="/api/users/import/template">
          {t('users.import.template')}
        </ExportButton>
        <Upload
          accept=".csv,text/csv"
          maxCount={1}
          showUploadList={false}
          beforeUpload={(file) => {
            void readCommaCsv(file).then((csv) => validate({ csv }), () => setError({ code: 'file_unreadable' }));
            return false;
          }}
        >
          <Button icon={<UploadOutlined />}>{t('users.import.choose')}</Button>
        </Upload>
        <Button icon={<PlusOutlined />} disabled={rows.length >= maxRows} onClick={addRow}>
          {t('users.import.addRow')}
        </Button>
      </Space>
      <Typography.Paragraph type="secondary">{t('users.import.help', { max: maxRows })}</Typography.Paragraph>
      {error != null && <Alert type="error" showIcon title={errorText(t, error)} className="ba-gap" />}
      {rows.length > 0 && (
        <>
          <Space wrap className="ba-toolbar">
            <Select
              mode="multiple"
              allowClear
              className="ba-filter-wide"
              aria-label={t('users.import.commonLicenses')}
              placeholder={t('users.import.commonLicenses')}
              value={commonSkus}
              onChange={setCommonSkus}
              loading={licenseOptions.isPending}
              notFoundContent={pickerText(t, licenseOptions)}
              options={(licenseOptions.data?.options ?? []).map((o) => ({ value: o.sku, label: `${o.productName ?? o.product} — ${o.sku}` }))}
            />
            <Button disabled={commonSkus.length === 0} loading={m.validateImport.isPending} onClick={applyCommonLicenses}>
              {t('users.import.applyLicenses', { count: rows.length })}
            </Button>
          </Space>
          <Alert
            className="ba-gap"
            type={issues.length > 0 ? 'warning' : checked ? 'success' : 'info'}
            showIcon
            title={
              issues.length > 0
                ? t('users.import.issues', { count: issues.length })
                : checked
                  ? t('users.import.ready', { count: rows.length })
                  : t('users.import.notChecked')
            }
          />
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table<ImportRow>
            size="small"
            rowKey="row"
            dataSource={rows}
            pagination={{ pageSize, showSizeChanger: false, current: page, onChange: setPage }}
            scroll={{ x: true }}
            columns={[
              { title: t('users.import.row'), dataIndex: 'row', width: 70,
                // Problems in columns this table does not show: named here, or the row could not be found.
                render: (v: number, r: ImportRow) => (
                  <Space orientation="vertical" size={0}>
                    <span>{v}</span>
                    {issuesOf(r.row)
                      .filter((i) => !shownFields.has(i.field))
                      .map((i) => (
                        <Typography.Text key={`${i.field}:${i.code}`} type="danger">
                          {t('offboarding.fieldError', { error: t(`error.${i.code}`, { defaultValue: i.code }), field: t(`users.field.${i.field}`, { defaultValue: i.field }) })}
                        </Typography.Text>
                      ))}
                  </Space>
                ) },
              ...editable.map((f) => ({
                title: t(`users.import.col.${f}`),
                key: f,
                render: (_: unknown, r: ImportRow) => {
                  const own = issuesOf(r.row, f);
                  return (
                    <Space orientation="vertical" size={0}>
                      <Input
                        size="small"
                        className="ba-cell-input"
                        aria-label={`${t(`users.import.col.${f}`)} ${r.row}`}
                        status={own.length > 0 ? 'error' : undefined}
                        value={(r[f] as string | null) ?? ''}
                        onChange={(e) => update(r.row, f, e.target.value)}
                      />
                      {own.map((i) => (
                        <Typography.Text key={i.code} type="danger" className="ba-words">
                          {t(`error.${i.code}`, { defaultValue: i.code })}
                        </Typography.Text>
                      ))}
                    </Space>
                  );
                },
              })),
              {
                title: t('users.import.col.licenses'),
                key: 'licenses',
                render: (_: unknown, r: ImportRow) => (
                  <Space orientation="vertical" size={0}>
                    <span>{r.licenses.join('; ')}</span>
                    {issuesOf(r.row, 'licenses').map((i, n) => (
                      <Typography.Text key={n} type="danger">
                        {t(`error.${i.code}`, { defaultValue: i.code })}
                      </Typography.Text>
                    ))}
                  </Space>
                ),
              },
              {
                title: t('users.import.col.password'),
                key: 'password',
                render: (_: unknown, r: ImportRow) => (
                  <Space orientation="vertical" size={0}>
                    <span>{r.password ? t('users.import.passwordSet') : t('users.import.passwordNone')}</span>
                    {issuesOf(r.row, 'password').map((i) => (
                      <Typography.Text key={i.code} type="danger" className="ba-words">
                        {t(`error.${i.code}`, { defaultValue: i.code })}
                      </Typography.Text>
                    ))}
                  </Space>
                ),
              },
              {
                title: '',
                key: 'remove',
                render: (_: unknown, r: ImportRow) => (
                  <Button size="small" type="link" danger onClick={() => {
                      setRows(rows.filter((x) => x.row !== r.row));
                      if (rows.length > 1) guard.changed();
                      else guard.clean();
                      setIssues(issues.filter((x) => x.row !== r.row));
                    }}>
                    {t('users.import.removeRow')}
                  </Button>
                ),
              },
            ]}
          />
          </div>
          <Space className="ba-gap">
            <Button loading={m.validateImport.isPending} onClick={() => void validate({ rows })}>
              {t('users.import.recheck')}
            </Button>
            <Button type="primary" disabled={issues.length > 0 || !checked} loading={m.runImport.isPending} onClick={() => void run()}>
              {t('users.import.run', { count: rows.length })}
            </Button>
          </Space>
        </>
      )}
      {operationId && <OperationProgress id={operationId} onClose={onClose} />}
    </Drawer>
  );
}
