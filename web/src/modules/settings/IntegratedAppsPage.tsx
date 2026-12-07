import { useState } from "react";
import {
  App,
  Button,
  Card,
  Descriptions,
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
import { useTranslation } from "react-i18next";
import {
  useAppAssignments,
  useAppMutations,
  useIntegratedApps,
  type SamlAppChange,
} from "../../api/apps";
import { useGroups } from "../../api/groups";
import { errorText } from "../../components/Gated";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";
import { UserPicker } from "../../components/UserPicker";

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
}

/** Integrated apps (A-066): software that signs in with BlueID, who is assigned, and whether only they may sign in (contract 4.5). */
export function IntegratedAppsPage() {
  const { t } = useTranslation();
  const apps = useIntegratedApps();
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
        })),
        ...value.oidc.map((a) => ({
          id: a.id,
          kind: "OIDC" as const,
          name: a.name,
          identifier: a.clientId,
          assignmentRequired: a.assignmentRequired,
          enabled: true,
          assignments: a.assignments,
        })),
      ].sort((a, b) => a.name.localeCompare(b.name))
    : [];
  const shown = rows.filter((r) => kind === "ALL" || r.kind === kind);
  const open = rows.find((r) => r.id === openId) ?? null;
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
        <Space orientation="vertical" className="ba-full" size="large">
          <Space wrap>
            <Segmented
              value={kind}
              onChange={(v) => setKind(v as typeof kind)}
              options={(["ALL", "SAML", "OIDC"] as const).map((k) => ({
                value: k,
                label: t(`apps.kind.${k}`),
              }))}
            />
            {d.canEdit && (
              <Button type="primary" onClick={() => setAdding(true)}>
                {t("apps.addSaml")}
              </Button>
            )}
          </Space>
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
              locale={{ emptyText: t("apps.empty") }}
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
            <Descriptions
              column={1}
              size="small"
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
          </Card>
        </Space>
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
  const [form] = Form.useForm<
    SamlAppChange & { source: "METADATA" | "MANUAL" }
  >();
  const source = Form.useWatch("source", form) ?? "METADATA";
  const submit = async () => {
    const v = await form.validateFields();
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
        onClose();
      },
      (e: unknown) => void message.error(errorText(t, e)),
    );
  };
  return (
    <Modal
      open
      title={t("apps.addSaml")}
      onCancel={onClose}
      onOk={() => void submit()}
      okText={t("apps.add")}
      confirmLoading={m.saveSaml.isPending}
    >
      <Form
        form={form}
        layout="vertical"
        initialValues={{ source: "METADATA", assignmentRequired: true }}
      >
        <Form.Item
          name="name"
          label={t("apps.col.name")}
          rules={[{ required: true, max: 100, message: t("apps.nameRule") }]}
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
              rules={[{ required: true, message: t("apps.entityRule") }]}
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
  onClose,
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
  const [groupId, setGroupId] = useState<string | undefined>();
  const [groupSearch, setGroupSearch] = useState("");
  const groups = useGroups("", groupSearch, null);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  if (!row) return <Drawer open={false} onClose={onClose} />;
  const setRequired = (required: boolean) =>
    (row.kind === "OIDC"
      ? m.setRequired.mutateAsync({ id: row.id, required, name: row.name })
      : m.saveSaml.mutateAsync({
          id: row.id,
          app: {
            name: row.name,
            entityId: row.identifier,
            acsUrl: row.acsUrl,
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
        groupId: target === "GROUP" ? groupId : undefined,
        name: row.name,
      })
      .then(() => {
        setUserId(undefined);
        setGroupId(undefined);
        void assignments.refetch();
        void message.success(t("apps.assigned"));
      }, fail);
  const list = assignments.data?.ok ? (assignments.data.value ?? []) : [];
  return (
    <Drawer open title={row.name} onClose={onClose} size="large">
      <Space orientation="vertical" className="ba-full" size="large">
        <Descriptions
          column={1}
          size="small"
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
                              name: a.groupName ?? a.userPrincipalName ?? "",
                            })}
                            onClick={() =>
                              modal.confirm({
                                title: t("apps.removeConfirm", {
                                  name:
                                    a.groupName ?? a.userPrincipalName ?? "",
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
                value={groupId}
                onChange={(v: string | undefined) => setGroupId(v)}
                loading={groups.isFetching}
                options={(groups.data?.groups.value ?? []).map((g) => ({
                  value: g.id,
                  label: g.displayName,
                }))}
              />
            )}
            <Button
              type="primary"
              disabled={target === "USER" ? !userId : !groupId}
              loading={m.assign.isPending}
              onClick={() => void assign()}
            >
              {t("apps.assign")}
            </Button>
          </Space>
        )}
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
                      onClose();
                    }, fail),
              })
            }
          >
            {t("apps.deleteApp")}
          </Button>
        )}
      </Space>
    </Drawer>
  );
}
