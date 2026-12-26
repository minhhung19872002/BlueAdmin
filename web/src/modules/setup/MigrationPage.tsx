import { useEffect, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import type { Dayjs } from "dayjs";
import {
  Alert,
  App,
  Button,
  Checkbox,
  DatePicker,
  Drawer,
  Form,
  Input,
  Modal,
  Radio,
  Select,
  Space,
  Table,
  Segmented,
  Tag,
  Typography,
  Upload,
} from "antd";
import { Facts } from "../../components/Facts";
import { PlusOutlined, UploadOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { readCsvText } from "../../lib/csvInput";
import { isAfterToday, pickedDayEnd, pickedDayStart, toPicker } from "../../lib/pickedDay";
import { ApiError, http, signInUrl } from "../../api/client";
import {
  errorsCsvUrl,
  parsePeople,
  useMigration,
  useMigrationBatch,
  workloads,
  type ConnectionValues,
  type MigrationBatch,
  type MigrationConnection,
  type MigrationKind,
  type MigrationOverview,
  type MigrationPerson,
  type Workload,
} from "../../api/migration";
import { useKeptForm } from "../../components/KeptForm";
import { ExportLink } from "../../components/ExportButton";
import { Loaded } from "../../components/Loaded";
import { showRefused } from "../../lib/refusedField";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";

const statusColor: Record<string, string> = {
  DONE: "success",
  PARTIAL: "warning",
  FAILED: "error",
  RUNNING: "processing",
  QUEUED: "processing",
  CANCELLED: "default",
  NOT_STARTED: "default",
};


/**
 * Data migration (admin center Setup › Migrations; BlueMail P-MAIL-13): connections to Microsoft 365 or Google Workspace,
 * and batches of people whose mail, calendar, contacts, rules and signatures BlueMail copies over. Secrets go to BlueMail only.
 */
export function MigrationPage() {
  const { t } = useTranslation();
  const { day, moment: when } = useWhen();
  const { message, modal } = App.useApp();
  const m = useMigration();
  const data = m.overview.data;
  const connections = data?.connections.value?.items ?? [];
  const [cursors, setCursors] = useState<string[]>([]);
  const cursor = cursors.length > 0 ? cursors[cursors.length - 1] : null;
  // The page of batches on screen; the first one is the overview itself. While a batch runs, look again: its status moves on its own.
  const list = useQuery({
    queryKey: cursor === null ? ["migration"] : ["migration", "page", cursor],
    queryFn: ({ signal }) =>
      http.get<MigrationOverview>(
        `/api/migration${cursor === null ? "" : `?cursor=${encodeURIComponent(cursor)}`}`,
        signal,
      ),
    refetchInterval: (q) =>
      q.state.data?.batches.value?.items.some((b) => b.status === "RUNNING")
        ? 10_000
        : false,
  });
  const batchSource = list.data?.batches;
  const batches = batchSource?.value?.items ?? [];
  // A connection asks for a fresh sign-in when it is saved: the form that was open opens again, without its secret or key.
  const draft = useKeptForm<KeptConnection>("migration-connection");
  const [resume, setResume] = useState(draft.kept);
  const [picked, setPicked] = useState<MigrationConnection | "new" | null>(null);
  const editing =
    picked ??
    (resume && (resume.id === null ? "new" : (connections.find((c) => c.id === resume.id) ?? null)));
  const setEditing = (c: MigrationConnection | "new" | null) => {
    setResume(undefined);
    setPicked(c);
  };
  const [checking, setChecking] = useState<MigrationConnection | null>(null);
  const [addingBatch, setAddingBatch] = useState(false);
  const [openBatch, setOpenBatch] = useState<string | null>(null);
  const [view, setView] = useState<"batches" | "connections">(draft.kept ? "connections" : "batches");

  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === "reauth_required")
      window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };

  const removeConnection = (c: MigrationConnection) =>
    modal.confirm({
      title: t("migration.deleteConnectionTitle", { name: c.name }),
      content: t("migration.deleteConnectionBody"),
      okText: t("common.delete"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () => m.removeConnection.mutateAsync(c.id).catch(fail),
    });

  const forgetSecret = (c: MigrationConnection) =>
    modal.confirm({
      title: t("migration.forgetSecretTitle", { name: c.name }),
      content: t("migration.forgetSecretBody"),
      okText: t("migration.forgetSecret"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () => m.forgetSecret.mutateAsync(c.id).catch(fail),
    });

  const checkResult = (c: MigrationConnection) => {
    if (!c.check) return <Tag>{t("migration.notChecked")}</Tag>;
    if (!c.check.signedIn)
      return (
        <Tag color="error">
          {t(`error.${c.check.signInError ?? "migration_connection_failed"}`, {
            defaultValue: c.check.signInError ?? "",
          })}
        </Tag>
      );
    return <Tag color="success">{t("migration.signedIn")}</Tag>;
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.setup.migration")}
      </Typography.Title>
      <Typography.Paragraph>{t("migration.help")}</Typography.Paragraph>
      {data && !data.connections.ok && (
        <SourceState
          result={data.connections}
          systemName={t("systems.MAIL")}
          onRetry={() => void m.overview.refetch()}
        />
      )}
      {view === "batches" &&
        batchSource &&
        !batchSource.ok &&
        data?.connections.ok !== false && (
          <SourceState
            result={batchSource}
            systemName={t("systems.MAIL")}
            onRetry={() => void list.refetch()}
          />
        )}
      {/* A segmented switch rather than tabs: antd's tab overflow button breaks the tablist role on a phone. */}
      <Segmented
        className="ba-toolbar ba-pivot"
        value={view}
        onChange={(v) => setView(v as "batches" | "connections")}
        options={[
          { value: "batches", label: t("migration.batches") },
          { value: "connections", label: t("migration.connections") },
        ]}
      />
      {view === "batches" && (
        <Space orientation="vertical" className="ba-full">
          <Space className="ba-toolbar ba-commands" wrap>
            <Button
              type="primary"
              icon={<PlusOutlined />}
              disabled={connections.length === 0}
              onClick={() => setAddingBatch(true)}
            >
              {t("migration.addBatch")}
            </Button>
            {connections.length === 0 && data?.connections.ok && (
              <Typography.Text type="secondary">
                {t("migration.needConnection")}
              </Typography.Text>
            )}
          </Space>
          <Loaded query={list}>
          {(!batchSource || batchSource.ok) && (
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("migration.batches")}
          >
            <Table<MigrationBatch>
              rowKey="id"
              loading={list.isPending}
              dataSource={batches}
              pagination={false}
              locale={{ emptyText: t("migration.noBatches") }}
              columns={[
                {
                  title: t("migration.col.name"),
                  key: "name",
                  render: (_, b) => (
                    <Button type="link" onClick={() => setOpenBatch(b.id)}>
                      {b.name}
                    </Button>
                  ),
                },
                {
                  title: t("migration.col.source"),
                  dataIndex: "kind",
                  render: (k: MigrationKind) => t(`migration.kind.${k}`),
                },
                {
                  title: t("migration.col.status"),
                  dataIndex: "status",
                  render: (s: string) => (
                    <Tag color={statusColor[s]}>
                      {t(`migration.status.${s}`, { defaultValue: s })}
                    </Tag>
                  ),
                },
                {
                  title: t("migration.col.people"),
                  key: "people",
                  render: (_, b) =>
                    t("migration.peopleDone", {
                      done: b.counts.done,
                      total: b.counts.users,
                    }),
                },
                {
                  title: t("migration.col.lastRun"),
                  dataIndex: "lastRunAt",
                  render: when,
                },
              ]}
            />
          </div>
          )}
          </Loaded>
          {(cursor !== null || list.data?.nextCursor) && (
            <Space>
              <Button
                disabled={cursor === null}
                onClick={() => setCursors(cursors.slice(0, -1))}
              >
                {t("common.previous")}
              </Button>
              <Button
                disabled={!list.data?.nextCursor}
                onClick={() => setCursors([...cursors, list.data!.nextCursor!])}
              >
                {t("common.next")}
              </Button>
            </Space>
          )}
        </Space>
      )}
      {view === "connections" && (
        <Space orientation="vertical" className="ba-full">
          <Space className="ba-toolbar ba-commands" wrap>
            <Button
              type="primary"
              icon={<PlusOutlined />}
              onClick={() => setEditing("new")}
            >
              {t("migration.addConnection")}
            </Button>
          </Space>
          <Loaded query={m.overview}>
          {(!data || data.connections.ok) && (
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("migration.connections")}
          >
            <Table<MigrationConnection>
              rowKey="id"
              loading={m.overview.isPending}
              dataSource={connections}
              pagination={false}
              locale={{ emptyText: t("migration.noConnections") }}
              columns={[
                { title: t("migration.col.name"), dataIndex: "name" },
                {
                  title: t("migration.col.source"),
                  dataIndex: "kind",
                  render: (k: MigrationKind) => t(`migration.kind.${k}`),
                },
                {
                  title: t("migration.col.secret"),
                  key: "secret",
                  render: (_, c) =>
                    c.hasSecret ? (
                      <Space wrap>
                        <Tag color="success">{t("migration.secretKept")}</Tag>
                        {c.secretExpiresAt &&
                          t("migration.secretExpires", {
                            date: day(c.secretExpiresAt),
                          })}
                      </Space>
                    ) : (
                      <Tag color="warning">{t("migration.noSecret")}</Tag>
                    ),
                },
                {
                  title: t("migration.col.check"),
                  key: "check",
                  render: (_, c) => checkResult(c),
                },
                {
                  key: "actions",
                  render: (_, c) => (
                    <Space wrap>
                      <Button
                        size="small"
                        disabled={!c.hasSecret}
                        onClick={() => setChecking(c)}
                      >
                        {t("migration.check")}
                      </Button>
                      <Button size="small" onClick={() => setEditing(c)}>
                        {t("common.edit")}
                      </Button>
                      {c.hasSecret && (
                        <Button size="small" onClick={() => forgetSecret(c)}>
                          {t("migration.forgetSecret")}
                        </Button>
                      )}
                      <Button
                        size="small"
                        danger
                        onClick={() => removeConnection(c)}
                      >
                        {t("common.delete")}
                      </Button>
                    </Space>
                  ),
                },
              ]}
            />
          </div>
          )}
          </Loaded>
        </Space>
      )}
      {editing && (
        <ConnectionModal
          connection={editing === "new" ? null : editing}
          kept={picked ? undefined : resume?.values}
          notice={picked ? null : draft.notice}
          onClose={() => setEditing(null)}
          onSave={async (v, refused) => {
            try {
              if (editing === "new") await m.createConnection.mutateAsync(v);
              else
                await m.updateConnection.mutateAsync({
                  id: editing.id,
                  etag: editing.etag,
                  changes: v,
                });
              void message.success(
                t("migration.connectionSaved", {
                  name: v.name ?? (editing === "new" ? "" : editing.name),
                }),
              );
              setEditing(null);
            } catch (e) {
              if (e instanceof ApiError && e.code === "reauth_required") {
                // Named one by one: the secret and the key never leave the form.
                const { kind, name, directoryId, clientId, secretExpiresAt } = v;
                draft.keep(
                  { id: editing === "new" ? null : editing.id, values: { kind, name, directoryId, clientId, secretExpiresAt } },
                  !!v.secret || !!v.serviceAccountKey,
                );
              }
              if (!refused(e)) fail(e);
            }
          }}
        />
      )}
      {checking && (
        <CheckModal
          connection={checking}
          onClose={() => setChecking(null)}
          run={(testAddress) =>
            m.check.mutateAsync({ id: checking.id, testAddress })
          }
          onError={fail}
        />
      )}
      {addingBatch && (
        <BatchModal
          connections={connections}
          onClose={() => setAddingBatch(false)}
          onSave={async (v, refused) => {
            try {
              const r = await m.createBatch.mutateAsync(v);
              void message.success(t("migration.batchAdded", { name: v.name }));
              setAddingBatch(false);
              setCursors([]);
              setOpenBatch(r.batch.id);
            } catch (e) {
              if (!refused(e)) fail(e);
            }
          }}
        />
      )}
      <BatchDrawer
        batchId={openBatch}
        onClose={() => setOpenBatch(null)}
        onRun={async (id) => {
          try {
            const r = await m.run.mutateAsync(id);
            void message.success(
              t("migration.runStarted", {
                started: r.started,
                busy: r.busy.length,
              }),
            );
          } catch (e) {
            fail(e);
          }
        }}
        onCancel={(id) =>
          modal.confirm({
            title: t("migration.cancelTitle"),
            content: t("migration.cancelBody"),
            okText: t("migration.cancelRun"),
            okButtonProps: { danger: true },
            cancelText: t("home.cancel"),
            onOk: () =>
              m.cancel
                .mutateAsync(id)
                .then(
                  (n) =>
                    void message.success(
                      t("migration.cancelled", { count: n }),
                    ),
                )
                .catch(fail),
          })
        }
        onDelete={(b) =>
          modal.confirm({
            title: t("migration.deleteBatchTitle", { name: b.name }),
            content: t("migration.deleteBatchBody"),
            okText: t("common.delete"),
            okButtonProps: { danger: true },
            cancelText: t("home.cancel"),
            onOk: () =>
              m.removeBatch
                .mutateAsync(b.id)
                .then(() => {
                  void message.success(
                    t("migration.batchDeleted", { name: b.name }),
                  );
                  setOpenBatch(null);
                })
                .catch(fail),
          })
        }
      />
    </div>
  );
}

/** What is kept of the connection form; id null = a new connection. */
interface KeptConnection {
  id: string | null;
  values: Omit<ConnectionValues, "secret" | "serviceAccountKey">;
}

function ConnectionModal({
  connection,
  kept,
  notice,
  onClose,
  onSave,
}: {
  connection: MigrationConnection | null;
  kept?: KeptConnection["values"];
  notice: ReactNode;
  onClose: () => void;
  /** `refused` shows an error under its field; false when it names none of the form's. */
  onSave: (v: ConnectionValues, refused: (e: unknown) => boolean) => Promise<void>;
}) {
  const { t } = useTranslation();
  const { timeZone } = useWhen();
  const [form] = Form.useForm<ConnectionValues & { expires?: Dayjs | null }>();
  const guard = useDiscardGuard(onClose);
  const { changed } = guard;
  // What came back after a fresh sign-in is not saved yet.
  useEffect(() => {
    if (kept) changed();
  }, [kept, changed]);
  const [saving, setSaving] = useState(false);
  const kind: MigrationKind =
    Form.useWatch("kind", form) ?? kept?.kind ?? connection?.kind ?? "M365";
  const isNew = connection === null;

  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    const out: ConnectionValues = {};
    const put = (k: keyof ConnectionValues, x: string | null | undefined) => {
      const s = typeof x === "string" ? x.trim() : x;
      // On edit only what changed is sent; an empty secret keeps the stored one.
      if (s === "" || s === undefined) return;
      if (!isNew && (connection as unknown as Record<string, unknown>)[k] === s)
        return;
      (out as Record<string, unknown>)[k] = s;
    };
    if (isNew) out.kind = kind;
    put("name", v.name);
    if (kind === "M365") {
      put("directoryId", v.directoryId);
      put("clientId", v.clientId);
      put("secret", v.secret);
      const exp = pickedDayEnd(v.expires, timeZone, connection?.secretExpiresAt);
      if (exp !== (connection?.secretExpiresAt ?? null) && (isNew ? exp : true))
        out.secretExpiresAt = exp;
    } else put("serviceAccountKey", v.serviceAccountKey);
    if (Object.keys(out).length === 0) return onClose();
    setSaving(true);
    try {
      await onSave(out, (e) => showRefused(form, t, e, { secretExpiresAt: "expires" }));
    } finally {
      setSaving(false);
    }
  };

  return (
    <Modal
      open
      title={
        isNew
          ? t("migration.addConnection")
          : t("migration.editConnection", { name: connection.name })
      }
      okText={t("common.save")}
      cancelText={t("home.cancel")}
      confirmLoading={saving}
      onOk={() => void submit()}
      onCancel={guard.close}
      mask={{ closable: false }}
      destroyOnHidden
    >
      {notice}
      <Typography.Paragraph type="secondary">
        {t(kind === "M365" ? "migration.m365Help" : "migration.googleHelp")}
      </Typography.Paragraph>
      <Form
        form={form}
        layout="vertical"
        onValuesChange={guard.changed}
        initialValues={{
          kind: kept?.kind ?? connection?.kind ?? "M365",
          name: kept?.name ?? connection?.name,
          directoryId: kept?.directoryId ?? connection?.directoryId,
          clientId: kept?.clientId ?? connection?.clientId,
          // null = the admin took the date away; not there = not changed.
          expires: toPicker(kept?.secretExpiresAt === undefined ? connection?.secretExpiresAt : kept.secretExpiresAt, timeZone),
        }}
      >
        {isNew && (
          <Form.Item name="kind" label={t("migration.col.source")}>
            <Radio.Group
              options={(["M365", "GOOGLE"] as const).map((k) => ({
                value: k,
                label: t(`migration.kind.${k}`),
              }))}
            />
          </Form.Item>
        )}
        <Form.Item
          name="name"
          label={t("migration.col.name")}
          rules={[
            {
              required: true,
              whitespace: true,
              max: 100,
              message: t("migration.nameRequired"),
            },
          ]}
        >
          <Input maxLength={100} />
        </Form.Item>
        {kind === "M365" ? (
          <>
            <Form.Item
              name="directoryId"
              label={t("migration.directoryId")}
              rules={[
                {
                  required: true,
                  pattern: /^[0-9a-fA-F-]{36}$/,
                  message: t("migration.guid"),
                },
              ]}
            >
              <Input maxLength={36} autoComplete="off" />
            </Form.Item>
            <Form.Item
              name="clientId"
              label={t("migration.clientId")}
              rules={[
                {
                  required: true,
                  pattern: /^[0-9a-fA-F-]{36}$/,
                  message: t("migration.guid"),
                },
              ]}
            >
              <Input maxLength={36} autoComplete="off" />
            </Form.Item>
            <Form.Item
              name="secret"
              label={t("migration.secret")}
              extra={isNew ? undefined : t("migration.secretKeep")}
              rules={[
                { required: isNew, message: t("migration.secretRequired") },
              ]}
            >
              <Input.Password maxLength={1024} autoComplete="new-password" />
            </Form.Item>
            <Form.Item name="expires" label={t("migration.secretExpiresAt")}>
              <DatePicker showNow={false} />
            </Form.Item>
          </>
        ) : (
          <Form.Item
            name="serviceAccountKey"
            label={t("migration.serviceAccountKey")}
            extra={isNew ? t("migration.keyHelp") : t("migration.secretKeep")}
            rules={[
              { required: isNew, message: t("migration.secretRequired") },
              {
                validator: (_, v: string | undefined) => {
                  if (!v || v.trim() === "") return Promise.resolve();
                  try {
                    JSON.parse(v);
                    return Promise.resolve();
                  } catch {
                    return Promise.reject(new Error(t("migration.keyInvalid")));
                  }
                },
              },
            ]}
          >
            <Input.TextArea rows={5} autoComplete="off" spellCheck={false} />
          </Form.Item>
        )}
      </Form>
    </Modal>
  );
}

function CheckModal({
  connection,
  onClose,
  run,
  onError,
}: {
  connection: MigrationConnection;
  onClose: () => void;
  run: (testAddress: string | null) => Promise<MigrationConnection>;
  onError: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const [address, setAddress] = useState("");
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<MigrationConnection | null>(null);
  const check = result?.check;
  const can = (x: boolean | null) =>
    x === null ? (
      <Tag>{t("migration.notTried")}</Tag>
    ) : x ? (
      <Tag color="success">{t("migration.canRead")}</Tag>
    ) : (
      <Tag color="error">{t("migration.cannotRead")}</Tag>
    );

  return (
    <Modal
      open
      title={t("migration.checkTitle", { name: connection.name })}
      okText={t("migration.check")}
      cancelText={t("common.close")}
      confirmLoading={busy}
      onOk={() => {
        setBusy(true);
        setResult(null);
        run(address.trim() === "" ? null : address.trim())
          .then(setResult, onError)
          .finally(() => setBusy(false));
      }}
      onCancel={onClose}
    >
      <Typography.Paragraph type="secondary">
        {t("migration.checkHelp")}
      </Typography.Paragraph>
      <Form layout="vertical">
        <Form.Item label={t("migration.testAddress")}>
          <Input
            value={address}
            maxLength={320}
            onChange={(e) => setAddress(e.target.value)}
            autoComplete="off"
          />
        </Form.Item>
      </Form>
      {check && (
        <Space orientation="vertical" className="ba-full">
          {check.signedIn ? (
            <Alert type="success" showIcon title={t("migration.signedIn")} />
          ) : (
            <Alert
              type="error"
              showIcon
              title={t(
                `error.${check.signInError ?? "migration_connection_failed"}`,
                {
                  defaultValue: check.signInError ?? "",
                },
              )}
            />
          )}
          {check.detail && (
            <Alert
              type="warning"
              showIcon
              title={t(`error.${check.detail}`, { defaultValue: check.detail })}
            />
          )}
          <Facts
            items={(
              [
                ["users", check.canReadUsers],
                ["mail", check.canReadMail],
                ["calendar", check.canReadCalendar],
                ["contacts", check.canReadContacts],
                ["rules", check.canReadRules],
              ] as const
            ).map(([k, v]) => ({
              key: k,
              label: t(`migration.read.${k}`),
              children: can(v),
            }))}
          />
        </Space>
      )}
    </Modal>
  );
}

function BatchModal({
  connections,
  onClose,
  onSave,
}: {
  connections: MigrationConnection[];
  onClose: () => void;
  onSave: (v: {
    connectionId: string;
    name: string;
    workloads: Workload[];
    users: { source: string; target: string }[];
    start: boolean;
    mailSince: string | null;
  }, refused: (e: unknown) => boolean) => Promise<void>;
}) {
  const { t } = useTranslation();
  const { timeZone } = useWhen();
  const [form] = Form.useForm<{
    connectionId: string;
    name: string;
    workloads: Workload[];
    people: string;
    start: boolean;
    mailSince?: Dayjs | null;
  }>();
  const guard = useDiscardGuard(onClose);
  const [saving, setSaving] = useState(false);
  const people = Form.useWatch("people", form) ?? "";
  const chosen: Workload[] = Form.useWatch("workloads", form) ?? [];
  const parsed = parsePeople(people);

  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    setSaving(true);
    try {
      await onSave({
        connectionId: v.connectionId,
        name: v.name.trim(),
        workloads: v.workloads,
        users: parsePeople(v.people).users,
        start: v.start,
        mailSince:
          v.workloads.includes("MAIL")
            ? pickedDayStart(v.mailSince, timeZone)
            : null,
      }, (e) => showRefused(form, t, e, { users: "people" }));
    } finally {
      setSaving(false);
    }
  };

  return (
    <Modal
      open
      width={640}
      title={t("migration.addBatch")}
      okText={t("migration.addBatch")}
      cancelText={t("home.cancel")}
      confirmLoading={saving}
      onOk={() => void submit()}
      onCancel={guard.close}
      mask={{ closable: false }}
      destroyOnHidden
    >
      <Form
        form={form}
        layout="vertical"
        onValuesChange={guard.changed}
        initialValues={{
          connectionId:
            connections.length === 1 && connections[0].hasSecret
              ? connections[0].id : undefined,
          workloads: ["MAIL", "CALENDAR", "CONTACTS"],
          start: true,
        }}
      >
        <Form.Item
          name="connectionId"
          label={t("migration.connection")}
          rules={[
            { required: true, message: t("migration.connectionRequired") },
          ]}
        >
          <Select
            options={connections.map((c) => ({
              value: c.id,
              label: `${c.name} (${t(`migration.kind.${c.kind}`)})${c.hasSecret ? "" : ` – ${t("migration.noSecret")}`}`,
              disabled: !c.hasSecret,
            }))}
          />
        </Form.Item>
        <Form.Item
          name="name"
          label={t("migration.col.name")}
          rules={[
            {
              required: true,
              whitespace: true,
              max: 100,
              message: t("migration.nameRequired"),
            },
          ]}
        >
          <Input maxLength={100} />
        </Form.Item>
        <Form.Item
          name="workloads"
          label={t("migration.workloads")}
          rules={[
            {
              // A validator, not "required": antd would put aria-required on the checkbox group, which axe refuses.
              validator: (_, v: Workload[] | undefined) =>
                v && v.length > 0
                  ? Promise.resolve()
                  : Promise.reject(new Error(t("migration.workloadsRequired"))),
            },
          ]}
        >
          <Checkbox.Group
            options={workloads.map((w) => ({
              value: w,
              label: t(`migration.workload.${w}`),
            }))}
          />
        </Form.Item>
        {chosen.includes("MAIL") && (
          // BlueMail d84bdf4: only mail received from this day on; calendar, contacts and rules are not limited.
          <Form.Item
            name="mailSince"
            label={t("migration.mailSince")}
            extra={t("migration.mailSinceHelp")}
          >
            <DatePicker showNow={false} disabledDate={(d) => isAfterToday(d, timeZone)} />
          </Form.Item>
        )}
        <Form.Item
          name="people"
          label={t("migration.people")}
          extra={
            parsed.badLines.length > 0
              ? t("migration.badLines", {
                  lines: parsed.badLines.slice(0, 10).join(", "),
                })
              : t("migration.peopleHelp", {
                  count: parsed.users.length,
                  max: 2000,
                })
          }
          rules={[
            {
              validator: (_, v: string | undefined) => {
                const p = parsePeople(v ?? "");
                if (p.users.length === 0)
                  return Promise.reject(
                    new Error(t("migration.peopleRequired")),
                  );
                if (p.badLines.length > 0)
                  return Promise.reject(
                    new Error(
                      t("migration.badLines", {
                        lines: p.badLines.slice(0, 10).join(", "),
                      }),
                    ),
                  );
                if (p.users.length > 2000)
                  return Promise.reject(
                    new Error(t("migration.tooMany", { max: 2000 })),
                  );
                return Promise.resolve();
              },
            },
          ]}
        >
          <Input.TextArea
            rows={6}
            spellCheck={false}
            placeholder={t("migration.peoplePlaceholder")}
          />
        </Form.Item>
        <Upload
          accept=".csv,text/csv"
          maxCount={1}
          showUploadList={false}
          beforeUpload={(file) => {
            void readCsvText(file).then((text) => {
              form.setFieldValue("people", text);
              guard.changed();
              return form.validateFields(["people"]);
            })
            .catch(() => undefined);
            return false;
          }}
        >
          <Button icon={<UploadOutlined />}>{t("migration.uploadCsv")}</Button>
        </Upload>
        <Form.Item name="start" valuePropName="checked">
          <Checkbox>{t("migration.startNow")}</Checkbox>
        </Form.Item>
      </Form>
    </Modal>
  );
}

function BatchDrawer({
  batchId,
  onClose,
  onRun,
  onCancel,
  onDelete,
}: {
  batchId: string | null;
  onClose: () => void;
  onRun: (id: string) => Promise<void>;
  onCancel: (id: string) => void;
  onDelete: (batch: MigrationBatch) => void;
}) {
  const { t } = useTranslation();
  const { day, moment: when } = useWhen();
  const q = useMigrationBatch(batchId);
  const d = q.data;
  const running = d?.batch.status === "RUNNING";
  const [starting, setStarting] = useState(false);

  return (
    <Drawer
      open={batchId !== null}
      onClose={onClose}
      size="large"
      title={d?.batch.name ?? t("migration.batch")}
      loading={batchId !== null && q.isPending}
      destroyOnHidden
    >
      <Loaded query={q} />
      {d && (
        <Space orientation="vertical" className="ba-full" size="middle">
          <Facts
            items={[
              {
                key: "status",
                label: t("migration.col.status"),
                children: (
                  <Tag color={statusColor[d.batch.status]}>
                    {t(`migration.status.${d.batch.status}`, {
                      defaultValue: d.batch.status,
                    })}
                  </Tag>
                ),
              },
              {
                key: "workloads",
                label: t("migration.workloads"),
                children: d.batch.workloads.map((w) => (
                  <Tag key={w}>{t(`migration.workload.${w}`)}</Tag>
                )),
              },
              ...(d.batch.mailSince
                ? [
                    {
                      key: "since",
                      label: t("migration.mailSince"),
                      children: day(d.batch.mailSince),
                    },
                  ]
                : []),
              {
                key: "runs",
                label: t("migration.runs"),
                children: d.batch.runs,
              },
              {
                key: "last",
                label: t("migration.col.lastRun"),
                children: when(d.batch.lastRunAt),
              },
            ]}
          />
          <Space wrap>
            <Button
              type="primary"
              disabled={running}
              loading={starting}
              onClick={() => {
                setStarting(true);
                void onRun(d.batch.id).finally(() => setStarting(false));
              }}
            >
              {d.batch.runs === 0
                ? t("migration.start")
                : t("migration.runAgain")}
            </Button>
            {running && (
              <Button danger onClick={() => onCancel(d.batch.id)}>
                {t("migration.cancelRun")}
              </Button>
            )}
            {!running && (
              <Button danger onClick={() => onDelete(d.batch)}>
                {t("migration.deleteBatch")}
              </Button>
            )}
          </Space>
          {d.batch.runs > 0 && (
            <Typography.Text type="secondary">
              {t("migration.runAgainHelp")}
            </Typography.Text>
          )}
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("migration.people")}
          >
            <Table<MigrationPerson>
              rowKey="sourceAddress"
              size="small"
              pagination={d.users.length > 50 ? { pageSize: 50 } : false}
              dataSource={d.users}
              expandable={{
                rowExpandable: (p) =>
                  p.report !== null &&
                  (Object.keys(p.report.workloads).length > 0 ||
                    p.report.unmappedTotal > 0),
                expandedRowRender: (p) => (
                  <PersonReport batchId={d.batch.id} person={p} />
                ),
              }}
              columns={[
                { title: t("migration.col.from"), dataIndex: "sourceAddress" },
                { title: t("migration.col.to"), dataIndex: "targetEmail" },
                {
                  title: t("migration.col.status"),
                  key: "status",
                  render: (_, p) => (
                    <Space orientation="vertical" size={0}>
                      <Tag color={statusColor[p.status]}>
                        {t(`migration.status.${p.status}`, {
                          defaultValue: p.status,
                        })}
                      </Tag>
                      {p.error && (
                        <Typography.Text type="danger">
                          {t(`error.${p.error}`, { defaultValue: p.error })}
                        </Typography.Text>
                      )}
                    </Space>
                  ),
                },
                {
                  title: t("migration.col.mail"),
                  key: "mail",
                  render: (_, p) =>
                    p.jobId
                      ? t("migration.mailCounts", {
                          imported: p.imported,
                          total: p.total,
                          failed: p.failed,
                        })
                      : "",
                },
              ]}
            />
          </div>
        </Space>
      )}
    </Drawer>
  );
}

function PersonReport({
  batchId,
  person,
}: {
  batchId: string;
  person: MigrationPerson;
}) {
  const { t } = useTranslation();
  const r = person.report!;
  return (
    <Space orientation="vertical" className="ba-full">
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table
        size="small"
        pagination={false}
        rowKey="workload"
        dataSource={Object.entries(r.workloads).map(([workload, x]) => ({
          workload,
          ...x!,
        }))}
        columns={[
          {
            title: t("migration.workloads"),
            dataIndex: "workload",
            render: (w: string) =>
              t(`migration.workload.${w}`, { defaultValue: w }),
          },
          { title: t("migration.col.imported"), dataIndex: "imported" },
          { title: t("migration.col.updated"), dataIndex: "updated" },
          { title: t("migration.col.skipped"), dataIndex: "skipped" },
          { title: t("migration.col.failed"), dataIndex: "failed" },
          {
            title: t("migration.col.note"),
            dataIndex: "error",
            render: (e: string | null) =>
              e ? t(`error.${e}`, { defaultValue: e }) : "",
          },
        ]}
      />
      </div>
      {person.jobId && person.failed > 0 && (
        <ExportLink href={errorsCsvUrl(batchId, person.jobId)}>
          {t("migration.errorsCsv")}
        </ExportLink>
      )}
      {r.unmappedTotal > 0 && (
        <>
          <Typography.Text strong>
            {t("migration.unmapped", { count: r.unmappedTotal })}
          </Typography.Text>
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
          <Table
            size="small"
            pagination={r.unmapped.length > 20 ? { pageSize: 20 } : false}
            rowKey={(x) => `${x.workload}/${x.item}/${x.reason}`}
            dataSource={r.unmapped}
            columns={[
              {
                title: t("migration.workloads"),
                dataIndex: "workload",
                render: (w: string) =>
                  t(`migration.workload.${w}`, { defaultValue: w }),
              },
              { title: t("migration.col.item"), dataIndex: "item" },
              {
                title: t("migration.col.reason"),
                dataIndex: "reason",
                render: (x: string) =>
                  t(`migration.reason.${x}`, { defaultValue: x }),
              },
            ]}
          />
          </div>
        </>
      )}
    </Space>
  );
}
