import { Alert, Space, Table, Tag, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useRoles, type Role } from '../../api/groups';
import { SourceState } from '../../components/SourceState';
import { GatedButton } from '../../components/Gated';
import { ErrorView } from '../../components/Pages';

/** Admin roles (spec 6.4): catalog with what each role allows in BlueAdmin; holders and assignment come from BlueID (B-10). */
export function RolesPage() {
  const { t } = useTranslation();
  const roles = useRoles();
  if (roles.isError) return <ErrorView error={roles.error} onRetry={() => void roles.refetch()} />;
  const d = roles.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.roles')}
      </Typography.Title>
      <Typography.Paragraph>{t('roles.help')}</Typography.Paragraph>
      {d && (
        <Space direction="vertical" className="ba-full" size="middle">
          <Alert
            type="info"
            showIcon
            message={t('roles.mine')}
            description={d.myRoles.length === 0 ? t('common.none') : d.myRoles.map((r) => <Tag key={r}>{t(`roles.name.${r}`, { defaultValue: r })}</Tag>)}
          />
          <Typography.Title level={2} className="ba-h3">
            {t('roles.globalAdmins')}
          </Typography.Title>
          <SourceState result={d.globalAdmins} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />
          <Space>
            <GatedButton type="primary" capability={d.assign}>
              {t('roles.assign')}
            </GatedButton>
            <GatedButton capability={d.scopeByOrgUnit}>{t('roles.scope')}</GatedButton>
          </Space>
          <Table<Role>
            rowKey="code"
            loading={roles.isFetching}
            pagination={false}
            dataSource={d.roles}
            expandable={{
              expandedRowRender: (r) => (
                <Space wrap>
                  {r.permissions.map((p) => (
                    <Tag key={p}>{t(`roles.permission.${p}`, { defaultValue: p })}</Tag>
                  ))}
                </Space>
              ),
            }}
            columns={[
              { title: t('roles.col.name'), dataIndex: 'code', render: (v: string) => t(`roles.name.${v}`, { defaultValue: v }) },
              { title: t('roles.col.description'), dataIndex: 'code', key: 'description', render: (v: string) => t(`roles.description.${v}`, { defaultValue: '' }) },
              { title: t('roles.col.privileged'), dataIndex: 'privileged', render: (v: boolean) => (v ? <Tag color="warning">{t('roles.privileged')}</Tag> : '') },
              { title: t('roles.col.holders'), key: 'holders', render: (_, r) => <SourceState result={r.holders} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} /> },
            ]}
          />
          <SourceState result={d.productRoles} systemName={t('systems.ID')} onRetry={() => void roles.refetch()} />
        </Space>
      )}
    </div>
  );
}
