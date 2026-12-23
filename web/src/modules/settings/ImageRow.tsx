import { App, Button, Space, Typography, Upload } from 'antd';
import { DeleteOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { errorText } from '../../components/Gated';

const readBase64 = (file: File) =>
  new Promise<string>((resolve, reject) => {
    const r = new FileReader();
    r.onload = () => resolve(String(r.result).replace(/^data:[^,]*,/, ''));
    r.onerror = () => reject(r.error ?? new Error('read'));
    r.readAsDataURL(file);
  });

/** One picture BlueID keeps (logo, dark logo, background): set or not, upload, remove. `save(null)` removes it. */
export function ImageRow({ name, has, accept, canEdit, save }: { name: string; has: boolean; accept: string; canEdit: boolean; save: (base64: string | null) => Promise<unknown> }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const done = () => void message.success(t('common.saved'));
  return (
    <Space wrap>
      <Typography.Text>{name}</Typography.Text>
      <Typography.Text type="secondary">{t(has ? 'settings.profile.imageSet' : 'settings.profile.imageNone')}</Typography.Text>
      {canEdit && (
        <>
          <Upload
            accept={accept}
            showUploadList={false}
            beforeUpload={(file) => {
              void readBase64(file).then(save).then(done, fail);
              return false;
            }}
          >
            <Button icon={<UploadOutlined />}>{t('settings.profile.upload', { name })}</Button>
          </Upload>
          {has && <Button icon={<DeleteOutlined />} aria-label={t('settings.profile.removeImage', { name })} onClick={() => void save(null).then(done, fail)} />}
        </>
      )}
    </Space>
  );
}
