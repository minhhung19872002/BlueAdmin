import { Alert, Card, Space, Spin, Table, Tag, Typography } from "antd";
import { useTranslation } from "react-i18next";
import type { Me } from "../../api/me";
import {
  useDirectorySync,
  type IdentityProvider,
  type ProvisioningClient,
} from "../../api/directorySync";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";
import { formatDate, formatDateTime } from "../../lib/format";

const CERT_WARN_DAYS = 30;

/** Fields of a sync report with a name of their own; an agent may send others, shown as they came. */
const reportFields = new Set(["read", "created", "updated", "deleted", "disabled", "deactivated", "reactivated", "unchanged", "skipped", "failed", "errors", "users", "groups", "mode"]);

/** Error lines shown in full; an agent may send fifty. */
const SHOWN_ERRORS = 3;

/** Directory sync status (A-069): who brings people in from outside, and which identity providers they sign in with. Read only. */
export function DirectorySyncPage({ me }: { me: Me }) {
  const { t, i18n } = useTranslation();
  const q = useDirectorySync();
  if (q.isPending) return <Spin />;
  if (q.isError)
    return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  const { provisioning, federation, problems } = q.data;
  const failing = problems.ok ? (problems.value ?? []) : [];
  const when = (v: string | null) =>
    v ? formatDateTime(v, i18n.language, me.timeZone) : t("sync.never");
  const field = (k: string) => (reportFields.has(k) ? t(`sync.report.${k}`) : k);
  const values = (o: object) =>
    Object.entries(o)
      .filter(([, v]) => typeof v === "number" || typeof v === "string")
      .map(([k, v]) => `${field(k)}: ${String(v)}`)
      .join(" · ");
  /** What the agent sends (BlueID contract 4.3): how the run went, counters for people and for groups, and the errors as text. */
  const report = (r: Record<string, unknown> | null) => {
    if (!r || Object.keys(r).length === 0) return t("sync.noReport");
    const { mode, startedAt, finishedAt, intervalSeconds, users, groups, errors, ...rest } = r;
    const messages = Array.isArray(errors) ? errors.map(String) : [];
    const run = [
      typeof mode === "string" ? `${field("mode")}: ${t(`sync.report.${mode}`, { defaultValue: mode })}` : "",
      typeof finishedAt === "string" ? `${t("sync.report.finishedAt")}: ${when(finishedAt)}` : "",
    ].filter(Boolean).join(" · ");
    const lines = [
      run,
      ...Object.entries({ users, groups }).map(([k, v]) => (v && typeof v === "object" ? `${field(k)} – ${values(v)}` : values({ [k]: v }))),
      values(rest),
      Array.isArray(errors) ? values({ errors: errors.length }) : values({ errors }),
    ].filter(Boolean);
    return (
      <>
        {lines.map((line) => <div key={line}>{line}</div>)}
        {messages.slice(0, SHOWN_ERRORS).map((m, i) => (
          <Typography.Text key={i} type="danger" style={{ display: "block" }}>{m}</Typography.Text>
        ))}
      </>
    );
  };
  const status = (c: ProvisioningClient) => {
    if (!c.enabled) return <Tag>{t("sync.disabled")}</Tag>;
    if (c.kind === "agent")
      return c.online ? (
        <Tag color="success">{t("sync.online")}</Tag>
      ) : (
        <Tag color="warning">{t("sync.offline")}</Tag>
      );
    return <Tag color="success">{t("sync.enabled")}</Tag>;
  };
  const certificate = (p: IdentityProvider) => {
    const next = (p.certificates ?? []).map((c) => c.notAfter).sort()[0];
    if (!next) return t("sync.noCertificate");
    const days = (new Date(next).getTime() - Date.now()) / 86_400_000;
    const text = formatDate(next, i18n.language, me.timeZone);
    return days < CERT_WARN_DAYS ? (
      <Tag color={days < 0 ? "error" : "warning"}>
        {t("sync.certExpires", { date: text })}
      </Tag>
    ) : (
      text
    );
  };
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.health.directorySync")}
      </Typography.Title>
      <Typography.Paragraph>{t("sync.intro")}</Typography.Paragraph>
      <Space orientation="vertical" className="ba-full" size="large">
        {failing.length > 0 && (
          <Alert
            type="warning"
            showIcon
            title={t("sync.problems.title", { count: failing.length })}
            description={
              <ul>
                {failing.map((p) => (
                  <li key={p.kind + p.id}>
                    {t(`sync.problems.kind.${p.kind}`, { defaultValue: p.kind })}{" "}
                    <strong>{p.name ?? p.id}</strong>:{" "}
                    {t(`sync.problems.${p.problem}`, {
                      defaultValue: p.problem,
                      when: when(p.since),
                    })}
                  </li>
                ))}
              </ul>
            }
          />
        )}
        <Card
          title={<h2 className="ba-card-title">{t("sync.clientsTitle")}</h2>}
        >
          {!provisioning.ok ? (
            <SourceState
              result={provisioning}
              systemName={t("systems.ID")}
              onRetry={() => void q.refetch()}
            />
          ) : (
            <div
              className="ba-table-scroll"
              tabIndex={0}
              role="region"
              aria-label={t("sync.clientsTitle")}
            >
              <Table<ProvisioningClient>
                rowKey="id"
                size="small"
                pagination={false}
                dataSource={provisioning.value?.clients ?? []}
                locale={{ emptyText: t("sync.noClients") }}
                columns={[
                  { title: t("sync.col.name"), dataIndex: "name" },
                  {
                    title: t("sync.col.kind"),
                    key: "kind",
                    render: (_, c) =>
                      t(
                        c.kind === "agent" ? "sync.kindAgent" : "sync.kindScim",
                      ),
                  },
                  {
                    title: t("sync.col.status"),
                    key: "status",
                    render: (_, c) => status(c),
                  },
                  {
                    title: t("sync.col.lastActivity"),
                    key: "last",
                    render: (_, c) => when(c.lastUsedAt),
                  },
                  {
                    title: t("sync.col.lastReport"),
                    key: "report",
                    render: (_, c) => report(c.lastSyncReport),
                  },
                ]}
              />
            </div>
          )}
        </Card>
        <Card title={<h2 className="ba-card-title">{t("sync.idpTitle")}</h2>}>
          {!federation.ok ? (
            <SourceState
              result={federation}
              systemName={t("systems.ID")}
              onRetry={() => void q.refetch()}
            />
          ) : (
            <div
              className="ba-table-scroll"
              tabIndex={0}
              role="region"
              aria-label={t("sync.idpTitle")}
            >
              <Table<IdentityProvider>
                rowKey="id"
                size="small"
                pagination={false}
                dataSource={federation.value?.providers ?? []}
                locale={{ emptyText: t("sync.noIdp") }}
                columns={[
                  { title: t("sync.col.name"), dataIndex: "name" },
                  {
                    title: t("sync.col.protocol"),
                    key: "type",
                    render: (_, p) => p.type.toUpperCase(),
                  },
                  {
                    title: t("sync.col.domains"),
                    key: "domains",
                    render: (_, p) =>
                      (p.domains ?? []).join(", ") || t("common.none"),
                  },
                  {
                    title: t("sync.col.status"),
                    key: "status",
                    render: (_, p) =>
                      p.enabled ? (
                        <Tag color="success">{t("sync.enabled")}</Tag>
                      ) : (
                        <Tag>{t("sync.disabled")}</Tag>
                      ),
                  },
                  {
                    title: t("sync.col.jit"),
                    key: "jit",
                    render: (_, p) =>
                      p.jitProvisioning ? t("common.yes") : t("common.no"),
                  },
                  {
                    title: t("sync.col.certificate"),
                    key: "cert",
                    render: (_, p) => certificate(p),
                  },
                ]}
              />
            </div>
          )}
        </Card>
      </Space>
    </div>
  );
}
