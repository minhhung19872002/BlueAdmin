import { Tag } from 'antd';
import { useTranslation } from 'react-i18next';
import type { SupportAccessRequest } from '../api/products';

const color = { PENDING: 'processing', APPROVED: 'success', DENIED: 'default', EXPIRED: 'default' } as const;

export function SupportRequestStatus({ request }: { request: SupportAccessRequest }) {
  const { t } = useTranslation();
  if (request.startedAt) return <Tag>{t('supportAccess.status.STARTED')}</Tag>;
  return <Tag color={color[request.status]}>{t(`supportAccess.status.${request.status}`, { defaultValue: request.status })}</Tag>;
}
