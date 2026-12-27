import { useState } from 'react';
import { Alert, App, Button, Drawer, Input, Radio, Space, Spin, Switch, Table, Tag, Typography } from 'antd';
import { DeleteOutlined, PlusOutlined } from '@ant-design/icons';
import { useTranslation } from 'react-i18next';
import { useAddins, type Addin } from '../../api/addins';
import { can, type Me } from '../../api/me';
import { Fact, Facts } from '../../components/Facts';
import { errorText } from '../../components/Gated';
import { GroupsSelect } from '../../components/GroupsSelect';
import { ErrorView } from '../../components/Pages';
import { SourceState } from '../../components/SourceState';
import { UserPicker, type UserOption } from '../../components/UserPicker';
import { formatDateTime } from '../../lib/format';
import { readManifest } from '../../lib/addinManifest';

interface Audience {
  mode: string;
  users: UserOption[];
  groups: UserOption[];
}

const everyone: Audience = { mode: 'EVERYONE', users: [], groups: [] };
const body = (a: Audience) => ({ mode: a.mode, users: a.mode === 'SPECIFIC' ? a.users.map((u) => u.value) : [], groups: a.mode === 'SPECIFIC' ? a.groups.map((g) => g.value) : [] });
const empty = (a: Audience) => a.mode === 'SPECIFIC' && a.users.length + a.groups.length === 0;
const audienceOf = (a: Addin): Audience => ({
  mode: a.assignment?.mode ?? 'EVERYONE',
  users: (a.assignment?.users ?? []).map((p) => ({ value: p.id, label: p.displayName ?? p.id })),
  groups: (a.assignment?.groups ?? []).map((p) => ({ value: p.id, label: p.displayName ?? p.id })),
});

/** Add-ins of the organization (docs/11 M-203, M-204): deploy from a manifest, choose who gets them, update and remove. */
export function AddinsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { list } = useAddins();
  const [openId, setOpenId] = useState<string>();
  const [deploying, setDeploying] = useState(false);
  if (list.isPending) return <Spin />;
  if (list.isError) return <ErrorView error={list.error} onRetry={() => void list.refetch()} />;
  const items = list.data.value?.items ?? [];
  const open = items.find((a) => a.id === openId);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t('nav.settings.addins')}
      </Typography.Title>
      <Typography.Paragraph>{t('addins.intro')}</Typography.Paragraph>
      {!list.data.ok ? (
        list.data.code === 'addins_disabled' ? (
          <Alert type="info" showIcon title={t('error.addins_disabled')} />
        ) : (
          <SourceState result={list.data} systemName={t('systems.OFFICE')} onRetry={() => void list.refetch()} />
        )
      ) : (
        <>
          <div className="ba-command-row">
            <Space wrap className="ba-toolbar ba-commands">
              <Button type="text" icon={<PlusOutlined />} onClick={() => setDeploying(true)}>
                {t('addins.deploy')}
              </Button>
            </Space>
          </div>
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('nav.settings.addins')}>
            <Table<Addin>
              rowKey="id"
              dataSource={items}
              pagination={false}
              locale={{ emptyText: t('addins.empty') }}
              columns={[
                {
                  title: t('addins.name'),
                  key: 'name',
                  render: (_, a) => (
                    <Button type="link" className="ba-link-cell" onClick={() => setOpenId(a.id)}>
                      {a.name}
                    </Button>
                  ),
                },
                { title: t('addins.publisher'), dataIndex: 'publisher' },
                { title: t('addins.hosts'), key: 'hosts', render: (_, a) => (a.hosts ?? []).map((h) => t(`addins.host.${h}`, { defaultValue: h })).join(', ') },
                { title: t('addins.audience'), key: 'audience', render: (_, a) => <AudienceText addin={a} /> },
                { title: t('addins.status'), key: 'status', render: (_, a) => (a.enabled ? <Tag color="success">{t('addins.on')}</Tag> : <Tag>{t('addins.off')}</Tag>) },
              ]}
            />
          </div>
        </>
      )}
      {deploying && <DeployDrawer me={me} onClose={() => setDeploying(false)} />}
      {open && <AddinDrawer key={open.etag} me={me} addin={open} onClose={() => setOpenId(undefined)} />}
    </div>
  );
}

function AudienceText({ addin }: { addin: Addin }) {
  const { t } = useTranslation();
  const a = audienceOf(addin);
  return a.mode === 'SPECIFIC' ? t('addins.specificCount', { users: a.users.length, groups: a.groups.length }) : t('addins.everyone');
}

function AudienceFields({ me, value, onChange }: { me: Me; value: Audience; onChange: (a: Audience) => void }) {
  const { t } = useTranslation();
  // People and groups are searched at BlueID, which not every BlueOffice admin may do.
  const canPick = can(me, 'UsersRead') && can(me, 'GroupsRead');
  return (
    <Space orientation="vertical" className="ba-full">
      <Radio.Group
        aria-label={t('addins.audience')}
        value={value.mode}
        onChange={(e) => onChange({ ...value, mode: e.target.value as string })}
        options={[
          { value: 'EVERYONE', label: t('addins.everyone') },
          { value: 'SPECIFIC', label: t('addins.specific'), disabled: !canPick },
        ]}
      />
      {!canPick && <Typography.Text type="secondary">{t('addins.cannotPick')}</Typography.Text>}
      {value.mode === 'SPECIFIC' && canPick && (
        <>
          <Typography.Text strong>{t('addins.users')}</Typography.Text>
          <UserPicker
            multiple
            label={t('addins.users')}
            value={value.users.map((u) => u.value)}
            labels={value.users}
            onChange={() => undefined}
            onChangeOptions={(users) => onChange({ ...value, users })}
          />
          <Typography.Text strong>{t('addins.groups')}</Typography.Text>
          <GroupsSelect aria-label={t('addins.groups')} value={value.groups} onChange={(groups) => onChange({ ...value, groups: groups.map((g) => ({ value: g.value, label: g.label })) })} />
        </>
      )}
      <Typography.Text type="secondary">{t('addins.audienceHelp')}</Typography.Text>
    </Space>
  );
}

function ManifestFile({ label, onText }: { label: string; onText: (text: string | undefined) => void }) {
  return (
    <label className="ba-vertical">
      <Typography.Text strong>{label}</Typography.Text>
      <input
        type="file"
        accept=".json,application/json"
        onChange={(e) => {
          const file = e.target.files?.[0];
          if (file) void file.text().then(onText);
          else onText(undefined);
        }}
      />
    </label>
  );
}

/** The manifest from a file or, as in the Microsoft 365 admin center, from an address on the web. */
function ManifestInput({ label, onText }: { label: string; onText: (text: string | undefined) => void }) {
  const { t } = useTranslation();
  const { read } = useAddins();
  const [source, setSource] = useState('FILE');
  const [url, setUrl] = useState('');
  const start = (next: string) => {
    setSource(next);
    read.reset();
    onText(undefined);
  };
  return (
    <Space orientation="vertical" className="ba-full">
      <Radio.Group
        aria-label={t('addins.source')}
        value={source}
        onChange={(e) => start(e.target.value as string)}
        options={[
          { value: 'FILE', label: t('addins.fromFile') },
          { value: 'URL', label: t('addins.fromUrl') },
        ]}
      />
      {source === 'FILE' ? (
        <ManifestFile label={label} onText={onText} />
      ) : (
        <>
          <Space.Compact className="ba-full">
            <Input
              aria-label={t('addins.url')}
              maxLength={2000}
              value={url}
              disabled={read.isPending}
              onChange={(e) => {
                setUrl(e.target.value);
                read.reset();
                onText(undefined);
              }}
              onPressEnter={() => url.trim() && read.mutate(url, { onSuccess: (r) => onText(r.manifest) })}
            />
            <Button loading={read.isPending} disabled={!url.trim()} onClick={() => read.mutate(url, { onSuccess: (r) => onText(r.manifest) })}>
              {t('addins.readUrl')}
            </Button>
          </Space.Compact>
          <Typography.Text type="secondary">{t('addins.urlHelp')}</Typography.Text>
          {read.isError && <Alert type="error" showIcon title={errorText(t, read.error)} />}
          {read.isSuccess && <Alert type="success" showIcon title={t('addins.urlRead')} />}
        </>
      )}
    </Space>
  );
}

/** Permissions and outside servers: what an admin decides on. */
function Access({ permissions, origins }: { permissions: string[]; origins: string[] }) {
  const { t } = useTranslation();
  return (
    <>
      <Fact wide label={t('addins.permissions')}>
        {permissions.length ? permissions.map((p) => <div key={p}>{p}</div>) : t('common.none')}
      </Fact>
      <Fact wide label={t('addins.origins')}>
        {origins.length ? origins.map((o) => <div key={o}>{o}</div>) : t('common.none')}
      </Fact>
    </>
  );
}

function Trusted({ value, onChange }: { value: boolean; onChange: (v: boolean) => void }) {
  const { t } = useTranslation();
  return (
    <Space orientation="vertical" className="ba-full">
      <Space align="start">
        <Switch aria-label={t('addins.trusted')} checked={value} onChange={onChange} />
        <span>{t('addins.trusted')}</span>
      </Space>
      {value ? <Alert type="warning" showIcon title={t('addins.trustedWarning')} /> : <Typography.Text type="secondary">{t('addins.trustedHelp')}</Typography.Text>}
    </Space>
  );
}

function DeployDrawer({ me, onClose }: { me: Me; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const { deploy } = useAddins();
  const [manifest, setManifest] = useState<string>();
  const [audience, setAudience] = useState(everyone);
  const [trusted, setTrusted] = useState(false);
  const summary = manifest === undefined ? null : readManifest(manifest, i18n.language);
  const run = () =>
    deploy.mutateAsync({ manifest: manifest!, trusted, assignment: body(audience) }).then(
      (a) => {
        void message.success(t('addins.deployed', { name: a.name }));
        onClose();
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  return (
    <Drawer
      open
      size={640}
      title={t('addins.deploy')}
      onClose={onClose}
      footer={
        <Space>
          <Button type="primary" disabled={!summary || empty(audience)} loading={deploy.isPending} onClick={() => void run()}>
            {t('addins.run')}
          </Button>
          <Button onClick={onClose}>{t('home.cancel')}</Button>
        </Space>
      }
    >
      <Space orientation="vertical" className="ba-full" size="large">
        <ManifestInput label={t('addins.file')} onText={setManifest} />
        {manifest !== undefined && !summary && <Alert type="error" showIcon title={t('error.manifest_invalid')} />}
        {summary && (
          <Facts>
            <Fact label={t('addins.name')}>{summary.name}</Fact>
            <Fact label={t('addins.version')}>{summary.version || t('common.none')}</Fact>
            <Fact wide label={t('addins.id')}>{summary.id}</Fact>
            <Access permissions={summary.permissions} origins={summary.allowedOrigins} />
          </Facts>
        )}
        <div>
          <Typography.Title level={3} className="ba-h3">
            {t('addins.audience')}
          </Typography.Title>
          <AudienceFields me={me} value={audience} onChange={setAudience} />
        </div>
        <Trusted value={trusted} onChange={setTrusted} />
      </Space>
    </Drawer>
  );
}

function AddinDrawer({ me, addin, onClose }: { me: Me; addin: Addin; onClose: () => void }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const { update, remove } = useAddins();
  const [audience, setAudience] = useState(() => audienceOf(addin));
  const [trusted, setTrusted] = useState(addin.trusted);
  const [enabled, setEnabled] = useState(addin.enabled);
  const [manifest, setManifest] = useState<string>();
  const moved = JSON.stringify(body(audience)) !== JSON.stringify(body(audienceOf(addin)));
  const changed = moved || trusted !== addin.trusted || enabled !== addin.enabled || manifest !== undefined;
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const save = () =>
    update
      .mutateAsync({
        addin,
        change: {
          ...(manifest !== undefined && { manifest }),
          ...(enabled !== addin.enabled && { enabled }),
          ...(trusted !== addin.trusted && { trusted }),
          ...(moved && { assignment: body(audience) }),
        },
      })
      .then(() => void message.success(t('common.saved')), fail);
  return (
    <Drawer
      open
      size={640}
      title={addin.name}
      onClose={onClose}
      footer={
        <Button type="primary" disabled={!changed || empty(audience)} loading={update.isPending} onClick={() => void save()}>
          {t('addins.update')}
        </Button>
      }
    >
      <Space orientation="vertical" className="ba-full" size="large">
        <div className="ba-command-row">
          <Space wrap className="ba-commands">
            <Button
              danger
              icon={<DeleteOutlined />}
              onClick={() =>
                modal.confirm({
                  title: t('addins.removeTitle', { name: addin.name }),
                  content: t('addins.removeBody'),
                  okText: t('addins.remove'),
                  okButtonProps: { danger: true },
                  cancelText: t('home.cancel'),
                  onOk: () => remove.mutateAsync(addin).then(onClose, fail),
                })
              }
            >
              {t('addins.remove')}
            </Button>
          </Space>
        </div>
        <Facts>
          <Fact label={t('addins.publisher')}>{addin.publisher ?? t('common.none')}</Fact>
          <Fact label={t('addins.version')}>{addin.version ?? t('common.none')}</Fact>
          {addin.updatedAt && <Fact label={t('addins.updatedAt')}>{formatDateTime(addin.updatedAt, me.locale, me.timeZone)}</Fact>}
          <Fact label={t('addins.id')}>{addin.id}</Fact>
          {addin.description && <Fact wide label={t('addins.description')}>{addin.description}</Fact>}
          <Access permissions={addin.permissions ?? []} origins={addin.allowedOrigins ?? []} />
        </Facts>
        <Space align="start">
          <Switch aria-label={t('addins.enabled')} checked={enabled} onChange={setEnabled} />
          <span>{t('addins.enabled')}</span>
        </Space>
        <div>
          <Typography.Title level={3} className="ba-h3">
            {t('addins.audience')}
          </Typography.Title>
          <AudienceFields me={me} value={audience} onChange={setAudience} />
        </div>
        <Trusted value={trusted} onChange={setTrusted} />
        <div>
          <Typography.Title level={3} className="ba-h3">
            {t('addins.newVersionTitle')}
          </Typography.Title>
          <ManifestInput label={t('addins.newVersion')} onText={setManifest} />
        </div>
      </Space>
    </Drawer>
  );
}
