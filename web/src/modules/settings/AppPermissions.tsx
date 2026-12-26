import { useState, type ReactNode } from "react";
import {
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Spin,
  Table,
  Tag,
  Typography,
} from "antd";
import { useQueryClient } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import {
  useAppPermissionMutations,
  useAppPermissions,
  type AppConsent,
  type ExternalApp,
} from "../../api/apps";
import { ApiError, signInUrl } from "../../api/client";
import { errorText } from "../../components/Gated";
import { useKeptForm } from "../../components/KeptForm";
import { Loaded } from "../../components/Loaded";
import { showRefused } from "../../lib/refusedField";
import { SourceState } from "../../components/SourceState";
import { BlockApp } from "./BlockedApps";

type KeptConsent = { applicationId: string; scopes: string[] };

/**
 * Integrated apps › other publishers' apps and the permissions granted to apps (A-066; BlueID 1.18 `applications/external`,
 * `consents`). Like the M365 admin center's "Deployed apps" from other publishers and their permission review.
 */
export function AppPermissions() {
  const { t } = useTranslation();
  const { day: date } = useWhen();
  const { message, modal } = App.useApp();
  const data = useAppPermissions();
  const m = useAppPermissionMutations();
  const catalog = useQueryClient();
  const [adding, setAdding] = useState(false);
  // Consent for everyone asks for a fresh sign-in: the form opens again with the permissions that were typed.
  const draft = useKeptForm<KeptConsent>("app-consent");
  const [resume, setResume] = useState(draft.kept);
  const [picked, setPicked] = useState<ExternalApp | null>(null);
  const setGranting = (a: ExternalApp | null) => {
    setResume(undefined);
    setPicked(a);
  };
  const [blocking, setBlocking] = useState<ExternalApp | null>(null);
  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === "reauth_required")
      window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };
  const d = data.data;
  if (!d) return <Loaded query={data}><Spin /></Loaded>;
  const granting =
    picked ??
    (d.canEdit && resume ? (d.external.value?.find((a) => a.applicationId === resume.applicationId) ?? null) : null);
  return (
    <>
      <Loaded query={data} />
      <Space orientation="vertical" className="ba-full" size="large">
      <Card
        title={<h2 className="ba-card-title">{t("apps.external.title")}</h2>}
      >
        <Typography.Paragraph type="secondary">
          {t("apps.external.help")}
        </Typography.Paragraph>
        {d.external.ok ? (
          <Space orientation="vertical" className="ba-full">
            <div
              className="ba-table-scroll"
              tabIndex={0}
              role="region"
              aria-label={t("apps.external.title")}
            >
              <Table<ExternalApp>
                rowKey="applicationId"
                size="small"
                pagination={false}
                dataSource={d.external.value ?? []}
                locale={{ emptyText: t("apps.external.none") }}
                columns={[
                  { title: t("apps.col.name"), dataIndex: "name" },
                  {
                    title: t("apps.external.publisher"),
                    key: "publisher",
                    render: (_, a) => a.publisher ?? "—",
                  },
                  { title: t("apps.clientId"), dataIndex: "clientId" },
                  {
                    title: t("apps.external.added"),
                    key: "added",
                    render: (_, a) => date(a.addedAt),
                  },
                  ...(d.canEdit
                    ? [
                        {
                          title: t("apps.actions"),
                          key: "actions",
                          render: (_: unknown, a: ExternalApp) => (
                            <Space wrap>
                              <Button
                                size="small"
                                aria-label={t("apps.consent.grantButton", {
                                  name: a.name,
                                })}
                                onClick={() => setGranting(a)}
                              >
                                {t("apps.consent.grant")}
                              </Button>
                              <Button
                                size="small"
                                danger
                                aria-label={t("apps.blocked.blockOf", {
                                  name: a.name,
                                })}
                                onClick={() => setBlocking(a)}
                              >
                                {t("apps.blocked.block")}
                              </Button>
                              <Button
                                size="small"
                                danger
                                aria-label={t("apps.external.removeOf", {
                                  name: a.name,
                                })}
                                onClick={() =>
                                  modal.confirm({
                                    title: t("apps.external.removeConfirm", {
                                      name: a.name,
                                    }),
                                    content: t("apps.external.removeHelp"),
                                    okText: t("apps.remove"),
                                    okButtonProps: { danger: true },
                                    onOk: () =>
                                      m.removeExternal
                                        .mutateAsync({
                                          id: a.applicationId,
                                          name: a.name,
                                        })
                                        .then(
                                          // "Get apps" stays open in its tab and says which apps are added.
                                          () => void catalog.invalidateQueries({ queryKey: ["apps", "catalog"] }),
                                          fail,
                                        ),
                                  })
                                }
                              >
                                {t("apps.remove")}
                              </Button>
                            </Space>
                          ),
                        },
                      ]
                    : []),
                ]}
              />
            </div>
            {d.canEdit && (
              <Button onClick={() => setAdding(true)}>
                {t("apps.external.add")}
              </Button>
            )}
          </Space>
        ) : (
          <SourceState
            result={d.external}
            systemName={t("systems.ID")}
            onRetry={() => void data.refetch()}
          />
        )}
      </Card>
      <Card
        title={<h2 className="ba-card-title">{t("apps.consent.title")}</h2>}
      >
        <Typography.Paragraph type="secondary">
          {t("apps.consent.help")}
        </Typography.Paragraph>
        {d.consents.ok ? (
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("apps.consent.title")}
          >
            <Table<AppConsent>
              rowKey="id"
              size="small"
              pagination={false}
              dataSource={d.consents.value ?? []}
              locale={{ emptyText: t("apps.consent.none") }}
              columns={[
                { title: t("apps.col.name"), dataIndex: "application" },
                {
                  title: t("apps.consent.grantedTo"),
                  key: "who",
                  render: (_, c) =>
                    c.userId ? (
                      (c.userPrincipalName ?? c.userId)
                    ) : (
                      <Tag color="processing">
                        {t("apps.consent.organization")}
                      </Tag>
                    ),
                },
                {
                  title: t("apps.consent.scopes"),
                  key: "scopes",
                  render: (_, c) => c.scopes.join(" "),
                },
                {
                  title: t("apps.consent.granted"),
                  key: "at",
                  render: (_, c) => date(c.grantedAt),
                },
                ...(d.canEdit
                  ? [
                      {
                        title: t("apps.actions"),
                        key: "revoke",
                        render: (_: unknown, c: AppConsent) => (
                          <Button
                            size="small"
                            danger
                            aria-label={t("apps.consent.revokeOf", {
                              name: c.application,
                            })}
                            onClick={() =>
                              modal.confirm({
                                title: t("apps.consent.revokeConfirm", {
                                  name: c.application,
                                }),
                                content: `${t("apps.consent.grantedTo")}: ${c.userId ? (c.userPrincipalName ?? c.userId) : t("apps.consent.organization")}`,
                                okText: t("apps.consent.revoke"),
                                okButtonProps: { danger: true },
                                onOk: () =>
                                  m.revoke
                                    .mutateAsync({
                                      id: c.id,
                                      name: c.application,
                                    })
                                    .then(undefined, fail),
                              })
                            }
                          >
                            {t("apps.consent.revoke")}
                          </Button>
                        ),
                      },
                    ]
                  : []),
              ]}
            />
          </div>
        ) : (
          <SourceState
            result={d.consents}
            systemName={t("systems.ID")}
            onRetry={() => void data.refetch()}
          />
        )}
      </Card>
      </Space>
      {adding && (
        <AddExternal onClose={() => setAdding(false)} onError={fail} />
      )}
      {blocking && (
        <BlockApp
          app={{ applicationId: blocking.applicationId, name: blocking.name }}
          onClose={() => setBlocking(null)}
        />
      )}
      {granting && (
        <GrantConsent
          app={granting}
          kept={picked ? undefined : resume?.scopes}
          notice={picked ? null : draft.notice}
          onClose={() => setGranting(null)}
          onError={(e, scopes) => {
            if (e instanceof ApiError && e.code === "reauth_required")
              draft.keep({ applicationId: granting.applicationId, scopes });
            fail(e);
          }}
        />
      )}
    </>
  );
}

function AddExternal({
  onClose,
  onError,
}: {
  onClose: () => void;
  onError: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useAppPermissionMutations();
  const catalog = useQueryClient();
  const [form] = Form.useForm<{ clientId: string }>();
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.addExternal.mutateAsync(v.clientId.trim()).then((a) => {
      void message.success(t("apps.external.added_one", { name: a.name }));
      void catalog.invalidateQueries({ queryKey: ["apps", "catalog"] });
      onClose();
    }, (e: unknown) => {
      if (!showRefused(form, t, e)) onError(e);
    });
  };
  return (
    <Modal
      open
      title={t("apps.external.add")}
      onCancel={onClose}
      onOk={() => void submit()}
      okText={t("apps.add")}
      confirmLoading={m.addExternal.isPending}
    >
      <Typography.Paragraph type="secondary">
        {t("apps.external.addHelp")}
      </Typography.Paragraph>
      <Form form={form} layout="vertical">
        <Form.Item
          name="clientId"
          label={t("apps.clientId")}
          rules={[
            {
              required: true,
              whitespace: true,
              message: t("apps.external.clientIdRule"),
            },
          ]}
        >
          <Input />
        </Form.Item>
      </Form>
    </Modal>
  );
}

const commonScopes = ["openid", "profile", "email", "offline_access"];

function GrantConsent({
  app,
  kept,
  notice,
  onClose,
  onError,
}: {
  app: ExternalApp;
  /** Typed before a fresh sign-in. */
  kept?: string[];
  notice: ReactNode;
  onClose: () => void;
  onError: (e: unknown, scopes: string[]) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useAppPermissionMutations();
  const [form] = Form.useForm<{ scopes: string[] }>();
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.grant
      .mutateAsync({
        applicationId: app.applicationId,
        scopes: v.scopes,
        name: app.name,
      })
      .then(() => {
        void message.success(t("apps.consent.granted_one"));
        onClose();
      }, (e: unknown) => onError(e, v.scopes));
  };
  return (
    <Modal
      open
      title={t("apps.consent.grantFor", { name: app.name })}
      onCancel={onClose}
      onOk={() => void submit()}
      okText={t("apps.consent.grant")}
      confirmLoading={m.grant.isPending}
    >
      {notice}
      <Typography.Paragraph>{t("apps.consent.grantHelp")}</Typography.Paragraph>
      <Form
        form={form}
        layout="vertical"
        initialValues={{ scopes: kept ?? ["openid", "profile"] }}
      >
        <Form.Item
          name="scopes"
          label={t("apps.consent.scopes")}
          rules={[
            {
              required: true,
              type: "array",
              min: 1,
              message: t("apps.consent.scopesRule"),
            },
          ]}
        >
          <Select
            mode="tags"
            aria-label={t("apps.consent.scopes")}
            tokenSeparators={[" ", ","]}
            options={commonScopes.map((s) => ({ value: s, label: s }))}
          />
        </Form.Item>
      </Form>
    </Modal>
  );
}
