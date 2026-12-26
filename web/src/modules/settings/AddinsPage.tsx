import { useState } from 'react';
import { Alert, App, Button, Drawer, Input, Modal, Popconfirm, Radio, Space, Switch, Table, Tag, Typography, Upload } from 'antd';
import { DeleteOutlined, PlusOutlined, UploadOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useAddins, type Addin, type AddinSource, type AssignmentChoice, type Labeled, type Principal } from '../../api/addins';
import { can, type Me } from '../../api/me';
import { Fact, Facts } from '../../components/Facts';
import { errorText } from '../../components/Gated';
import { GroupPicker } from '../../components/GroupPicker';
import { Loaded } from '../../components/Loaded';
import { SourceState } from '../../components/SourceState';
import { UserPicker } from '../../components/UserPicker';
import { formatDateTime } from '../../lib/format';
import { MAX_MANIFEST, readManifest } from '../../lib/addinManifest';
import { useDiscardGuard } from '../../lib/useDiscardGuard';

const everyone: AssignmentChoice = { mode: 'AVAILABLE', scope: 'EVERYONE', users: [], groups: [] };
const words = (l: Labeled) => l.label ?? l.value;
const nameOf = (p: Principal) => p.displayName ?? p.id;

const choiceOf = (a: Addin): AssignmentChoice =>
  a.assignment ? { mode: a.assignment.mode, scope: a.assignment.scope, users: (a.assignment.users ?? []).map((u) => u.id), groups: (a.assignment.groups ?? []).map((g) => g.id) } : everyone;

/** Add-ins (Integrated apps › Add-ins of Microsoft 365, docs/11 M-203, M-204): BlueOffice's catalogue for the organization. */
export function AddinsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [search, setSearch] = useState('');
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const a = useAddins(search, cursors[cursors.length - 1] ?? null);
  const [deploying, setDeploying] = useState(false);
  const [openId, setOpenId] = useState<string>();
  const data = a.list.data;
  const open = data?.addins.value?.find((x) => x.id === openId);
  const system = t('systems.OFFICE');
  const off = data?.addins.code === 'addins_disabled';
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.addins')}
      </Typography.Title>
      <Typography.Paragraph>{t('addins.help', { system })}</Typography.Paragraph>
      {data?.addins.ok && (
        <div className="ba-command-row">
          <Space className="ba-toolbar ba-commands" wrap size={4}>
            <Button type="primary" icon={<PlusOutlined />} onClick={() => setDeploying(true)}>
              {t('addins.deploy')}
            </Button>
          </Space>
          <Input.Search
            className="ba-search-inline"
            allowClear
            aria-label={t('addins.search')}
            placeholder={t('addins.search')}
            maxLength={200}
            onSearch={(v) => {
              setSearch(v.trim());
              setCursors([null]);
            }}
          />
        </div>
      )}
      {off && <Alert role="status" type="info" showIcon title={t('error.addins_disabled')} />}
      {data && !data.addins.ok && !off && <SourceState result={data.addins} systemName={system} onRetry={() => void a.list.refetch()} />}
      <Loaded query={a.list}>
        {(!data || data.addins.ok) && (
          <>
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.settings.addins')}>
              <Table<Addin>
                rowKey="id"
                loading={a.list.isFetching}
                dataSource={data?.addins.value ?? []}
                locale={{ emptyText: t('addins.empty') }}
                pagination={false}
                columns={[
                  {
                    title: t('addins.col.name'),
                    render: (_, x) => (
                      <Button type="link" className="ba-link-cell" onClick={() => setOpenId(x.id)}>
                        {x.name}
                      </Button>
                    ),
                  },
                  { title: t('addins.col.publisher'), dataIndex: 'publisher' },
                  { title: t('addins.col.apps'), render: (_, x) => (x.apps ?? []).map(words).join(', ') },
                  { title: t('addins.col.version'), dataIndex: 'version' },
                  { title: t('addins.col.assigned'), render: (_, x) => <AssignedTo addin={x} /> },
                  { title: t('addins.col.status'), render: (_, x) => <Tag color={x.enabled ? 'success' : undefined}>{t(x.enabled ? 'addins.on' : 'addins.off')}</Tag> },
                ]}
              />
            </div>
            <Space className="ba-toolbar">
              <Button disabled={cursors.length === 1} onClick={() => setCursors(cursors.slice(0, -1))}>
                {t('common.previous')}
              </Button>
              <Button disabled={a.list.isPlaceholderData || !data?.nextCursor} onClick={() => setCursors([...cursors, data!.nextCursor])}>
                {t('common.next')}
              </Button>
            </Space>
          </>
        )}
      </Loaded>
      {deploying && (
        <AddinWizard
          me={me}
          onClose={() => setDeploying(false)}
          onDone={(name) => {
            setDeploying(false);
            void message.success(t('addins.deployed', { name }));
          }}
        />
      )}
      {open && <AddinPanel me={me} addin={open} onClose={() => setOpenId(undefined)} />}
    </div>
  );
}

function AssignedTo({ addin }: { addin: Addin }) {
  const { t } = useTranslation();
  const a = addin.assignment;
  if (!a) return null;
  const who = a.scope === 'EVERYONE' ? t('addins.everyone') : [...(a.groups ?? []), ...(a.users ?? [])].map(nameOf).join(', ');
  return <>{t(a.mode === 'DEPLOYED' ? 'addins.deployedTo' : 'addins.availableTo', { who })}</>;
}

/** Who gets the add-in, and whether they install it themselves. People and groups are looked up at BlueID, which this admin may not be allowed to read. */
function AssignmentEditor({ me, value, onChange, addin }: { me: Me; value: AssignmentChoice; onChange: (v: AssignmentChoice) => void; addin?: Addin }) {
  const { t } = useTranslation();
  const people = can(me, 'UsersRead');
  const groups = can(me, 'GroupsRead');
  const [names, setNames] = useState<Record<string, string>>(() => Object.fromEntries([...(addin?.assignment?.users ?? []), ...(addin?.assignment?.groups ?? [])].map((p) => [p.id, nameOf(p)])));
  return (
    <Space orientation="vertical" className="ba-full" size="middle">
      <div role="group" aria-label={t('addins.how')}>
        <Typography.Text strong>{t('addins.how')}</Typography.Text>
        <Radio.Group className="ba-vertical" value={value.mode} onChange={(e) => onChange({ ...value, mode: e.target.value as AssignmentChoice['mode'] })}>
          <Radio value="AVAILABLE">{t('addins.mode.AVAILABLE')}</Radio>
          <Radio value="DEPLOYED">{t('addins.mode.DEPLOYED')}</Radio>
        </Radio.Group>
      </div>
      <div role="group" aria-label={t('addins.who')}>
        <Typography.Text strong>{t('addins.who')}</Typography.Text>
        <Radio.Group className="ba-vertical" value={value.scope} onChange={(e) => onChange({ ...value, scope: e.target.value as AssignmentChoice['scope'] })}>
          <Radio value="EVERYONE">{t('addins.everyone')}</Radio>
          <Radio value="SPECIFIC" disabled={!people && !groups && value.scope !== 'SPECIFIC'}>
            {t('addins.specific')}
          </Radio>
        </Radio.Group>
        {!people && !groups && <Typography.Text type="secondary">{t('addins.cannotLookUp')}</Typography.Text>}
      </div>
      {value.scope === 'SPECIFIC' && (
        <>
          <UserPicker
            multiple
            label={t('addins.people')}
            disabled={!people}
            value={value.users}
            labels={value.users.map((id) => ({ value: id, label: names[id] ?? id }))}
            onChange={() => undefined}
            onChangeMany={(users) => onChange({ ...value, users })}
            onChangeOptions={(o) => setNames((n) => ({ ...n, ...Object.fromEntries(o.map((x) => [x.value, x.label])) }))}
          />
          {groups && (
            <GroupPicker
              label={t('addins.addGroup')}
              value={undefined}
              without={value.groups}
              onChange={(id, name) => {
                if (!id) return;
                setNames((n) => ({ ...n, [id]: name ?? id }));
                onChange({ ...value, groups: [...value.groups, id] });
              }}
            />
          )}
          {value.groups.length > 0 && (
            <Space wrap>
              {value.groups.map((id) => (
                <Tag key={id} closable={groups && { 'aria-label': t('orgUnits.removeName', { name: names[id] ?? id }) }} onClose={() => onChange({ ...value, groups: value.groups.filter((g) => g !== id) })}>
                  {names[id] ?? id}
                </Tag>
              ))}
            </Space>
          )}
        </>
      )}
    </Space>
  );
}

const nobody = (v: AssignmentChoice) => v.scope === 'SPECIFIC' && v.users.length + v.groups.length === 0;

function AddinFacts({ addin, before }: { addin: Addin; before?: Addin }) {
  const { t } = useTranslation();
  const had = new Set((before?.permissions ?? []).map((p) => p.value));
  return (
    <Facts>
      <Fact label={t('addins.col.publisher')}>{addin.publisher ?? t('common.none')}</Fact>
      <Fact label={t('addins.col.version')}>{before ? t('addins.versionChange', { from: before.version ?? '—', to: addin.version ?? '—' }) : addin.version}</Fact>
      <Fact label={t('addins.col.apps')}>{(addin.apps ?? []).map(words).join(', ') || t('common.none')}</Fact>
      <Fact label={t('addins.origins')}>{(addin.origins ?? []).map((o) => <div key={o}>{o}</div>)}</Fact>
      <Fact wide label={t('addins.permissions')}>
        {(addin.permissions ?? []).length === 0
          ? t('common.none')
          : addin.permissions!.map((p) => (
              <div key={p.value}>
                {words(p)} {before && !had.has(p.value) && <Tag color="warning">{t('addins.newPermission')}</Tag>}
              </div>
            ))}
      </Fact>
      {addin.description && <Fact wide label={t('addins.description')}>{addin.description}</Fact>}
    </Facts>
  );
}

/** Deploys an add-in, or with `of` brings a new version of it: the manifest is read by BlueOffice and shown before anyone gets it. */
function AddinWizard({ me, of, onClose, onDone }: { me: Me; of?: Addin; onClose: () => void; onDone: (name: string) => void }) {
  const { t } = useTranslation();
  const a = useAddins('', null);
  const guard = useDiscardGuard(onClose);
  const [from, setFrom] = useState<'FILE' | 'URL'>(of?.manifestUrl ? 'URL' : 'FILE');
  const [url, setUrl] = useState(of?.manifestUrl ?? '');
  const [source, setSource] = useState<AddinSource>();
  const [checked, setChecked] = useState<Addin>();
  const [trusted, setTrusted] = useState(false);
  const [assignment, setAssignment] = useState<AssignmentChoice>(everyone);
  const [error, setError] = useState<unknown>(null);
  const busy = a.check.isPending || a.deploy.isPending || a.update.isPending;

  const check = async (s: AddinSource) => {
    setError(null);
    guard.changed();
    try {
      setChecked(await a.check.mutateAsync({ source: s, of }));
      setSource(s);
    } catch (e) {
      setError(e);
    }
  };
  const save = async () => {
    if (!source || !checked) return;
    setError(null);
    try {
      if (of) await a.update.mutateAsync({ addin: of, changes: source });
      else await a.deploy.mutateAsync({ source, trusted, assignment });
      guard.clean();
      onDone(checked.name);
    } catch (e) {
      setError(e);
    }
  };
  const where = (error as { field?: string } | null)?.field;
  const inManifest = (error as { code?: string } | null)?.code === 'manifest_invalid' && !!where && where !== 'manifest';
  return (
    <Modal
      open
      width={640}
      title={of ? t('addins.updateTitle', { name: of.name }) : t('addins.deploy')}
      onCancel={guard.close}
      footer={
        <Space wrap>
          {checked && (
            <Button
              disabled={busy}
              onClick={() => {
                setChecked(undefined);
                setError(null);
              }}
            >
              {t('common.back')}
            </Button>
          )}
          <Button onClick={guard.close}>{t('home.cancel')}</Button>
          {checked ? (
            <Button type="primary" loading={busy} disabled={!of && nobody(assignment)} onClick={() => void save()}>
              {t(of ? 'addins.update' : 'addins.deployNow')}
            </Button>
          ) : (
            from === 'URL' && (
              <Button type="primary" loading={busy} disabled={!url.trim()} onClick={() => void check({ manifestUrl: url.trim() })}>
                {t('addins.check')}
              </Button>
            )
          )}
        </Space>
      }
    >
      <Space orientation="vertical" className="ba-full" size="middle">
        {error != null && (
          <Alert role="alert" type="error" showIcon title={errorText(t, error)} description={inManifest ? t('addins.manifestField', { field: where }) : undefined} />
        )}
        {!checked && (
          <>
            <Radio.Group className="ba-vertical" aria-label={t('addins.from')} value={from} onChange={(e) => setFrom(e.target.value as 'FILE' | 'URL')}>
              <Radio value="FILE">{t('addins.fromFile')}</Radio>
              <Radio value="URL">{t('addins.fromUrl')}</Radio>
            </Radio.Group>
            {from === 'FILE' ? (
              <Upload
                accept=".json,application/json"
                maxCount={1}
                showUploadList={false}
                disabled={busy}
                beforeUpload={(file) => {
                  void readManifest(file).then((manifest) => check({ manifest }), setError);
                  return false;
                }}
              >
                <Button icon={<UploadOutlined />} loading={busy}>
                  {t('addins.choose')}
                </Button>
              </Upload>
            ) : (
              <Input
                type="url"
                aria-label={t('addins.url')}
                maxLength={2000}
                value={url}
                onChange={(e) => {
                  guard.changed();
                  setUrl(e.target.value);
                }}
                onPressEnter={() => url.trim() && !busy && void check({ manifestUrl: url.trim() })}
              />
            )}
            <Typography.Text type="secondary">{t('addins.manifestHelp', { max: MAX_MANIFEST / 1024 })}</Typography.Text>
          </>
        )}
        {checked && (
          <>
            <Typography.Title level={3} className="ba-h3">
              {checked.name}
            </Typography.Title>
            <AddinFacts addin={checked} before={of} />
            {!of && (
              <>
                <TrustedSwitch value={trusted} onChange={setTrusted} />
                <AssignmentEditor me={me} value={assignment} onChange={setAssignment} />
                {assignment.mode === 'DEPLOYED' && <Alert role="status" type="info" showIcon title={t('addins.consent')} />}
              </>
            )}
          </>
        )}
      </Space>
    </Modal>
  );
}

function TrustedSwitch({ value, onChange, loading, disabled }: { value: boolean; onChange: (v: boolean) => void; loading?: boolean; disabled?: boolean }) {
  const { t } = useTranslation();
  return (
    <div>
      <Space>
        <Switch aria-label={t('addins.trusted')} checked={value} loading={loading} disabled={disabled} onChange={onChange} />
        <span>{t('addins.trusted')}</span>
      </Space>
      <div>
        <Typography.Text type="secondary">{t('addins.trustedHelp')}</Typography.Text>
      </div>
    </div>
  );
}

function AddinPanel({ me, addin, onClose }: { me: Me; addin: Addin; onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const a = useAddins('', null);
  const guard = useDiscardGuard(onClose);
  const [assignment, setAssignment] = useState<AssignmentChoice>();
  const [updating, setUpdating] = useState(false);
  const shown = assignment ?? choiceOf(addin);
  const busy = a.update.isPending || a.remove.isPending;
  const change = (changes: Parameters<typeof a.update.mutateAsync>[0]['changes']) =>
    a.update.mutateAsync({ addin, changes }).then(
      () => {
        void message.success(t('common.saved'));
        return true;
      },
      (e: unknown) => {
        void message.error(errorText(t, e));
        return false;
      },
    );
  return (
    <Drawer open size={640} title={addin.name} onClose={guard.close}>
      <div className="ba-command-row">
        <Space wrap className="ba-commands">
          <Button icon={<UploadOutlined />} disabled={busy} onClick={() => setUpdating(true)}>
            {t('addins.update')}
          </Button>
          <Popconfirm
            title={t('addins.removeTitle', { name: addin.name })}
            description={t('addins.removeBody')}
            okText={t('addins.remove')}
            okButtonProps={{ danger: true }}
            cancelText={t('home.cancel')}
            onConfirm={() =>
              a.remove.mutateAsync(addin.id).then(
                () => {
                  void message.success(t('addins.removed', { name: addin.name }));
                  guard.done();
                },
                (e: unknown) => void message.error(errorText(t, e)),
              )
            }
          >
            <Button danger icon={<DeleteOutlined />} disabled={busy}>
              {t('addins.remove')}
            </Button>
          </Popconfirm>
        </Space>
      </div>
      <Space orientation="vertical" className="ba-full" size="middle">
        <AddinFacts addin={addin} />
        <Facts>
          <Fact label={t('addins.source')}>{addin.manifestUrl ?? t('addins.fromFile')}</Fact>
          {addin.installs !== null && <Fact label={t('addins.installs')}>{addin.installs}</Fact>}
          {addin.updatedAt && <Fact label={t('addins.updatedAt')}>{formatDateTime(addin.updatedAt, me.locale, me.timeZone)}</Fact>}
        </Facts>
        <Space>
          <Switch aria-label={t('addins.enabled')} checked={addin.enabled} disabled={busy} onChange={(enabled) => void change({ enabled })} />
          <span>{t('addins.enabled')}</span>
        </Space>
        <TrustedSwitch value={addin.trusted} disabled={busy} onChange={(trusted) => void change({ trusted })} />
        <Typography.Title level={3} className="ba-h3">
          {t('addins.col.assigned')}
        </Typography.Title>
        <AssignmentEditor
          me={me}
          addin={addin}
          value={shown}
          onChange={(v) => {
            guard.changed();
            setAssignment(v);
          }}
        />
        <Button
          type="primary"
          disabled={!assignment || nobody(assignment) || busy}
          loading={a.update.isPending && !!assignment}
          onClick={() =>
            void change({ assignment }).then((ok) => {
              if (!ok) return;
              guard.clean();
              setAssignment(undefined);
            })
          }
        >
          {t('common.save')}
        </Button>
      </Space>
      {updating && (
        <AddinWizard
          me={me}
          of={addin}
          onClose={() => setUpdating(false)}
          onDone={(name) => {
            setUpdating(false);
            void message.success(t('addins.updated', { name }));
          }}
        />
      )}
    </Drawer>
  );
}
