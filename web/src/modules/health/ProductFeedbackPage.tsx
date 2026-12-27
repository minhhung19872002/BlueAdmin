import { useEffect, useRef, useState } from "react";
import {
  Alert,
  Button,
  Drawer,
  Rate,
  Segmented,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { useSearchParams } from "react-router-dom";
import {
  feedbackExportUrl,
  feedbackKinds,
  moreFeedback,
  useProductFeedback,
  type FeedbackRow,
} from "../../api/feedback";
import { ExportButton } from "../../components/ExportButton";
import { errorText } from "../../components/Gated";
import { Fact, Facts } from "../../components/Facts";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { FeedbackSummary } from "./FeedbackSummary";
import { NpsInsights } from "./NpsInsights";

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
  const { t } = useTranslation();
  const { moment } = useWhen();
  const [days, setDays] = useState(30);
  const [kind, setKind] = useState<string | null>(null);
  const [product, setProduct] = useState<string | null>(null);
  const [open, setOpen] = useState<FeedbackRow | null>(null);
  // Feedback and Insights are two tabs, as in the Microsoft 365 admin center.
  const [params, setParams] = useSearchParams();
  const insights = params.get("tab") === "insights";
  const feedback = useProductFeedback(days, kind, product);
  const d = feedback.data;
  const [extra, setExtra] = useState<FeedbackRow[]>([]);
  const [cursors, setCursors] = useState<Record<string, string>>({});
  const [loading, setLoading] = useState<string | null>(null);
  const [moreError, setMoreError] = useState<string | null>(null);
  // The answer on screen: a next page that arrives after the filters changed belongs to the one before.
  const shown = useRef(d);
  useEffect(() => {
    shown.current = d;
    setLoading(null);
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
    setMoreError(null);
    moreFeedback(days, kind, service, cursors[service], d.to)
      .then(
        (r) => {
          if (shown.current !== d) return;
          setExtra((x) => [...x, ...r.items]);
          setCursors((c) => {
            const next = { ...c };
            if (r.cursors[service]) next[service] = r.cursors[service];
            else delete next[service];
            return next;
          });
        },
        (e: unknown) => {
          if (shown.current === d) setMoreError(errorText(t, e));
        },
      )
      .finally(() => {
        if (shown.current === d) setLoading(null);
      });
  };
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.health.feedback")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("feedback.intro")}
      </Typography.Paragraph>
      <Segmented
        className="ba-pivot"
        aria-label={t("nav.health.feedback")}
        value={insights ? "insights" : "feedback"}
        onChange={(v) => setParams(v === "insights" ? { tab: "insights" } : {})}
        options={[
          { value: "feedback", label: t("feedback.tab.feedback") },
          { value: "insights", label: t("feedback.tab.insights") },
        ]}
      />
      <div className="ba-command-row">
      <Space className="ba-toolbar ba-commands" wrap>
        <ExportButton href={feedbackExportUrl(days, kind, product)}>
          {t("feedback.export")}
        </ExportButton>
      </Space>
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
        <Select
          allowClear
          className="ba-filter-select"
          aria-label={t("feedback.col.product")}
          placeholder={t("feedback.allProducts")}
          value={product}
          onChange={(v: string | undefined) => setProduct(v ?? null)}
          options={["MAIL", "CHAT", "DRIVE", "OFFICE"].map((s) => ({
            value: s,
            label: t(`systems.${s}`),
          }))}
        />
      </Space>
      </div>
      <Loaded query={feedback} />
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
      {insights && <NpsInsights days={days} product={product} />}
      {insights && !feedback.isError && <FeedbackSummary rows={rows} loading={feedback.isFetching} />}
      {moreError && (
        <Alert type="error" showIcon className="ba-gap" title={moreError} />
      )}
      {!insights && !feedback.isError && <div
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
                moment(r.item.submittedAt),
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
                  <Button type="link" className="ba-link-cell" onClick={() => setOpen(r)}>
                    {r.item.text.length > 160 ? r.item.text.slice(0, 160) + "…" : r.item.text}
                  </Button>
                  <br />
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
      </div>}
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
      <Drawer open={!!open} size={480} title={t("feedback.details")} onClose={() => setOpen(null)}>
        {open && (
          <>
            <Typography.Paragraph className="ba-pre">{open.item.text}</Typography.Paragraph>
            <Facts>
              <Fact label={t("feedback.col.product")}>{open.serviceName}</Fact>
              <Fact label={t("feedback.kind")}>{t(`feedback.kinds.${open.item.kind}`)}</Fact>
              <Fact label={t("feedback.col.submitted")}>{moment(open.item.submittedAt)}</Fact>
              <Fact label={t("feedback.col.rating")}>{open.item.rating === null ? t("feedback.notRated") : t("feedback.rating", { count: open.item.rating })}</Fact>
              <Fact label={t("feedback.summary.area")}>{open.item.areaLabel ?? open.item.area ?? t("feedback.summary.noArea")}</Fact>
              {(open.item.platform || open.item.appVersion) && (
                <Fact label={t("feedback.app")}>{[open.item.platform, open.item.appVersion].filter(Boolean).join(" · ")}</Fact>
              )}
              <Fact label={t("feedback.col.from")}>
                {open.item.user ? (open.item.user.userPrincipalName ?? open.item.user.displayName ?? open.item.user.id) : t("feedback.anonymous")}
              </Fact>
            </Facts>
          </>
        )}
      </Drawer>
    </div>
  );
}
