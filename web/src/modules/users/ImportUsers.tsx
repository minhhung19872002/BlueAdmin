import { useState } from 'react';
import { Alert, Button, Drawer, Input, Space, Steps, Table, Typography, Upload } from 'antd';
import { DownloadOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useUserMutations, type ImportIssue, type ImportRow } from '../../api/users';
import { errorText } from '../../components/Gated';
import { OperationProgress } from './OperationProgress';

const editable = ['userPrincipalName', 'displayName', 'jobTitle', 'department'] as const;

/** Add many users from CSV (spec 6.2.3): template, row checks, fix in place, run in the background, download results. */
export function ImportUsers({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const m = useUserMutations();
  const [rows, setRows] = useState<ImportRow[]>([]);
  const [issues, setIssues] = useState<ImportIssue[]>([]);
  const [operationId, setOperationId] = useState<string | null>(null);
  const [error, setError] = useState<unknown>(null);

  const validate = async (body: { csv?: string; rows?: ImportRow[] }) => {
    setError(null);
    try {
      const r = await m.validateImport.mutateAsync(body);
      setRows(r.rows);
      setIssues(r.issues);
    } catch (e) {
      setError(e);
    }
  };

  const issuesOf = (row: number, field?: string) => issues.filter((i) => i.row === row && (!field || i.field === field));
  const update = (row: number, field: (typeof editable)[number], value: string) => setRows(rows.map((r) => (r.row === row ? { ...r, [field]: value } : r)));

  const run = async () => {
    try {
      const op = await m.runImport.mutateAsync(rows);
      setOperationId(op.id);
    } catch (e) {
      setError(e);
    }
  };

  return (
    <Drawer open size={960} title={t('users.import.title')} onClose={onClose} destroyOnHidden>
      <Steps size="small" current={rows.length === 0 ? 0 : issues.length > 0 ? 1 : 2} className="ba-steps"
        items={['upload', 'check', 'run'].map((k) => ({ title: t(`users.import.step.${k}`) }))} />
      <Space wrap className="ba-toolbar">
        <Button icon={<DownloadOutlined />} href="/api/users/import/template">
          {t('users.import.template')}
        </Button>
        <Upload
          accept=".csv,text/csv"
          maxCount={1}
          showUploadList={false}
          beforeUpload={(file) => {
            void file.text().then((csv) => validate({ csv }));
            return false;
          }}
        >
          <Button icon={<UploadOutlined />}>{t('users.import.choose')}</Button>
        </Upload>
      </Space>
      <Typography.Paragraph type="secondary">{t('users.import.help', { max: 1000 })}</Typography.Paragraph>
      {error != null && <Alert type="error" showIcon title={errorText(t, error)} className="ba-gap" />}
      {rows.length > 0 && (
        <>
          <Alert
            className="ba-gap"
            type={issues.length > 0 ? 'warning' : 'success'}
            showIcon
            title={issues.length > 0 ? t('users.import.issues', { count: issues.length }) : t('users.import.ready', { count: rows.length })}
          />
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table<ImportRow>
            size="small"
            rowKey="row"
            dataSource={rows}
            pagination={{ pageSize: 20 }}
            scroll={{ x: true }}
            columns={[
              { title: t('users.import.row'), dataIndex: 'row', width: 70 },
              ...editable.map((f) => ({
                title: t(`users.import.col.${f}`),
                key: f,
                render: (_: unknown, r: ImportRow) => {
                  const own = issuesOf(r.row, f);
                  return (
                    <Space orientation="vertical" size={0}>
                      <Input
                        size="small"
                        aria-label={`${t(`users.import.col.${f}`)} ${r.row}`}
                        status={own.length > 0 ? 'error' : undefined}
                        value={(r[f] as string | null) ?? ''}
                        onChange={(e) => update(r.row, f, e.target.value)}
                      />
                      {own.map((i) => (
                        <Typography.Text key={i.code} type="danger">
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
                      <Typography.Text key={i.code} type="danger">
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
            <Button type="primary" disabled={issues.length > 0} loading={m.runImport.isPending} onClick={() => void run()}>
              {t('users.import.run', { count: rows.length })}
            </Button>
          </Space>
        </>
      )}
      {operationId && <OperationProgress id={operationId} onClose={onClose} />}
    </Drawer>
  );
}
