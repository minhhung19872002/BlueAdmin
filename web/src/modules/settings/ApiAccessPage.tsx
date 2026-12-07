import { Alert, Card, Descriptions, Space, Spin, Typography } from "antd";
import { useQuery } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import { http } from "../../api/client";
import { ErrorView } from "../../components/Pages";

interface ApiAccess {
  enabled: boolean;
  issuer: string;
  deviceEndpoint: string;
  tokenEndpoint: string;
  clientId: string | null;
  scope: string;
  resource: string;
  apiBase: string;
  openApiUrl: string;
}

/** Admin API for scripts (A-009): how to get a BlueID token by device code and call /api with it, like Cloud Shell / Graph PowerShell. */
export function ApiAccessPage() {
  const { t } = useTranslation();
  const q = useQuery({
    queryKey: ["api-access"],
    queryFn: ({ signal }) => http.get<ApiAccess>("/api/api-access", signal),
  });
  const d = q.data;
  const sample = d
    ? [
        `curl -X POST ${d.deviceEndpoint} -d client_id=${d.clientId ?? ""} -d "scope=${d.scope}" -d resource=${d.resource}`,
        `# ${t("apiAccess.sampleOpen")}`,
        `curl -X POST ${d.tokenEndpoint} -d grant_type=urn:ietf:params:oauth:grant-type:device_code -d client_id=${d.clientId ?? ""} -d device_code=<device_code>`,
        `curl -H "Authorization: Bearer <access_token>" ${d.apiBase}/me`,
      ].join("\n")
    : "";
  return (
    <div className="ba-page ba-api-access">
      <Typography.Title level={1} className="ba-h1">
        {t("apiAccess.title")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("apiAccess.intro")}
      </Typography.Paragraph>
      {q.isPending && <Spin />}
      {q.isError && (
        <ErrorView error={q.error} onRetry={() => void q.refetch()} />
      )}
      {d && (
        <Space orientation="vertical" className="ba-full" size="large">
          {!d.enabled && (
            <Alert
              role="status"
              type="info"
              showIcon
              title={t("apiAccess.disabled")}
            />
          )}
          <Card
            title={<h2 className="ba-card-title">{t("apiAccess.signIn")}</h2>}
          >
            <Descriptions column={1} size="small">
              <Descriptions.Item label={t("apiAccess.issuer")}>
                <Typography.Text code copyable>
                  {d.issuer}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t("apiAccess.clientId")}>
                <Typography.Text code copyable>
                  {d.clientId ?? "—"}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t("apiAccess.scope")}>
                <Typography.Text code copyable>
                  {d.scope}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t("apiAccess.resource")}>
                <Typography.Text code copyable>
                  {d.resource}
                </Typography.Text>
              </Descriptions.Item>
              <Descriptions.Item label={t("apiAccess.apiBase")}>
                <Typography.Text code copyable>
                  {d.apiBase}
                </Typography.Text>
              </Descriptions.Item>
            </Descriptions>
            <Typography.Paragraph>{t("apiAccess.steps")}</Typography.Paragraph>
            <pre
              className="ba-code"
              tabIndex={0}
              aria-label={t("apiAccess.sample")}
            >
              {sample}
            </pre>
            <Typography.Paragraph type="secondary">
              {t("apiAccess.rules")}
            </Typography.Paragraph>
          </Card>
          <Card
            title={
              <h2 className="ba-card-title">{t("apiAccess.reference")}</h2>
            }
          >
            <Typography.Paragraph>
              {t("apiAccess.referenceHelp")}
            </Typography.Paragraph>
            <Typography.Link href={d.openApiUrl} target="_blank" rel="noopener">
              {t("apiAccess.openApi")}
            </Typography.Link>
          </Card>
        </Space>
      )}
    </div>
  );
}
