import { Alert, Card, Space, Spin, Statistic, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useNps, type NpsResult } from "../../api/feedback";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";
import { formatDate, formatNumber } from "../../lib/format";

/** "How likely are you to recommend …?" (docs/11 M-290): the score, by app, by week and by topic, from the surveys the products run. */
export function NpsInsights({ days, product }: { days: number; product: string | null }) {
  const { t, i18n } = useTranslation();
  const q = useNps(days, product);
  const d = q.data;
  const n = (v: number | null) => (v === null ? "—" : formatNumber(v, i18n.language));
  const score = (r: NpsResult) => (r.score === null ? t("nps.tooFew") : (r.score > 0 ? "+" : "") + n(r.score));
  const day = (v: string) => formatDate(`${v}T00:00:00Z`, i18n.language, "UTC");
  const counts = [
    { title: t("nps.score"), key: "score", render: (_: unknown, r: { result: NpsResult }) => score(r.result) },
    { title: t("nps.responses"), key: "responses", render: (_: unknown, r: { result: NpsResult }) => n(r.result.responses) },
    { title: t("nps.promoters"), key: "promoters", render: (_: unknown, r: { result: NpsResult }) => n(r.result.promoters) },
    { title: t("nps.passives"), key: "passives", render: (_: unknown, r: { result: NpsResult }) => n(r.result.passives) },
    { title: t("nps.detractors"), key: "detractors", render: (_: unknown, r: { result: NpsResult }) => n(r.result.detractors) },
  ];
  const measured = d?.products.flatMap((p) => (p.result ? [{ key: p.product, name: p.name, result: p.result }] : [])) ?? [];
  return (
    <Card
      className="ba-gap"
      title={
        <Typography.Title level={2} className="ba-h3">
          {t("nps.title")}
        </Typography.Title>
      }
    >
      <Typography.Paragraph type="secondary">{t("nps.help", { count: d?.minResponses ?? 10 })}</Typography.Paragraph>
      {q.isError && <ErrorView error={q.error} onRetry={() => void q.refetch()} />}
      {q.isPending && <Spin />}
      {d && (
        <Space orientation="vertical" className="ba-full" size="middle">
          {d.products
            .filter((p) => !p.data.ok && p.data.code !== "report_not_found")
            .map((p) => (
              <SourceState key={p.product} result={p.data} systemName={p.name} onRetry={() => void q.refetch()} />
            ))}
          {d.products.every((p) => p.data.code === "report_not_found") && <Alert role="status" type="info" showIcon title={t("nps.notProvided")} />}
          {measured.length > 0 && (
            <>
              <Statistic title={t("nps.score")} value={score(d.total)} />
              <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("nps.byProduct")}>
                <Table size="small" rowKey="key" pagination={false} dataSource={measured} columns={[{ title: t("feedback.summary.product"), dataIndex: "name" }, ...counts]} />
              </div>
              {d.weeks.length > 1 && (
                <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("nps.byWeek")}>
                  <Table size="small" rowKey="from" pagination={false} dataSource={d.weeks} columns={[{ title: t("nps.week"), key: "week", render: (_, w) => `${day(w.from)} – ${day(w.to)}` }, ...counts]} />
                </div>
              )}
              {d.topics.length > 0 && (
                <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("nps.byTopic")}>
                  <Table
                    size="small"
                    rowKey={(r) => `${r.name}:${r.topic}`}
                    pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }}
                    dataSource={d.topics}
                    columns={[{ title: t("nps.topic"), dataIndex: "topic" }, { title: t("feedback.summary.product"), dataIndex: "name" }, ...counts]}
                  />
                </div>
              )}
            </>
          )}
        </Space>
      )}
    </Card>
  );
}
