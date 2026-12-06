import { Typography } from 'antd';
import { useTranslation } from 'react-i18next';
import { useCapabilities } from '../../api/users';
import { SourceState } from '../../components/SourceState';

/** Deleted users (spec 6.2.5): restore / delete forever need BlueID (request B-03, group "Người đã xoá"). */
export function DeletedUsersPage() {
  const { t } = useTranslation();
  const caps = useCapabilities();
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.users.deleted')}
      </Typography.Title>
      <Typography.Paragraph>{t('users.deleted.help')}</Typography.Paragraph>
      {caps.data?.deletedUsers.awaitingRequest && (
        <SourceState result={{ state: 'AwaitingBlueId', system: 'ID', request: caps.data.deletedUsers.awaitingRequest }} systemName={t('systems.ID')} />
      )}
    </div>
  );
}
