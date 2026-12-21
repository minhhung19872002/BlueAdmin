import {
  Alert,
  Button,
  Card,
  Col,
  Progress,
  Row,
  Space,
  Statistic,
  Table,
  Tag,
  Typography,
} from "antd";
import { useState } from "react";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import dayjs from "dayjs";
import { can, type Me } from "../../api/me";
import {
  useAuditSearch,
  useReport,
  type AuditFilter,
} from "../../api/insights";
import { errorText } from "../../components/Gated";
import { formatDateTime, formatNumber } from "../../lib/format";

interface Person {
  id: string | null;
  displayName: string | null;
  userPrincipalName: string | null;
}

/**
 * Security workspace (docs/11 M-301): BlueID's MFA coverage and failed sign-ins, and the latest security policy changes made here,
 * on one page with the way to each setting. Read-only; each figure comes from its owner (contract 1.23 reports, BlueAdmin's audit log).
 */
export function SecurityOverviewPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const mfa = useReport("ID", "mfaCoverage", "D30", null);
  const failed = useReport("ID", "failedSignIns", "D7", null);
  const auditRead = can(me, "AuditRead");
  const [filter] = useState<AuditFilter>(() => ({
    from: dayjs().subtract(30, "day").toISOString(),
    to: dayjs().toISOString(),
    actor: "",
    action: "policy.",
    services: ["ADMIN"],
    q: "",
  }));
  const audit = useAuditSearch(filter, null, auditRead);

  const coverage = mfa.data?.data.rows[0] as
    | {
        members?: number;
        withMfa?: number;
        percent?: number;
        required?: boolean;
      }
    | undefined;
  const failedRows = (failed.data?.data.rows ?? []) as {
    user: Person | null;
    failures: number;
    distinctIps: number;
    last: string | null;
  }[];
  const settingsLink = can(me, "SettingsRead") && (
    <Button type="link" onClick={() => navigate("/settings/security")}>
      {t("securityPage.openSettings")}
    </Button>
  );

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.security")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("securityPage.help")}
      </Typography.Paragraph>
      <Row gutter={[16, 16]}>
        <Col xs={24} lg={10}>
          <Card
            title={
              <h2 className="ba-card-title">{t("securityPage.mfa.title")}</h2>
            }
            loading={mfa.isPending}
            extra={settingsLink}
          >
            {mfa.isError && (
              <Alert type="warning" showIcon title={errorText(t, mfa.error)} />
            )}
            {coverage && (
              <Space orientation="vertical">
                <Progress
                  type="circle"
                  percent={Math.round(coverage.percent ?? 0)}
                  aria-label={t("securityPage.mfa.percent", {
                    percent: formatNumber(coverage.percent ?? 0, me.locale),
                  })}
                  format={() =>
                    `${formatNumber(coverage.percent ?? 0, me.locale)}%`
                  }
                />
                <Typography.Text>
                  {t("securityPage.mfa.count", {
                    withMfa: formatNumber(coverage.withMfa ?? 0, me.locale),
                    members: formatNumber(coverage.members ?? 0, me.locale),
                  })}
                </Typography.Text>
                <Tag color={coverage.required ? "success" : "warning"}>
                  {t(
                    coverage.required
                      ? "securityPage.mfa.required"
                      : "securityPage.mfa.notRequired",
                  )}
                </Tag>
              </Space>
            )}
          </Card>
        </Col>
        <Col xs={24} lg={14}>
          <Card
            title={
              <h2 className="ba-card-title">
                {t("securityPage.failed.title")}
              </h2>
            }
            loading={failed.isPending}
            extra={
              <Button type="link" onClick={() => navigate("/reports")}>
                {t("securityPage.allReports")}
              </Button>
            }
          >
            {failed.isError && (
              <Alert
                type="warning"
                showIcon
                title={errorText(t, failed.error)}
              />
            )}
            {failed.data && (
              <>
                <Statistic
                  title={t("securityPage.failed.people")}
                  value={failedRows.length}
                  formatter={(v) => formatNumber(Number(v), me.locale)}
                />
                {failed.data.concealed && (
                  <Typography.Paragraph type="secondary">
                    {t("securityPage.failed.concealed")}
                  </Typography.Paragraph>
                )}
                <div
                  className="ba-table-scroll ba-gap"
                  tabIndex={0}
                  role="region"
                  aria-label={t("securityPage.failed.title")}
                >
                  <Table
                    size="small"
                    pagination={false}
                    rowKey={(r) =>
                      r.user?.id ?? r.user?.userPrincipalName ?? ""
                    }
                    dataSource={failedRows.slice(0, 10)}
                    locale={{ emptyText: t("securityPage.failed.none") }}
                    columns={[
                      {
                        title: t("securityPage.failed.user"),
                        render: (_: unknown, r) =>
                          r.user?.displayName ??
                          r.user?.userPrincipalName ??
                          "",
                      },
                      {
                        title: t("securityPage.failed.failures"),
                        dataIndex: "failures",
                        render: (v: number) => formatNumber(v, me.locale),
                      },
                      {
                        title: t("securityPage.failed.ips"),
                        dataIndex: "distinctIps",
                        render: (v: number) => formatNumber(v, me.locale),
                      },
                      {
                        title: t("securityPage.failed.last"),
                        dataIndex: "last",
                        render: (v: string | null) =>
                          formatDateTime(v, me.locale, me.timeZone),
                      },
                    ]}
                  />
                </div>
              </>
            )}
          </Card>
        </Col>
        {auditRead && (
          <Col xs={24}>
            <Card
              title={
                <h2 className="ba-card-title">
                  {t("securityPage.changes.title")}
                </h2>
              }
              loading={audit.isPending}
              extra={
                <Button type="link" onClick={() => navigate("/reports/audit")}>
                  {t("securityPage.changes.all")}
                </Button>
              }
            >
              {audit.isError && (
                <Alert
                  type="warning"
                  showIcon
                  title={errorText(t, audit.error)}
                />
              )}
              {audit.data && (
                <div
                  className="ba-table-scroll"
                  tabIndex={0}
                  role="region"
                  aria-label={t("securityPage.changes.title")}
                >
                  <Table
                    size="small"
                    pagination={false}
                    rowKey="id"
                    dataSource={audit.data.items.slice(0, 10)}
                    locale={{ emptyText: t("securityPage.changes.none") }}
                    columns={[
                      {
                        title: t("audit.col.at"),
                        dataIndex: "occurredAt",
                        render: (v: string) =>
                          formatDateTime(v, me.locale, me.timeZone),
                      },
                      {
                        title: t("audit.col.actor"),
                        dataIndex: "actorName",
                        render: (v: string | null) => v ?? "",
                      },
                      {
                        title: t("audit.col.action"),
                        render: (_: unknown, r) => r.actionLabel ?? r.action,
                      },
                      {
                        title: t("audit.col.result"),
                        dataIndex: "result",
                        render: (v: string) => (
                          <Tag color={v === "SUCCESS" ? "success" : "error"}>
                            {t(`audit.result.${v}`, { defaultValue: v })}
                          </Tag>
                        ),
                      },
                    ]}
                  />
                </div>
              )}
            </Card>
          </Col>
        )}
      </Row>
    </div>
  );
}
