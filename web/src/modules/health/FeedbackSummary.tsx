import { Card, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import type { FeedbackRow } from "../../api/feedback";

interface SummaryRow {
  key: string;
  serviceName: string;
  area: string;
  count: number;
  rated: number;
  ratingSum: number;
  PROBLEM: number;
  SUGGESTION: number;
  PRAISE: number;
}

/** Feedback per product and area with the average rating and the mix of kinds (docs/11 M-290), over the rows loaded below. */
export function feedbackSummary(rows: FeedbackRow[], noArea: string): SummaryRow[] {
  const by = new Map<string, SummaryRow>();
  for (const r of rows) {
    const area = r.item.areaLabel ?? r.item.area ?? noArea;
    const key = `${r.service}\u0000${area}`;
    const s = by.get(key) ?? { key, serviceName: r.serviceName, area, count: 0, rated: 0, ratingSum: 0, PROBLEM: 0, SUGGESTION: 0, PRAISE: 0 };
    s.count++;
    s[r.item.kind]++;
    if (r.item.rating !== null) {
      s.rated++;
      s.ratingSum += r.item.rating;
    }
    by.set(key, s);
  }
  return [...by.values()].sort((a, b) => b.count - a.count || a.serviceName.localeCompare(b.serviceName));
}

export function FeedbackSummary({ rows }: { rows: FeedbackRow[] }) {
  const { t, i18n } = useTranslation();
  const data = feedbackSummary(rows, t("feedback.summary.noArea"));
  if (data.length === 0) return null;
  const n = (v: number) => v.toLocaleString(i18n.language);
  return (
    <Card className="ba-gap" title={<h2 className="ba-card-title">{t("feedback.summary.title")}</h2>}>
      <Typography.Paragraph type="secondary">{t("feedback.summary.help")}</Typography.Paragraph>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("feedback.summary.title")}>
        <Table<SummaryRow>
          size="small"
          rowKey="key"
          pagination={false}
          dataSource={data}
          columns={[
            { title: t("feedback.summary.product"), dataIndex: "serviceName" },
            { title: t("feedback.summary.area"), dataIndex: "area" },
            { title: t("feedback.summary.count"), dataIndex: "count", render: (v: number) => n(v) },
            {
              title: t("feedback.summary.average"),
              key: "avg",
              render: (_, r) => (r.rated === 0 ? "" : (r.ratingSum / r.rated).toLocaleString(i18n.language, { maximumFractionDigits: 1 })),
            },
            { title: t("feedback.kinds.PROBLEM"), dataIndex: "PROBLEM", render: (v: number) => n(v) },
            { title: t("feedback.kinds.SUGGESTION"), dataIndex: "SUGGESTION", render: (v: number) => n(v) },
            { title: t("feedback.kinds.PRAISE"), dataIndex: "PRAISE", render: (v: number) => n(v) },
          ]}
        />
      </div>
    </Card>
  );
}
