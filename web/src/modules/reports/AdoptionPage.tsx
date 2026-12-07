import { useState } from "react";
import {
  Alert,
  Card,
  Col,
  Progress,
  Row,
  Segmented,
  Space,
  Spin,
  Statistic,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useAdoption } from "../../api/insights";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";

/** Adoption score (A-082, like Microsoft 365 Reports › Adoption Score › People experiences). */
export function AdoptionPage() {
  const { t } = useTranslation();
  const [period, setPeriod] = useState("D30");
  const adoption = useAdoption(period);
  const d = adoption.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("adoption.title")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("adoption.intro")}
      </Typography.Paragraph>
      <Space className="ba-toolbar" wrap>
        <Segmented
          aria-label={t("adoption.period")}
          value={period}
          onChange={(v) => setPeriod(String(v))}
          options={["D7", "D30"].map((p) => ({
            value: p,
            label: t(`reports.periods.${p}`),
          }))}
        />
      </Space>
      {adoption.isError && (
        <ErrorView
          error={adoption.error}
          onRetry={() => void adoption.refetch()}
        />
      )}
      {adoption.isPending && <Spin />}
      {d && (
        <Space orientation="vertical" className="ba-full" size="large">
          <SourceState
            result={d.people}
            systemName="BlueID"
            onRetry={() => void adoption.refetch()}
          />
          {d.sources
            .filter((s) => s.state !== "Ok")
            .map((s) =>
              s.code === "report_not_found" ? (
                <Alert
                  key={s.system}
                  role="status"
                  type="info"
                  showIcon
                  title={t("adoption.notProvided", {
                    system: t(`systems.${s.system}`),
                  })}
                />
              ) : (
                <SourceState
                  key={s.system}
                  result={s}
                  systemName={t(`systems.${s.system}`)}
                  onRetry={() => void adoption.refetch()}
                />
              ),
            )}
          <Card>
            <Space size="large" wrap>
              <Statistic
                title={t("adoption.score")}
                value={d.score ?? "—"}
                suffix={d.score !== null ? t("adoption.outOf") : undefined}
              />
              {d.people.value != null && (
                <Typography.Text type="secondary">
                  {t("adoption.people", { count: d.people.value })}
                </Typography.Text>
              )}
            </Space>
          </Card>
          <Row gutter={[16, 16]}>
            {d.categories.map((c) => (
              <Col key={c.key} xs={24} md={12} xl={8}>
                <Card
                  title={
                    <Typography.Title level={2} className="ba-h3">
                      {t(`adoption.cat.${c.key}`)}
                    </Typography.Title>
                  }
                >
                  <Typography.Paragraph type="secondary">
                    {t(`adoption.catHelp.${c.key}`)}
                  </Typography.Paragraph>
                  {c.measured && c.percent !== null ? (
                    <>
                      <Progress
                        percent={c.percent}
                        aria-label={t(`adoption.cat.${c.key}`)}
                      />
                      <Typography.Text>
                        {t("adoption.active", { count: c.activeUsers })}
                      </Typography.Text>
                      <br />
                      <Typography.Text type="secondary">
                        {t("adoption.measuredBy", {
                          products: c.products.join(", "),
                        })}
                      </Typography.Text>
                    </>
                  ) : (
                    <Typography.Text type="secondary">
                      {t("adoption.notMeasured")}
                    </Typography.Text>
                  )}
                </Card>
              </Col>
            ))}
          </Row>
        </Space>
      )}
    </div>
  );
}
