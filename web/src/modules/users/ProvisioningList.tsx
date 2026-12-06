import { List, Spin, Tag } from 'antd';
import { useTranslation } from 'react-i18next';
import type { ProductProvisioning } from '../../api/users';
import { SourceState } from '../../components/SourceState';

const colors: Record<string, string> = { PROVISIONED: 'success', PENDING: 'processing', FAILED: 'error', NOT_LICENSED: 'default', SUSPENDED: 'warning' };

/** Provisioning per product (lesson 4: a license is "done" only when the product says so). */
export function ProvisioningList({ data, loading }: { data?: ProductProvisioning[]; loading: boolean }) {
  const { t } = useTranslation();
  if (loading) return <Spin />;
  return (
    <List
      size="small"
      dataSource={data ?? []}
      renderItem={(p) => (
        <List.Item>
          <span>{p.name}</span>
          {p.state.ok && p.state.value ? (
            <Tag color={colors[p.state.value.state] ?? 'default'}>{t(`users.provisioning.state.${p.state.value.state}`, { defaultValue: p.state.value.state })}</Tag>
          ) : (
            <SourceState result={p.state} systemName={p.name} />
          )}
        </List.Item>
      )}
    />
  );
}
