import { useState } from "react";
import { Alert, Card, Progress, Segmented, Space, Spin, Statistic, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { Link, useParams, useSearchParams } from "react-router-dom";
import { useAdoptionCategory, useAdoptionHistory, type AdoptionBreakdown, type AdoptionCategoryDetails, type AdoptionGroup } from "../../api/insights";
import { LineChart } from "../../components/LineChart";
import { ErrorView } from "../../components/Pages";
import { PartialNotice } from "../../components/PartialNotice";
import { SourceState } from "../../components/SourceState";
import { adoptionActions } from "../../lib/adoptionActions";
import { formatDate, formatNumber } from "../../lib/format";

const periods = ["D7", "D30"];

/** One category of the adoption score (docs/11 M-271, like Adoption Score › Communication in the Microsoft 365 admin center). */
export function AdoptionCategoryPage() {
  const { t, i18n } = useTranslation();
  const category = useParams().category ?? "";
  const [params, setParams] = useSearchParams();
  const asked = params.get("period") ?? "";
  const period = periods.includes(asked) ? asked : "D30";
  const q = useAdoptionCategory(category, period);
  const d = q.data;
  const retry = () => void q.refetch();
  const known = i18n.exists(`adoption.cat.${category}`);
  const percent = (v: number) => `${formatNumber(v, i18n.language)}%`;
  const bar = (v: number, name: string) => <Progress percent={v} format={() => percent(v)} aria-label={name} />;
  const measured = d?.products.some((p) => p.measured) ?? false;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {known ? t(`adoption.cat.${category}`) : t("adoption.title")}
      </Typography.Title>
      {known && <Typography.Paragraph type="secondary">{t(`adoption.catHelp.${category}`)}</Typography.Paragraph>}
      <Space className="ba-toolbar" wrap>
        <Segmented
          aria-label={t("adoption.period")}
          value={period}
          onChange={(v) => setParams({ period: String(v) }, { replace: true })}
          options={periods.map((p) => ({ value: p, label: t(`reports.periods.${p}`) }))}
        />
      </Space>
      {q.isError && <ErrorView error={q.error} onRetry={retry} />}
      {(q.isPending || q.isPlaceholderData) && <Spin />}
      {d && (
        <Space orientation="vertical" className="ba-full" size="large">
          <SourceState result={d.people} systemName="BlueID" onRetry={retry} />
          <PartialNotice products={d.products.filter((p) => p.partial).map((p) => p.name)} />
          {d.products
            .filter((p) => !p.data.ok && p.data.code !== "report_not_found")
            .map((p) => (
              <SourceState key={p.product} result={p.data} systemName={p.name} onRetry={retry} />
            ))}
          <Section title={t("adoption.detail.insight")}>
            {measured && d.percent !== null ? (
              <>
                <Statistic title={t("adoption.detail.share")} value={percent(d.percent)} />
                {bar(d.percent, t("adoption.detail.share"))}
                <Typography.Text>
                  {t("adoption.detail.ofPeople", { active: formatNumber(d.activeUsers, i18n.language), total: formatNumber(d.people.value ?? 0, i18n.language) })}
                </Typography.Text>
              </>
            ) : (
              <Typography.Text type="secondary">{measured ? t("adoption.active", { count: d.activeUsers }) : t("adoption.notMeasured")}</Typography.Text>
            )}
          </Section>
          {measured && <Trend category={category} period={period} after={q.dataUpdatedAt} />}
          <Section title={t("adoption.detail.byProduct")} help={t("adoption.detail.byProductHelp")}>
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("adoption.detail.byProduct")}>
              <Table
                size="small"
                rowKey="product"
                pagination={false}
                dataSource={d.products.filter((p) => p.data.ok || p.data.code === "report_not_found")}
                columns={[
                  { title: t("adoption.detail.product"), dataIndex: "name" },
                  { title: t("adoption.detail.activePeople"), key: "active", render: (_, p) => (p.measured ? formatNumber(p.activeUsers, i18n.language) : t("adoption.detail.notMeasured")) },
                  { title: t("adoption.detail.share"), key: "share", className: "ba-col-text", render: (_, p) => (p.percent === null ? null : bar(p.percent, p.name)) },
                ]}
              />
            </div>
          </Section>
          {measured && <Frequency d={d} />}
          {measured && <Groups d={d} onRetry={retry} bar={bar} />}
          {measured && d.percent !== null && <Impact d={d} percent={d.percent} />}
        </Space>
      )}
    </div>
  );
}

function Section({ title, help, children }: { title: string; help?: string; children: React.ReactNode }) {
  return (
    <Card
      title={
        <Typography.Title level={2} className="ba-h3">
          {title}
        </Typography.Title>
      }
    >
      {help && <Typography.Paragraph type="secondary">{help}</Typography.Paragraph>}
      {children}
    </Card>
  );
}

/** The share of people in the category on the days the score was kept. */
function Trend({ category, period, after }: { category: string; period: string; after: number }) {
  const { t, i18n } = useTranslation();
  const q = useAdoptionHistory(period, after);
  const days = (q.data ?? []).filter((d) => d.categories[category] !== undefined);
  return (
    <Section title={t("adoption.detail.trend")} help={t("adoption.detail.trendHelp")}>
      {q.isError ? (
        <ErrorView error={q.error} onRetry={() => void q.refetch()} />
      ) : !q.data ? (
        <Spin />
      ) : days.length < 2 ? (
        <Typography.Text>{t("adoption.history.tooFew")}</Typography.Text>
      ) : (
        <LineChart
          title={t("adoption.detail.share")}
          unit="percent"
          x={days.map((d) => d.day)}
          series={[{ key: category, label: t(`adoption.cat.${category}`), values: days.map((d) => d.categories[category]) }]}
          locale={i18n.language}
          formatX={(v) => formatDate(`${v}T00:00:00Z`, i18n.language, "UTC")}
        />
      )}
    </Section>
  );
}

function Frequency({ d }: { d: AdoptionCategoryDetails }) {
  const { t, i18n } = useTranslation();
  const n = (v: number) => formatNumber(v, i18n.language);
  return (
    <Section title={t("adoption.detail.frequency")} help={t("adoption.detail.frequencyHelp")}>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("adoption.detail.frequency")}>
        <Table
          size="small"
          rowKey="from"
          pagination={false}
          dataSource={d.frequency}
          columns={[
            { title: t("adoption.detail.daysActive"), key: "days", render: (_, f) => (f.from === f.to ? n(f.from) : t("adoption.detail.range", { from: n(f.from), to: n(f.to) })) },
            { title: t("adoption.detail.activePeople"), key: "people", render: (_, f) => n(f.people) },
          ]}
        />
      </div>
    </Section>
  );
}

/** Group level aggregates: the share of people per department, office or country; small groups are only counted. */
function Groups({ d, onRetry, bar }: { d: AdoptionCategoryDetails; onRetry: () => void; bar: (v: number, name: string) => React.ReactNode }) {
  const { t, i18n } = useTranslation();
  const [by, setBy] = useState<AdoptionBreakdown["attribute"]>("department");
  const shown = d.groups.value?.find((g) => g.attribute === by);
  const countries = new Intl.DisplayNames([i18n.language], { type: "region", fallback: "code" });
  const name = (g: AdoptionGroup) => (by === "country" && /^[A-Za-z]{2}$/.test(g.name) ? countries.of(g.name.toUpperCase()) ?? g.name : g.name);
  return (
    <Section title={t("adoption.detail.groups")} help={t("adoption.detail.groupsHelp")}>
      {!d.groups.ok ? (
        <SourceState result={d.groups} systemName="BlueID" onRetry={onRetry} />
      ) : d.tooManyPeople ? (
        <Alert role="status" type="info" showIcon title={t("adoption.detail.tooManyPeople")} />
      ) : (
        <>
          <Segmented
            className="ba-gap"
            aria-label={t("adoption.detail.groupBy")}
            value={by}
            onChange={(v) => setBy(v as AdoptionBreakdown["attribute"])}
            options={(["department", "office", "country"] as const).map((v) => ({ value: v, label: t(`adoption.detail.by.${v}`) }))}
          />
          {shown && shown.groups.length > 0 ? (
            <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("adoption.detail.groups")}>
              <Table<AdoptionGroup>
                size="small"
                rowKey="name"
                pagination={{ pageSize: 20, hideOnSinglePage: true, showSizeChanger: false }}
                dataSource={shown.groups}
                columns={[
                  { title: t(`adoption.detail.by.${by}`), key: "name", className: "ba-col-text", render: (_, g) => name(g) },
                  { title: t("adoption.detail.members"), key: "people", render: (_, g) => formatNumber(g.people, i18n.language) },
                  { title: t("adoption.detail.activePeople"), key: "active", render: (_, g) => formatNumber(g.activeUsers, i18n.language) },
                  { title: t("adoption.detail.share"), key: "share", className: "ba-col-text", render: (_, g) => bar(g.percent, name(g)) },
                ]}
              />
            </div>
          ) : (
            <Typography.Paragraph>{t("adoption.detail.noGroups")}</Typography.Paragraph>
          )}
          {shown && shown.hidden > 0 && <Typography.Text type="secondary">{t("adoption.detail.hidden", { count: shown.hidden })}</Typography.Text>}
        </>
      )}
    </Section>
  );
}

/** "How can I impact my score?" */
function Impact({ d, percent }: { d: AdoptionCategoryDetails; percent: number }) {
  const { t, i18n } = useTranslation();
  const [action] = adoptionActions([{ key: d.category, measured: true, activeUsers: d.activeUsers, percent, products: [] }], d.people.value);
  return (
    <Section title={t("adoption.detail.impact")}>
      <Typography.Paragraph>
        {action?.inactive != null
          ? t("adoption.actionInactive", { percent: formatNumber(percent, i18n.language), count: action.inactive })
          : t("adoption.detail.goingWell")}
      </Typography.Paragraph>
      <Typography.Paragraph type="secondary">{t(`adoption.actionHelp.${d.category}`)}</Typography.Paragraph>
      <Space wrap>
        <Link to="/reports/messages">{t("adoption.detail.message")}</Link>
        <Link to="/billing/licenses">{t("adoption.checkLicenses")}</Link>
        <Link to="/reports">{t("adoption.usageReports")}</Link>
      </Space>
    </Section>
  );
}
