import { useEffect, useState } from "react";
import {
  Alert,
  Button,
  Rate,
  Segmented,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import {
  feedbackKinds,
  moreFeedback,
  useProductFeedback,
  type FeedbackRow,
} from "../../api/feedback";
import { errorText } from "../../components/Gated";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";
import { FeedbackSummary } from "./FeedbackSummary";

const kindColor = {
  PROBLEM: "error",
  SUGGESTION: "processing",
  PRAISE: "success",
} as const;

/**
 * Product feedback (A-103, like Health › Product feedback): what people sent from inside the products. Who sent it shows only when
 * they allowed admins to contact them.
 */
export function ProductFeedbackPage() {
  const { t, i18n } = useTranslation();
  const [days, setDays] = useState(30);
  const [kind, setKind] = useState<string | null>(null);
  const feedback = useProductFeedback(days, kind);
  const d = feedback.data;
  const [extra, setExtra] = useState<FeedbackRow[]>([]);
  const [cursors, setCursors] = useState<Record<string, string>>({});
  const [loading, setLoading] = useState<string | null>(null);
  const [moreError, setMoreError] = useState<string | null>(null);
  useEffect(() => {
    setExtra([]);
    setCursors(d?.cursors ?? {});
    setMoreError(null);
  }, [d]);
  const rows = [...(d?.items ?? []), ...extra].sort((a, b) =>
    b.item.submittedAt.localeCompare(a.item.submittedAt),
  );
  const more = (service: string) => {
    if (!d) return;
    setLoading(service);
    moreFeedback(days, kind, service, cursors[service], d.to)
      .then(
        (r) => {
          setExtra((x) => [...x, ...r.items]);
          setCursors((c) => {
            const next = { ...c };
            if (r.cursors[service]) next[service] = r.cursors[service];
            else delete next[service];
            return next;
          });
        },
        (e: unknown) => setMoreError(errorText(t, e)),
      )
      .finally(() => setLoading(null));
  };
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.health.feedback")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("feedback.intro")}
      </Typography.Paragraph>
      <Space className="ba-toolbar" wrap>
        <Segmented
          aria-label={t("feedback.period")}
          value={days}
          onChange={(v) => setDays(Number(v))}
          options={[7, 30, 90].map((n) => ({
            value: n,
            label: t("feedback.days", { count: n }),
          }))}
        />
        <Select
          allowClear
          className="ba-filter-select"
          aria-label={t("feedback.kind")}
          placeholder={t("feedback.allKinds")}
          value={kind}
          onChange={(v: string | undefined) => setKind(v ?? null)}
          options={feedbackKinds.map((k) => ({
            value: k,
            label: t(`feedback.kinds.${k}`),
          }))}
        />
      </Space>
      {feedback.isError && (
        <ErrorView
          error={feedback.error}
          onRetry={() => void feedback.refetch()}
        />
      )}
      {d?.sources
        .filter((s) => s.state !== "Ok")
        .map((s) =>
          s.state === "NotFound" ? (
            <Alert
              key={s.system}
              role="status"
              type="info"
              showIcon
              className="ba-gap"
              title={t("feedback.notProvided", {
                system: t(`systems.${s.system}`),
              })}
            />
          ) : (
            <SourceState
              key={s.system}
              result={s}
              systemName={t(`systems.${s.system}`)}
              onRetry={() => void feedback.refetch()}
            />
          ),
        )}
      <FeedbackSummary rows={rows} />
      {moreError && (
        <Alert type="error" showIcon className="ba-gap" title={moreError} />
      )}
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("nav.health.feedback")}
      >
        <Table<FeedbackRow>
          rowKey={(r) => r.service + ":" + r.item.id}
          size="small"
          loading={feedback.isFetching}
          pagination={{ pageSize: 50, hideOnSinglePage: true }}
          dataSource={rows}
          locale={{ emptyText: t("feedback.none") }}
          columns={[
            {
              title: t("feedback.col.submitted"),
              key: "at",
              render: (_, r) =>
                new Date(r.item.submittedAt).toLocaleString(i18n.language),
            },
            { title: t("feedback.col.product"), dataIndex: "serviceName" },
            {
              title: t("feedback.kind"),
              key: "kind",
              render: (_, r) => (
                <Tag color={kindColor[r.item.kind]}>
                  {t(`feedback.kinds.${r.item.kind}`)}
                </Tag>
              ),
            },
            {
              title: t("feedback.col.rating"),
              key: "rating",
              render: (_, r) =>
                r.item.rating === null ? (
                  "—"
                ) : (
                  <Rate
                    disabled
                    value={r.item.rating}
                    aria-label={t("feedback.rating", {
                      count: r.item.rating,
                    })}
                  />
                ),
            },
            {
              title: t("feedback.col.text"),
              key: "text",
              render: (_, r) => (
                <>
                  <Typography.Paragraph>{r.item.text}</Typography.Paragraph>
                  <Typography.Text type="secondary">
                    {[
                      r.item.areaLabel ?? r.item.area,
                      r.item.platform,
                      r.item.appVersion,
                    ]
                      .filter(Boolean)
                      .join(" · ")}
                  </Typography.Text>
                </>
              ),
            },
            {
              title: t("feedback.col.from"),
              key: "user",
              render: (_, r) =>
                r.item.user ? (
                  (r.item.user.userPrincipalName ??
                  r.item.user.displayName ??
                  r.item.user.id)
                ) : (
                  <Typography.Text type="secondary">
                    {t("feedback.anonymous")}
                  </Typography.Text>
                ),
            },
          ]}
        />
      </div>
      {Object.keys(cursors).length > 0 && (
        <Space className="ba-pager" wrap>
          {Object.keys(cursors).map((service) => (
            <Button
              key={service}
              loading={loading === service}
              onClick={() => more(service)}
            >
              {t("feedback.more", { system: t(`systems.${service}`) })}
            </Button>
          ))}
        </Space>
      )}
    </div>
  );
}
