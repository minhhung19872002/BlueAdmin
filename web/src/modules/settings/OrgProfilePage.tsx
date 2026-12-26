import { useEffect, useState } from 'react';
import { App, Button, Card, Input, Space, Spin, Switch, Table, Typography } from 'antd';
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useOrgProfile, useSaveOrgPrefs, type Tile } from '../../api/products';
import { SourceState } from '../../components/SourceState';
import { GatedButton, errorText } from '../../components/Gated';
import { SettingsList, type Setting } from '../../components/SettingsList';
import { OrgSettingsHeader } from './OrgSettingsHeader';
import { Fact, Facts } from '../../components/Facts';
import { ErrorView } from '../../components/Pages';
import { BrandingForm, EditOrgModal } from './OrgForms';
import { NotificationSenderCard } from './NotificationSender';
import { OrgThemesCard } from './OrgThemes';

/** Organization profile (spec 6.7): BlueID tenant data, custom launcher tiles and report privacy (BlueAdmin's own data). */
export function OrgProfilePage() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const profile = useOrgProfile();
  const save = useSaveOrgPrefs();
  const [tiles, setTiles] = useState<Tile[]>([]);
  const [editing, setEditing] = useState(false);
  const d = profile.data;
  // Only when the tiles themselves changed: saving another setting must not undo tiles not saved yet.
  const savedTiles = d?.tiles;
  useEffect(() => {
    if (savedTiles) setTiles(savedTiles);
  }, [savedTiles]);
  if (profile.isPending) return <Spin />;
  if (profile.isError) return <ErrorView error={profile.error} onRetry={() => void profile.refetch()} />;
  const tenant = d!.tenant;
  const locale = d!.settings.value?.defaultLocale ?? tenant.value?.defaultLocale;

  const submit = async (body: { tiles?: Tile[]; concealNames?: boolean; adoptionScore?: boolean }) => {
    try {
      await save.mutateAsync(body);
      void message.success(t('common.saved'));
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };
  const setTile = (i: number, patch: Partial<Tile>) => setTiles(tiles.map((x, j) => (j === i ? { ...x, ...patch } : x)));

  const editButton = (
            <GatedButton capability={d!.settings.ok ? d!.editTenant : { available: false, awaitingRequest: d!.editTenant.awaitingRequest }} onClick={() => setEditing(true)}>
              {t('settings.profile.edit')}
            </GatedButton>
  );
  const items: Setting[] = [
    {
      key: 'organization',
      title: t('settings.profile.organization'),
      description: t('settings.desc.organization'),
      content: (
        <>
        <Card>
          {editButton}
          {/* Without them there is nothing to edit, so say why the button is missing (waiting for BlueID shows on the button). */}
          {tenant.ok && !d!.settings.ok && d!.settings.state !== 'AwaitingBlueId' && <SourceState result={d!.settings} systemName={t('systems.ID')} onRetry={() => void profile.refetch()} />}
          {tenant.ok && tenant.value ? (
            <Facts>
              <Fact label={t('settings.profile.name')}>{d!.settings.value?.name ?? tenant.value.name}</Fact>
              <Fact label={t('settings.profile.locale')}>{locale ? t(`settings.profile.localeName.${locale}`, { defaultValue: locale }) : ''}</Fact>
              <Fact label={t('settings.profile.timeZone')}>{d!.settings.value?.defaultTimeZone ?? tenant.value.defaultTimeZone ?? ''}</Fact>
              <Fact label={t('settings.profile.dataRegion')}>{d!.settings.value?.dataRegion ?? tenant.value.dataRegion ?? ''}</Fact>
              {d!.settings.value?.profile && (
                <>
                  <Fact label={t('settings.profile.address')}>
                    {['street', 'city', 'region', 'postalCode', 'country']
                      .map((k) => d!.settings.value!.profile![k])
                      .filter(Boolean)
                      .join(', ')}
                  </Fact>
                  <Fact label={t('settings.profile.technicalContact')}>
                    {[d!.settings.value.profile.technicalContactName, d!.settings.value.profile.technicalContactEmail].filter(Boolean).join(' · ')}
                  </Fact>
                  <Fact label={t('settings.profile.helpdesk')}>
                    {(() => {
                      const h = d!.settings.value.profile.helpdesk;
                      return h ? [h.title, h.phone, h.email, h.url].filter(Boolean).join(' · ') : t('settings.profile.helpdeskNone');
                    })()}
                  </Fact>
                </>
              )}
            </Facts>
          ) : (
            <SourceState result={tenant} systemName={t('systems.ID')} onRetry={() => void profile.refetch()} />
          )}
        </Card>
        {editing && d!.settings.value && <EditOrgModal settings={d!.settings.value} onClose={() => setEditing(false)} />}
        </>
      ),
    },
    {
      key: 'branding',
      title: t('settings.profile.branding'),
      description: t('settings.desc.branding'),
      content: (
        <>
        <Card>
          {d!.brandingValue.ok && d!.brandingValue.value ? (
            <BrandingForm branding={d!.brandingValue.value} canEdit={d!.branding.available} />
          ) : (
            <SourceState result={d!.brandingValue} systemName={t('systems.ID')} onRetry={() => void profile.refetch()} />
          )}
        </Card>
        </>
      ),
    },
    { key: 'themes', title: t('themes.title'), description: t('settings.desc.themes'), content: <OrgThemesCard canEdit={d!.branding.available} /> },
    {
      key: 'tiles',
      title: t('settings.profile.tiles'),
      description: t('settings.desc.tiles'),
      content: (
        <>
        <Card>
          <Typography.Paragraph type="secondary">{t('settings.profile.tilesHelp')}</Typography.Paragraph>
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table<Tile & { index: number }>
            rowKey="index"
            size="small"
            pagination={false}
            dataSource={tiles.map((x, index) => ({ ...x, index }))}
            columns={[
              {
                title: t('settings.profile.tileName'),
                render: (_, r) => <Input aria-label={t('settings.profile.tileName')} disabled={!d!.canEdit} maxLength={64} value={r.name} onChange={(e) => setTile(r.index, { name: e.target.value })} />,
              },
              {
                title: t('settings.profile.tileUrl'),
                render: (_, r) => <Input aria-label={t('settings.profile.tileUrl')} disabled={!d!.canEdit} type="url" value={r.url} onChange={(e) => setTile(r.index, { url: e.target.value })} />,
              },
              {
                title: '',
                render: (_, r) =>
                  d!.canEdit && (
                    <Button aria-label={t('settings.profile.removeTile')} icon={<DeleteOutlined />} onClick={() => setTiles(tiles.filter((_x, j) => j !== r.index))} />
                  ),
              },
            ]}
          />
          </div>
          {d!.canEdit && (
            <Space className="ba-gap">
              <Button icon={<PlusOutlined />} disabled={tiles.length >= 24} onClick={() => setTiles([...tiles, { name: '', url: 'https://' }])}>
                {t('settings.profile.addTile')}
              </Button>
              <Button type="primary" loading={save.isPending} onClick={() => void submit({ tiles })}>
                {t('common.save')}
              </Button>
            </Space>
          )}
        </Card>
        </>
      ),
    },
    {
      key: 'reportPrivacy',
      title: t('settings.profile.reportPrivacy'),
      description: t('settings.desc.reportPrivacy'),
      content: (
        <>
          <Space>
            <Switch
              checked={d!.concealNames}
              disabled={!d!.canEdit}
              loading={save.isPending}
              aria-label={t('settings.profile.concealNames')}
              onChange={(v) => void submit({ concealNames: v })}
            />
            <Typography.Text>{t('settings.profile.concealNames')}</Typography.Text>
          </Space>
        </>
      ),
    },
    {
      key: 'adoptionScore',
      title: t('settings.profile.adoptionScore'),
      description: t('settings.desc.adoptionScore'),
      content: (
        <>
          <Space className="ba-gap">
            <Switch
              checked={d!.adoptionScore}
              disabled={!d!.canEdit}
              loading={save.isPending}
              aria-label={t('settings.profile.adoptionScore')}
              onChange={(v) => void submit({ adoptionScore: v })}
            />
            <Typography.Text>{t('settings.profile.adoptionScore')}</Typography.Text>
          </Space>
          <Typography.Paragraph type="secondary" className="ba-gap">
            {t('settings.profile.adoptionScoreHelp')}
          </Typography.Paragraph>
        </>
      ),
    },
    {
      key: 'sender',
      title: t('settings.sender.title'),
      description: t('settings.desc.sender'),
      content: (
        <>
        <NotificationSenderCard />
        </>
      ),
    },
  ];
  return (
    <div className="ba-page">
      <OrgSettingsHeader page="profile" />
      <SettingsList label={t('nav.settings.profile')} items={items} />
    </div>
  );
}
