import { useState } from 'react';
import { Alert, App, Button, Form, Radio, Space } from 'antd';
import { useTranslation } from 'react-i18next';
import { useSetBlueIdPolicy, type ReleaseTrack } from '../../api/products';
import { useKeptForm } from '../../components/KeptForm';
import { useFollowSaved } from '../../lib/savedValues';
import { useUnsaved } from '../../lib/unsavedForms';
import { GroupIdsSelect } from './GroupIdsSelect';
import { useSaveFailed } from './useSaveFailed';

const tracks = ['STANDARD', 'TARGETED_ALL', 'TARGETED_SELECTED'] as const;

/** Release preferences (docs/11 M-239, BlueID contract 1.83): who gets new features of the Blue apps before the others. */
export function ReleaseTrackForm({ policy, canEdit }: { policy: ReleaseTrack; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const failed = useSaveFailed();
  const save = useSetBlueIdPolicy();
  const draft = useKeptForm<ReleaseTrack>('policy:release-track');
  const initial = canEdit ? { ...policy, ...draft.kept } : policy;
  const [form] = Form.useForm<ReleaseTrack>();
  useFollowSaved(form, policy);
  const [dirty, setDirty] = useState(canEdit && !!draft.kept);
  useUnsaved(dirty);
  const track = Form.useWatch('track', form) ?? initial.track;
  const label = (key: string) => t(`settings.release.${key}`);
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={initial}
      onValuesChange={() => setDirty(true)}
      onFinish={(v) => {
        // BlueID takes groups with the selected track only.
        const values = { track: v.track, groupIds: v.track === 'TARGETED_SELECTED' ? (v.groupIds ?? []) : [] };
        void save.mutateAsync({ kind: 'release-track', values }).then(
          () => {
            draft.done();
            setDirty(false);
            void message.success(t('settings.security.saved'));
          },
          (e: unknown) => failed(e, () => draft.keep(values), form),
        );
      }}
    >
      {canEdit && draft.notice}
      <Form.Item name="track" label={label('track')}>
        <Radio.Group>
          <Space orientation="vertical">
            {tracks.map((x) => (
              <Radio key={x} value={x}>
                {label(x)}
              </Radio>
            ))}
          </Space>
        </Radio.Group>
      </Form.Item>
      {track === 'TARGETED_SELECTED' && (
        <Form.Item name="groupIds" label={label('groups')} rules={[{ required: true, type: 'array', min: 1, max: 20, message: t('settings.security.sspr.groupsRule') }]}>
          <GroupIdsSelect saved={initial.groupIds ?? []} label={label('groups')} />
        </Form.Item>
      )}
      <Alert className="ba-gap" type="info" showIcon title={label('note')} />
      {canEdit && (
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t('settings.security.save')}
        </Button>
      )}
    </Form>
  );
}
