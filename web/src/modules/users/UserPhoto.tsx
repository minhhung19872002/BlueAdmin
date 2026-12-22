import { App, Avatar, Button } from 'antd';
import { UserOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { canOnUser, type Me } from '../../api/me';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';

/** A person's picture at the top of their panel (docs/11 M-075). Setting one waits for BlueID (request B-34); removing it works. */
export function UserPhoto({ me, user }: { me: Me; user: DirectoryUser }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = useUserMutations();
  if (!user.photo) return <Avatar size={48} icon={<UserOutlined />} aria-hidden />;
  const remove = () =>
    modal.confirm({
      title: t('users.photo.confirm', { name: user.displayName }),
      okText: t('users.photo.remove'),
      okButtonProps: { danger: true },
      cancelText: t('home.cancel'),
      onOk: () =>
        m.removePhoto.mutateAsync(user.id).then(
          () => void message.success(t('users.photo.removed')),
          (e: unknown) => void message.error(errorText(t, e)),
        ),
    });
  return (
    <>
      <Avatar
        size={48}
        // The etag is only there so that a new picture gets a new address.
        src={`/api/users/${encodeURIComponent(user.id)}/photo?v=${encodeURIComponent(user.photo.etag ?? '')}`}
        alt={t('users.photo.alt', { name: user.displayName })}
        icon={<UserOutlined />}
      />
      {canOnUser(me, 'UsersWrite', user) && user.id !== me.sub && (
        <Button size="small" type="link" onClick={() => void remove()}>
          {t('users.photo.remove')}
        </Button>
      )}
    </>
  );
}
