import { useState, type ReactNode } from "react";
import {
  App,
  Button,
  Card,
  Drawer,
  Form,
  Input,
  Modal,
  Segmented,
  Select,
  Space,
  Spin,
  Switch,
  Table,
  Tag,
  Typography,
} from "antd";
import { PlusOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { useSearchParams } from "react-router-dom";
import {
  type AppAssignment,
  useAppAssignments,
  useAppMutations,
  useIntegratedApps,
  type AppCertificate,
  type OutboundProvisioning,
  type SamlAppChange,
} from "../../api/apps";
import { ApiError, signInUrl } from "../../api/client";
import { useGroups } from "../../api/groups";
import { FittingTabs } from "../../components/FittingTabs";
import { errorText } from "../../components/Gated";
import { Facts } from "../../components/Facts";
import { ErrorView } from "../../components/Pages";
import { Loaded, pickerText } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { UserPicker } from "../../components/UserPicker";
import { showRefused } from "../../lib/refusedField";
import { UnsavedFormsProvider, useUnsaved, useUnsavedForms } from "../../lib/unsavedForms";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { samlClaims, type SamlClaims } from "../../lib/settingsForms";
import { AppPermissions } from "./AppPermissions";
import { AppCatalog, CatalogListing } from "./AppCatalog";
import { AppControls } from "./AppControls";
import { BlockedApps } from "./BlockedApps";
import { ConsentRequests } from "./ConsentRequests";

/** One row of the table: a SAML app BlueID is the IdP of, or an OIDC app of the organization. */
interface Row {
  id: string;
  kind: "SAML" | "OIDC";
  name: string;
  identifier: string;
  assignmentRequired: boolean;
  enabled: boolean;
  assignments: number;
  acsUrl?: string;
  launchUrl?: string | null;
  sloUrl?: string | null;
  provisioning: OutboundProvisioning | null;
  signingCertificate?: AppCertificate | null;
  encryptionCertificate?: AppCertificate | null;
  encryptionMethod?: string | null;
  claims?: SamlClaims;
}

/** Integrated apps (A-066): software that signs in with BlueID, who is assigned, and whether only they may sign in (contract 4.5). */
export function IntegratedAppsPage() {
  const { t } = useTranslation();
  const apps = useIntegratedApps();
  const [params, setParams] = useSearchParams();
  const [kind, setKind] = useState<"ALL" | "SAML" | "OIDC">("ALL");
  const [openId, setOpenId] = useState<string | null>(null);
  const [adding, setAdding] = useState(false);
  if (apps.isPending) return <Spin />;
  if (apps.isError)
    return <ErrorView error={apps.error} onRetry={() => void apps.refetch()} />;
  const d = apps.data;
  const value = d.apps.ok ? d.apps.value : null;
  const rows: Row[] = value
    ? [
        ...value.saml.map((a) => ({
          id: a.id,
          kind: "SAML" as const,
          name: a.name,
          identifier: a.entityId,
          assignmentRequired: a.assignmentRequired,
          enabled: a.enabled,
          assignments: a.assignments,
          acsUrl: a.acsUrl,
          launchUrl: a.launchUrl,
          sloUrl: a.sloUrl,
          provisioning: a.provisioning,
          signingCertificate: a.signingCertificate,
          encryptionCertificate: a.encryptionCertificate,
          encryptionMethod: a.encryptionMethod,
          claims: samlClaims(a),
        })),
        ...value.oidc.map((a) => ({
          id: a.id,
          kind: "OIDC" as const,
          name: a.name,
          identifier: a.clientId,
          assignmentRequired: a.assignmentRequired,
          enabled: true,
          assignments: a.assignments,
          provisioning: a.provisioning,
        })),
      ].sort((a, b) => a.name.localeCompare(b.name))
    : [];
  const shown = rows.filter((r) => kind === "ALL" || r.kind === kind);
  const open = rows.find((r) => r.id === openId) ?? null;
  const yourApps = (value: NonNullable<typeof d.apps.value>) => (
        <Space orientation="vertical" className="ba-full" size="large">
          <div className="ba-command-row">
            <Space wrap size={4} className="ba-toolbar ba-commands">
              {d.canEdit && (
                <Button type="primary" icon={<PlusOutlined />} onClick={() => setAdding(true)}>
                  {t("apps.addSaml")}
                </Button>
              )}
            </Space>
            <Segmented
              value={kind}
              onChange={(v) => setKind(v as typeof kind)}
              options={(["ALL", "SAML", "OIDC"] as const).map((k) => ({
                value: k,
                label: t(`apps.kind.${k}`),
              }))}
            />
          </div>
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("nav.settings.apps")}
          >
            <Table<Row>
              rowKey="id"
              dataSource={shown}
              pagination={false}
              locale={{ emptyText: t(rows.length > 0 ? "common.noResults" : "apps.empty") }}
              columns={[
                {
                  title: t("apps.col.name"),
                  key: "name",
                  render: (_, r) => (
                    <Button
                      type="link"
                      className="ba-link-cell"
                      onClick={() => setOpenId(r.id)}
                    >
                      {r.name}
                    </Button>
                  ),
                },
                {
                  title: t("apps.col.kind"),
                  key: "kind",
                  render: (_, r) => t(`apps.kind.${r.kind}`),
                },
                { title: t("apps.col.assignments"), dataIndex: "assignments" },
                {
                  title: t("apps.col.required"),
                  key: "required",
                  render: (_, r) =>
                    r.assignmentRequired ? t("common.yes") : t("common.no"),
                },
                {
                  title: t("apps.col.status"),
                  key: "status",
                  render: (_, r) =>
                    r.enabled ? (
                      <Tag color="success">{t("apps.on")}</Tag>
                    ) : (
                      <Tag>{t("apps.off")}</Tag>
                    ),
                },
              ]}
            />
          </div>
          <Card
            title={<h2 className="ba-card-title">{t("apps.idp.title")}</h2>}
          >
            <Typography.Paragraph>{t("apps.idp.help")}</Typography.Paragraph>
            <Facts
              items={[
                {
                  key: "entity",
                  label: t("apps.idp.entityId"),
                  children: (
                    <Typography.Text copyable>
                      {value.idp.entityId}
                    </Typography.Text>
                  ),
                },
                {
                  key: "sso",
                  label: t("apps.idp.ssoUrl"),
                  children: (
                    <Typography.Text copyable>
                      {value.idp.ssoUrl}
                    </Typography.Text>
                  ),
                },
                {
                  key: "metadata",
                  label: t("apps.idp.metadataUrl"),
                  children: (
                    <Typography.Text copyable>
                      {value.idp.metadataUrl}
                    </Typography.Text>
                  ),
                },
              ]}
            />
            <IdpCertificates
              certificates={value.idp.certificates ?? []}
              canEdit={d.canEdit}
            />
          </Card>
        </Space>
  );
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.settings.apps")}
      </Typography.Title>
      <Typography.Paragraph>{t("apps.intro")}</Typography.Paragraph>
      {!value ? (
        <SourceState
          result={d.apps}
          systemName={t("systems.ID")}
          onRetry={() => void apps.refetch()}
        />
      ) : (
        <FittingTabs
          label={t("nav.settings.apps")}
          activeKey={params.get("tab") ?? "apps"}
          onChange={(k) => setParams(k === "apps" ? {} : { tab: k })}
          items={[
            { key: "apps", label: t("apps.tab.apps"), children: yourApps(value) },
            { key: "catalog", label: t("apps.catalog.title"), children: <AppCatalog /> },
            {
              key: "external",
              label: t("apps.tab.external"),
              children: (
                <Space orientation="vertical" className="ba-full" size="large">
                  <AppPermissions />
                  <BlockedApps />
                </Space>
              ),
            },
            { key: "requests", label: t("apps.requests.title"), children: <ConsentRequests /> },
            { key: "controls", label: t("apps.controls.title"), children: <AppControls /> },
          ]}
        />
      )}
      <AppDrawer
        row={open}
        canEdit={d.canEdit}
        onClose={() => setOpenId(null)}
      />
      {adding && <AddSamlApp onClose={() => setAdding(false)} />}
    </div>
  );
}

function AddSamlApp({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useAppMutations();
  const guard = useDiscardGuard(onClose);
  const [form] = Form.useForm<
    SamlAppChange & { source: "METADATA" | "MANUAL" }
  >();
  const source = Form.useWatch("source", form) ?? "METADATA";
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    const app: SamlAppChange = {
      name: v.name,
      assignmentRequired: v.assignmentRequired,
      enabled: true,
      ...(v.source === "METADATA"
        ? { metadataXml: v.metadataXml }
        : { entityId: v.entityId, acsUrl: v.acsUrl }),
    };
    m.saveSaml.mutateAsync({ id: null, app }).then(
      () => {
        void message.success(t("apps.added"));
        guard.done();
      },
      (e: unknown) => {
        if (!showRefused(form, t, e)) void message.error(errorText(t, e));
      },
    );
  };
  return (
    <Modal
      open
      title={t("apps.addSaml")}
      onCancel={guard.close}
      onOk={() => void submit()}
      okText={t("apps.add")}
      confirmLoading={m.saveSaml.isPending}
    >
      <Form
        form={form}
        layout="vertical"
        onValuesChange={guard.changed}
        initialValues={{ source: "METADATA", assignmentRequired: true }}
      >
        <Form.Item
          name="name"
          label={t("apps.col.name")}
          rules={[{ required: true, whitespace: true, max: 100, message: t("apps.nameRule") }]}
        >
          <Input />
        </Form.Item>
        <Form.Item name="source" label={t("apps.source")}>
          <Segmented
            options={(["METADATA", "MANUAL"] as const).map((k) => ({
              value: k,
              label: t(`apps.source${k}`),
            }))}
          />
        </Form.Item>
        {source === "METADATA" ? (
          <Form.Item
            name="metadataXml"
            label={t("apps.metadataXml")}
            rules={[{ required: true, message: t("apps.metadataRule") }]}
          >
            <Input.TextArea rows={5} />
          </Form.Item>
        ) : (
          <>
            <Form.Item
              name="entityId"
              label={t("apps.entityId")}
              rules={[{ required: true, whitespace: true, message: t("apps.entityRule") }]}
            >
              <Input />
            </Form.Item>
            <Form.Item
              name="acsUrl"
              label={t("apps.acsUrl")}
              rules={[
                {
                  required: true,
                  pattern: /^https:\/\//,
                  message: t("apps.acsRule"),
                },
              ]}
            >
              <Input inputMode="url" />
            </Form.Item>
          </>
        )}
        <Form.Item
          name="assignmentRequired"
          label={t("apps.required")}
          valuePropName="checked"
        >
          <Switch aria-label={t("apps.required")} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

function AppDrawer({
  row,
  canEdit,
  onClose: closed,
}: {
  row: Row | null;
  canEdit: boolean;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = useAppMutations();
  const assignments = useAppAssignments(row?.id ?? null);
  const [target, setTarget] = useState<"USER" | "GROUP">("USER");
  const [userId, setUserId] = useState<string | undefined>();
  const [group, setGroup] = useState<{ value: string; label: ReactNode } | undefined>();
  const [groupSearch, setGroupSearch] = useState("");
  const [editing, setEditing] = useState(false);
  const groups = useGroups("", groupSearch, null);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  // The next app starts empty: a person picked for this one must not be waiting there.
  const onClose = () => {
    setTarget("USER");
    setUserId(undefined);
    setGroup(undefined);
    setGroupSearch("");
    setEditing(false);
    closed();
  };
  const forms = useUnsavedForms(onClose);
  if (!row) return <Drawer open={false} onClose={onClose} />;
  const who = (a: AppAssignment) =>
    a.groupName ?? a.userPrincipalName ?? a.groupId ?? a.userId ?? "";
  const setRequired = (required: boolean) =>
    (row.kind === "OIDC"
      ? m.setRequired.mutateAsync({ id: row.id, required, name: row.name })
      : m.saveSaml.mutateAsync({
          id: row.id,
          app: {
            ...row.claims,
            name: row.name,
            entityId: row.identifier,
            acsUrl: row.acsUrl,
            sloUrl: row.sloUrl ?? null,
            encryptionMethod: row.encryptionMethod ?? null,
            assignmentRequired: required,
            enabled: row.enabled,
          },
        })
    ).then(() => void message.success(t("common.saved")), fail);
  const assign = () =>
    m.assign
      .mutateAsync({
        appId: row.id,
        userId: target === "USER" ? userId : undefined,
        groupId: target === "GROUP" ? group?.value : undefined,
        name: row.name,
      })
      .then(() => {
        setUserId(undefined);
        setGroup(undefined);
        void assignments.refetch();
        void message.success(t("apps.assigned"));
      }, fail);
  const list = assignments.data?.ok ? (assignments.data.value ?? []) : [];
  return (
    <Drawer open title={row.name} onClose={forms.close} size="large">
      <Space orientation="vertical" className="ba-full" size="large">
        <Facts
          items={[
            {
              key: "kind",
              label: t("apps.col.kind"),
              children: t(`apps.kind.${row.kind}`),
            },
            {
              key: "id",
              label:
                row.kind === "SAML" ? t("apps.entityId") : t("apps.clientId"),
              children: (
                <Typography.Text copyable>{row.identifier}</Typography.Text>
              ),
            },
            ...(row.acsUrl
              ? [{ key: "acs", label: t("apps.acsUrl"), children: row.acsUrl }]
              : []),
            ...(row.launchUrl
              ? [
                  {
                    key: "launch",
                    label: t("apps.launchUrl"),
                    children: (
                      <Typography.Text copyable>
                        {row.launchUrl}
                      </Typography.Text>
                    ),
                  },
                ]
              : []),
          ]}
        />
        <Space>
          <Switch
            checked={row.assignmentRequired}
            disabled={!canEdit}
            loading={m.setRequired.isPending || m.saveSaml.isPending}
            onChange={(v) => void setRequired(v)}
            aria-label={t("apps.required")}
          />
          <Typography.Text>{t("apps.required")}</Typography.Text>
        </Space>
        <div>
          <Typography.Title level={2} className="ba-h3">
            {t("apps.assignments")}
          </Typography.Title>
          {assignments.data && !assignments.data.ok ? (
            <SourceState
              result={assignments.data}
              systemName={t("systems.ID")}
              onRetry={() => void assignments.refetch()}
            />
          ) : (
            <Loaded query={assignments}>
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
            <Table
              rowKey="id"
              size="small"
              loading={assignments.isFetching}
              dataSource={list}
              pagination={false}
              locale={{ emptyText: t("apps.noAssignments") }}
              columns={[
                {
                  title: t("apps.assignee"),
                  key: "who",
                  render: (_, a) =>
                    a.groupId
                      ? `${a.groupName ?? a.groupId} (${t("apps.group")})`
                      : (a.userPrincipalName ?? a.userId),
                },
                ...(canEdit
                  ? [
                      {
                        title: t("apps.actions"),
                        key: "remove",
                        render: (_: unknown, a: (typeof list)[number]) => (
                          <Button
                            size="small"
                            danger
                            aria-label={t("apps.removeOf", {
                              name: who(a),
                            })}
                            onClick={() =>
                              modal.confirm({
                                title: t("apps.removeConfirm", {
                                  name: who(a),
                                }),
                                okText: t("apps.remove"),
                                okButtonProps: { danger: true },
                                onOk: () =>
                                  m.unassign
                                    .mutateAsync({ id: a.id, name: row.name })
                                    .then(
                                      () => void assignments.refetch(),
                                      fail,
                                    ),
                              })
                            }
                          >
                            {t("apps.remove")}
                          </Button>
                        ),
                      },
                    ]
                  : []),
              ]}
            />
            </div>
            </Loaded>
          )}
        </div>
        {canEdit && (
          <Space orientation="vertical" className="ba-full">
            <Segmented
              value={target}
              onChange={(v) => setTarget(v as typeof target)}
              options={(["USER", "GROUP"] as const).map((k) => ({
                value: k,
                label: t(`apps.target${k}`),
              }))}
            />
            {target === "USER" ? (
              <UserPicker
                label={t("apps.pickUser")}
                value={userId}
                onChange={setUserId}
              />
            ) : (
              <Select
                showSearch
                allowClear
                className="ba-full"
                aria-label={t("apps.pickGroup")}
                placeholder={t("apps.pickGroup")}
                filterOption={false}
                onSearch={setGroupSearch}
                labelInValue
                value={group}
                onChange={(v: { value: string; label: ReactNode } | undefined) => setGroup(v)}
                loading={groups.isFetching}
                notFoundContent={pickerText(t, groups, groups.data?.groups.ok)}
                options={(groups.data?.groups.value ?? []).map((g) => ({
                  value: g.id,
                  label: g.displayName,
                }))}
              />
            )}
            <Button
              type="primary"
              disabled={target === "USER" ? !userId : !group}
              loading={m.assign.isPending}
              onClick={() => void assign()}
            >
              {t("apps.assign")}
            </Button>
          </Space>
        )}
        <UnsavedFormsProvider value={forms.report}>
          <Provisioning row={row} canEdit={canEdit} />
        </UnsavedFormsProvider>
        {canEdit && row.kind === "SAML" && (
          <Button onClick={() => setEditing(true)}>{t("apps.edit")}</Button>
        )}
        {editing && <EditSamlApp row={row} onClose={() => setEditing(false)} />}
        {canEdit && row.kind === "SAML" && (
          <Button
            danger
            onClick={() =>
              modal.confirm({
                title: t("apps.deleteConfirm", { name: row.name }),
                content: t("apps.deleteHelp"),
                okText: t("common.delete"),
                okButtonProps: { danger: true },
                onOk: () =>
                  m.deleteSaml
                    .mutateAsync({ id: row.id, name: row.name })
                    .then(() => {
                      void message.success(t("apps.deleted"));
                      forms.done();
                    }, fail),
              })
            }
          >
            {t("apps.deleteApp")}
          </Button>
        )}
        {row.kind === "OIDC" && (
          <UnsavedFormsProvider value={forms.report}>
            <CatalogListing appId={row.id} name={row.name} canEdit={canEdit} />
          </UnsavedFormsProvider>
        )}
      </Space>
    </Drawer>
  );
}

/** The IdP's signing certificates; rotating adds a new active one, the old one stays in the metadata 30 days (contract 4.5). */
function IdpCertificates({
  certificates,
  canEdit,
}: {
  certificates: { thumbprint: string; notAfter: string; active: boolean }[];
  canEdit: boolean;
}) {
  const { t } = useTranslation();
  const { day } = useWhen();
  const { message, modal } = App.useApp();
  const m = useAppMutations();
  const rotate = () =>
    modal.confirm({
      title: t("apps.idp.rotateConfirm"),
      content: t("apps.idp.rotateHelp"),
      okText: t("apps.idp.rotate"),
      onOk: () =>
        m.rotateCertificate.mutateAsync().then(
          () => void message.success(t("apps.idp.rotated")),
          (e: unknown) => {
            if (e instanceof ApiError && e.code === "reauth_required")
              window.location.assign(signInUrl(undefined, true));
            else void message.error(errorText(t, e));
          },
        ),
    });
  return (
    <Space orientation="vertical" className="ba-full">
      <Typography.Title level={3} className="ba-h3">
        {t("apps.idp.certificates")}
      </Typography.Title>
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("apps.idp.certificates")}
      >
        <Table
          rowKey="thumbprint"
          size="small"
          pagination={false}
          dataSource={certificates}
          columns={[
            { title: t("apps.cert.thumbprint"), dataIndex: "thumbprint" },
            {
              title: t("apps.cert.notAfter"),
              key: "notAfter",
              render: (_, c) =>
                day(c.notAfter),
            },
            {
              title: t("apps.col.status"),
              key: "active",
              render: (_, c) =>
                c.active ? (
                  <Tag color="success">{t("apps.cert.active")}</Tag>
                ) : (
                  <Tag>{t("apps.cert.previous")}</Tag>
                ),
            },
          ]}
        />
      </div>
      {canEdit && (
        <Button loading={m.rotateCertificate.isPending} onClick={rotate}>
          {t("apps.idp.rotate")}
        </Button>
      )}
    </Space>
  );
}

/** Edit a SAML app: names, addresses and the app's own certificates (empty keeps; "remove" clears). */
function EditSamlApp({ row, onClose }: { row: Row; onClose: () => void }) {
  const { t } = useTranslation();
  const { day } = useWhen();
  const { message } = App.useApp();
  const m = useAppMutations();
  const guard = useDiscardGuard(onClose);
  const [form] = Form.useForm<{
    name: string;
    entityId: string;
    acsUrl: string;
    sloUrl?: string;
    signingCertificate?: string;
    removeSigning: boolean;
    encryptionCertificate?: string;
    removeEncryption: boolean;
    encryptionMethod: string;
    enabled: boolean;
  }>();
  const cert = (pasted: string | undefined, remove: boolean) =>
    remove ? "" : pasted?.trim() ? pasted.trim() : null;
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.saveSaml
      .mutateAsync({
        id: row.id,
        app: {
          ...row.claims,
          name: v.name,
          entityId: v.entityId,
          acsUrl: v.acsUrl,
          sloUrl: v.sloUrl?.trim() ? v.sloUrl.trim() : "",
          signingCertificate: cert(v.signingCertificate, v.removeSigning),
          encryptionCertificate: cert(
            v.encryptionCertificate,
            v.removeEncryption,
          ),
          encryptionMethod: v.encryptionMethod,
          assignmentRequired: row.assignmentRequired,
          enabled: v.enabled,
        },
      })
      .then(
        () => {
          void message.success(t("common.saved"));
          guard.done();
        },
        (e: unknown) => {
          if (!showRefused(form, t, e)) void message.error(errorText(t, e));
        },
      );
  };
  const current = (c: AppCertificate | null | undefined) =>
    c
      ? t("apps.cert.current", {
          thumbprint: c.thumbprint,
          date: day(c.notAfter),
        })
      : t("apps.cert.none");
  return (
    <Modal
      open
      title={t("apps.editTitle", { name: row.name })}
      onCancel={guard.close}
      onOk={() => void submit()}
      okText={t("common.save")}
      confirmLoading={m.saveSaml.isPending}
    >
      <Form
        form={form}
        layout="vertical"
        onValuesChange={guard.changed}
        initialValues={{
          name: row.name,
          entityId: row.identifier,
          acsUrl: row.acsUrl,
          sloUrl: row.sloUrl ?? "",
          removeSigning: false,
          removeEncryption: false,
          encryptionMethod: row.encryptionMethod ?? "aes256-gcm",
          enabled: row.enabled,
        }}
      >
        <Form.Item
          name="name"
          label={t("apps.col.name")}
          rules={[{ required: true, whitespace: true, max: 100, message: t("apps.nameRule") }]}
        >
          <Input />
        </Form.Item>
        <Form.Item
          name="entityId"
          label={t("apps.entityId")}
          rules={[{ required: true, whitespace: true, message: t("apps.entityRule") }]}
        >
          <Input />
        </Form.Item>
        <Form.Item
          name="acsUrl"
          label={t("apps.acsUrl")}
          rules={[
            {
              required: true,
              pattern: /^https:\/\//,
              message: t("apps.acsRule"),
            },
          ]}
        >
          <Input inputMode="url" />
        </Form.Item>
        <Form.Item
          name="sloUrl"
          label={t("apps.sloUrl")}
          rules={[{ pattern: /^https:\/\//, message: t("apps.acsRule") }]}
        >
          <Input inputMode="url" />
        </Form.Item>
        <Form.Item
          name="signingCertificate"
          label={t("apps.cert.signing")}
          extra={current(row.signingCertificate)}
        >
          <Input.TextArea rows={3} placeholder={t("apps.cert.paste")} />
        </Form.Item>
        {row.signingCertificate && (
          <Form.Item name="removeSigning" label={t("apps.cert.removeSigning")} valuePropName="checked">
            <Switch aria-label={t("apps.cert.removeSigning")} />
          </Form.Item>
        )}
        <Form.Item
          name="encryptionCertificate"
          label={t("apps.cert.encryption")}
          extra={current(row.encryptionCertificate)}
        >
          <Input.TextArea rows={3} placeholder={t("apps.cert.paste")} />
        </Form.Item>
        {row.encryptionCertificate && (
          <Form.Item name="removeEncryption" label={t("apps.cert.removeEncryption")} valuePropName="checked">
            <Switch aria-label={t("apps.cert.removeEncryption")} />
          </Form.Item>
        )}
        <Form.Item name="encryptionMethod" label={t("apps.cert.method")}>
          <Select
            aria-label={t("apps.cert.method")}
            options={["aes256-gcm", "aes256-cbc"].map((v) => ({
              value: v,
              label: v.toUpperCase(),
            }))}
          />
        </Form.Item>
        <Form.Item
          name="enabled"
          label={t("apps.signInOn")}
          valuePropName="checked"
        >
          <Switch aria-label={t("apps.signInOn")} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/** SCIM push (contract 4.4): BlueID creates, updates and deactivates the assigned people in the app every 5 minutes. */
function Provisioning({ row, canEdit }: { row: Row; canEdit: boolean }) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = useAppMutations();
  const p = row.provisioning;
  const [dirty, setDirty] = useState(false);
  useUnsaved(dirty);
  const [form] = Form.useForm<{
    targetUrl: string;
    token?: string;
    enabled: boolean;
  }>();
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const save = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.setProvisioning
      .mutateAsync({
        appId: row.id,
        targetUrl: v.targetUrl.trim(),
        token: v.token?.trim() ? v.token.trim() : undefined,
        enabled: v.enabled,
        name: row.name,
      })
      .then(() => {
        form.setFieldValue("token", "");
        setDirty(false);
        void message.success(t("common.saved"));
      }, (e: unknown) => {
        if (!showRefused(form, t, e)) fail(e);
      });
  };
  return (
    <div>
      <Typography.Title level={2} className="ba-h3">
        {t("apps.scim.title")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("apps.scim.help")}
      </Typography.Paragraph>
      <Typography.Paragraph>
        {p?.targetUrl
          ? t(p.enabled ? "apps.scim.on" : "apps.scim.paused", {
              url: p.targetUrl,
            })
          : t("apps.scim.none")}
      </Typography.Paragraph>
      {canEdit && (
        <Form
          key={row.id}
          form={form}
          onValuesChange={() => setDirty(true)}
          layout="vertical"
          initialValues={{
            targetUrl: p?.targetUrl ?? "",
            enabled: p?.enabled ?? true,
          }}
        >
          <Form.Item
            name="targetUrl"
            label={t("apps.scim.url")}
            rules={[
              {
                required: true,
                pattern: /^https:\/\//,
                message: t("apps.acsRule"),
              },
            ]}
          >
            <Input inputMode="url" />
          </Form.Item>
          <Form.Item
            name="token"
            label={t("apps.scim.token")}
            extra={p?.targetUrl ? t("apps.scim.tokenKeep") : undefined}
            dependencies={["targetUrl"]}
            rules={[
              // BlueID keeps the saved token for the saved address only.
              ({ getFieldValue }) => ({
                validator: (_, v?: string) =>
                  v?.trim() || String(getFieldValue("targetUrl") ?? "").trim() === (p?.targetUrl ?? "")
                    ? Promise.resolve()
                    : Promise.reject(new Error(t("apps.scim.tokenRule"))),
              }),
            ]}
          >
            <Input.Password autoComplete="new-password" />
          </Form.Item>
          <Form.Item
            name="enabled"
            label={t("apps.scim.enabled")}
            valuePropName="checked"
          >
            <Switch aria-label={t("apps.scim.enabled")} />
          </Form.Item>
          <Space wrap>
            <Button
              type="primary"
              loading={m.setProvisioning.isPending}
              onClick={() => void save()}
            >
              {t("apps.scim.save")}
            </Button>
            {p?.targetUrl && (
              <Button
                danger
                onClick={() =>
                  modal.confirm({
                    title: t("apps.scim.stopConfirm", { name: row.name }),
                    content: t("apps.scim.stopHelp"),
                    okText: t("apps.scim.stop"),
                    okButtonProps: { danger: true },
                    onOk: () =>
                      m.removeProvisioning
                        .mutateAsync({ appId: row.id, name: row.name })
                        .then(() => {
                          form.setFieldsValue({ targetUrl: "", token: "", enabled: true });
                          setDirty(false);
                          void message.success(t("apps.scim.stopped"));
                        }, fail),
                  })
                }
              >
                {t("apps.scim.stop")}
              </Button>
            )}
          </Space>
        </Form>
      )}
    </div>
  );
}
