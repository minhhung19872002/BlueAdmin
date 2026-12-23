import { useState } from 'react';
import { App, Form, Modal, Select, Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useQuery } from '@tanstack/react-query';
import { http } from '../../api/client';
import type { Capability } from '../../api/users';
import { useUserMutations } from '../../api/users';
import type { GroupList } from '../../api/groups';
import { useGroupAdmin } from '../../api/groups';
import type { ServicePlan } from '../../api/billing';
import { ServicePlans } from '../../components/ServicePlans';
import { UserPicker } from '../../components/UserPicker';
import { errorText } from '../../components/Gated';
import { OperationProgress } from '../users/OperationProgress';

/** At most this many people and groups together in one assignment (M-166). */
export const MAX_ASSIGN = 20;

/** Assign one SKU to up to 20 people and groups from the Licenses page (docs/11 M-166). People go through the bulk job; groups one call each. */
export function AssignLicenseModal({ sku, plans, groupLicensing, onClose }: { sku: string; plans?: ServicePlan[] | null; groupLicensing: Capability; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const users = useUserMutations();
  const groups = useGroupAdmin();
  const [userIds, setUserIds] = useState<string[]>([]);
  const [groupIds, setGroupIds] = useState<string[]>([]);
  const [groupSearch, setGroupSearch] = useState('');
  const [off, setOff] = useState<string[]>([]);
  const [busy, setBusy] = useState(false);
  const [operationId, setOperationId] = useState<string | null>(null);
  const found = useQuery({
    queryKey: ['assign-group-picker', groupSearch],
    queryFn: ({ signal }) => http.get<GroupList>(`/api/groups?top=20&search=${encodeURIComponent(groupSearch)}`, signal),
    enabled: groupLicensing.available && groupSearch.length >= 2,
  });
  const groupOptions = found.data?.groups.state === 'Ok' ? (found.data.groups.value ?? []).map((g) => ({ value: g.id, label: g.mail ? `${g.displayName} (${g.mail})` : g.displayName })) : [];
  const total = userIds.length + groupIds.length;
  const tooMany = total > MAX_ASSIGN;

  const assign = async () => {
    setBusy(true);
    try {
      let failed = 0;
      for (const id of groupIds) {
        try {
          await groups.license.mutateAsync({ id, sku, assign: true, disabledPlans: off });
        } catch {
          failed++;
        }
      }
      if (groupIds.length) {
        if (failed) void message.error(t('billing.assign.groupsFailed', { count: failed }));
        else void message.success(t('billing.assign.groupsDone', { count: groupIds.length }));
      }
      if (userIds.length) {
        const op = await users.bulk.mutateAsync({ action: 'assignLicense', userIds, sku, disabledPlans: off });
        setOperationId(op.id);
      } else onClose();
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      setBusy(false);
    }
  };

  if (operationId) return <OperationProgress id={operationId} onClose={onClose} />;
  return (
    <Modal
      open
      title={t('billing.assign.title', { sku })}
      okText={t('billing.assign.ok')}
      onOk={() => void assign()}
      onCancel={onClose}
      confirmLoading={busy}
      okButtonProps={{ disabled: total === 0 || tooMany }}
      destroyOnHidden
    >
      <Typography.Paragraph type="secondary">{t('billing.assign.help', { max: MAX_ASSIGN })}</Typography.Paragraph>
      <Form layout="vertical">
        <Form.Item label={t('billing.assign.users')}>
          <UserPicker multiple label={t('billing.assign.users')} value={userIds} onChange={() => undefined} onChangeMany={setUserIds} />
        </Form.Item>
        {groupLicensing.available && (
          <Form.Item label={t('billing.assign.groups')}>
            <Select
              mode="multiple"
              showSearch
              className="ba-full"
              aria-label={t('billing.assign.groups')}
              placeholder={t('billing.assign.groupSearch')}
              filterOption={false}
              onSearch={setGroupSearch}
              value={groupIds}
              onChange={setGroupIds}
              options={groupOptions}
              loading={found.isFetching}
            />
          </Form.Item>
        )}
        {!!plans?.length && (
          <Form.Item label={t('billing.apps.choose')}>
            <ServicePlans name={sku} plans={plans} off={off} onChange={setOff} />
          </Form.Item>
        )}
      </Form>
      {tooMany && <Typography.Text type="danger">{t('billing.assign.tooMany', { max: MAX_ASSIGN })}</Typography.Text>}
    </Modal>
  );
}
