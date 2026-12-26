import { App, Avatar, Button, Upload } from 'antd';
import { UserOutlined } from '@ant-design/icons';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { canOnUser, type Me } from '../../api/me';
import { useUserMutations, type DirectoryUser } from '../../api/users';
import { errorText } from '../../components/Gated';
import { preparePhoto } from '../../lib/photo';

/** A person's picture at the top of their panel, with "Change photo" and "Remove photo" (docs/11 M-075). */
export function UserPhoto({ me, user }: { me: Me; user: DirectoryUser }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = useUserMutations();
  const [busy, setBusy] = useState(false);
  // BlueID refuses the admin routes on oneself; people change their own picture in their account.
  const canChange = canOnUser(me, 'UsersWrite', user) && user.id !== me.sub;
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
  const change = async (file: Blob) => {
    setBusy(true);
    try {
      const sizes = await preparePhoto(file).catch(() => null);
      if (!sizes) {
        void message.error(t('users.photo.unreadable'));
        return;
      }
      await m.setPhoto.mutateAsync({ id: user.id, sizes });
      void message.success(t('users.photo.changed'));
    } catch (e) {
      void message.error(errorText(t, e));
    } finally {
      setBusy(false);
    }
  };
  return (
    <div className="ba-person-photo">
      {user.photo ? (
        <Avatar
          size={72}
          // The etag is only there so that a new picture gets a new address.
          src={`/api/users/${encodeURIComponent(user.id)}/photo?v=${encodeURIComponent(user.photo.etag ?? '')}`}
          alt={t('users.photo.alt', { name: user.displayName })}
          icon={<UserOutlined />}
        />
      ) : (
        <Avatar size={72} icon={<UserOutlined />} aria-hidden />
      )}
      {canChange && (
        <Upload
          accept="image/png,image/jpeg,image/webp"
          showUploadList={false}
          beforeUpload={(f) => {
            void change(f);
            return false;
          }}
        >
          <Button size="small" type="link" loading={busy}>
            {t(user.photo ? 'users.photo.change' : 'users.photo.add')}
          </Button>
        </Upload>
      )}
      {canChange && user.photo && (
        <Button size="small" type="link" onClick={() => void remove()}>
          {t('users.photo.remove')}
        </Button>
      )}
    </div>
  );
}
