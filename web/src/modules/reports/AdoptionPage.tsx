import { useState } from "react";
import {
  Alert,
  Card,
  Col,
  Progress,
  Row,
  Segmented,
  Select,
  Space,
  Spin,
  Statistic,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { Link } from "react-router-dom";
import { useAdoption, useAdoptionHistory, type Adoption } from "../../api/insights";
import { useGroups } from "../../api/groups";
import { adoptionActions } from "../../lib/adoptionActions";
import { LineChart } from "../../components/LineChart";
import { pickerText } from "../../components/Loaded";
import { ErrorView } from "../../components/Pages";
import { formatDate, formatNumber } from "../../lib/format";
import { PartialNotice } from "../../components/PartialNotice";
import { SourceState } from "../../components/SourceState";

/** Adoption score (A-082, like Microsoft 365 Reports › Adoption Score › People experiences). */
export function AdoptionPage() {
  const { t, i18n } = useTranslation();
  const [period, setPeriod] = useState("D30");
  const [view, setView] = useState<"overview" | "actions">("overview");
  // With its name: the chosen group is not always among those the last search found.
  const [group, setGroup] = useState<{ value: string; label: string }>();
  const groupId = group?.value;
  const [groupSearch, setGroupSearch] = useState("");
  const groups = useGroups("", groupSearch, null);
  const adoption = useAdoption(period, groupId);
  const d = adoption.data;
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("adoption.title")}
      </Typography.Title>
      <Typography.Paragraph type="secondary">
        {t("adoption.intro")}
      </Typography.Paragraph>
        <Segmented
          className="ba-gap ba-pivot"
          aria-label={t("adoption.view")}
          value={view}
          onChange={(v) => setView(v as "overview" | "actions")}
          options={[
            { value: "overview", label: t("adoption.overview") },
            { value: "actions", label: t("adoption.actions") },
          ]}
        />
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
        <Select
          className="ba-filter-wide"
          showSearch
          allowClear
          filterOption={false}
          onSearch={setGroupSearch}
          labelInValue
          value={group}
          onChange={(v?: { value: string; label: string }) => setGroup(v)}
          loading={groups.isFetching}
          notFoundContent={pickerText(t, groups, groups.data?.groups.ok ?? true)}
          aria-label={t("adoption.group")}
          placeholder={t("adoption.wholeOrganization")}
          options={(groups.data?.groups.value ?? []).map((g) => ({ value: g.id, label: g.displayName }))}
        />
      </Space>
      {adoption.isError && (
        <ErrorView
          error={adoption.error}
          onRetry={() => void adoption.refetch()}
        />
      )}
      {(adoption.isPending || adoption.isPlaceholderData) && <Spin />}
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
          <PartialNotice products={d.partial ?? []} />
          {view === "actions" && <AdoptionActions d={d} />}
          {view === "overview" && (
            <>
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
                  {d.score !== null && (
                    <Typography.Text type="secondary">
                      {t("adoption.points", {
                        points: Math.round(d.categories.reduce((sum, c) => sum + (c.percent ?? 0), 0)),
                        max: d.categories.filter((c) => c.percent !== null).length * 100,
                      })}
                    </Typography.Text>
                  )}
                </Space>
              </Card>
              {!groupId && d.score !== null && <ScoreHistory period={period} after={adoption.dataUpdatedAt} />}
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
                            format={() => `${formatNumber(c.percent!, i18n.language)}%`}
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
                      {/* The details are of the whole organization, not of a chosen group. */}
                      {!groupId && c.measured && (
                        <div>
                          <Link to={`/reports/adoption/${c.key}?period=${period}`} aria-label={t("adoption.detail.openFor", { category: t(`adoption.cat.${c.key}`) })}>
                            {t("adoption.detail.open")}
                          </Link>
                        </div>
                      )}
                    </Card>
                  </Col>
                ))}
              </Row>
              <ExperienceCard d={d} onRetry={() => void adoption.refetch()} />
            </>
          )}
        </Space>
      )}
    </div>
  );
}

/** How the organization's score moved (docs/11 M-270): the days an administrator opened it. */
function ScoreHistory({ period, after }: { period: string; after: number }) {
  const { t, i18n } = useTranslation();
  const q = useAdoptionHistory(period, after);
  const days = q.data ?? [];
  if (q.isError) return <ErrorView error={q.error} onRetry={() => void q.refetch()} />;
  if (!q.data) return <Spin />;
  return (
    <Card
      title={
        <Typography.Title level={2} className="ba-h3">
          {t("adoption.history.title")}
        </Typography.Title>
      }
    >
      <Typography.Paragraph type="secondary">{t("adoption.history.help")}</Typography.Paragraph>
      {days.length < 2 ? (
        <Typography.Text>{t("adoption.history.tooFew")}</Typography.Text>
      ) : (
        <LineChart
          title={t("adoption.history.title")}
          x={days.map((d) => d.day)}
          series={[{ key: "score", label: t("adoption.score"), values: days.map((d) => d.score) }]}
          locale={i18n.language}
          formatX={(v) => formatDate(`${v}T00:00:00Z`, i18n.language, "UTC")}
        />
      )}
    </Card>
  );
}

/** Technology experience (A-082, like Adoption Score › Network connectivity): how many real-time sessions were good (contract 10.4). */
function ExperienceCard({ d, onRetry }: { d: Adoption; onRetry: () => void }) {
  const { t, i18n } = useTranslation();
  const e = d.experience;
  const n = (v: number) => v.toLocaleString(i18n.language);
  return (
    <Card
      title={
        <Typography.Title level={2} className="ba-h3">
          {t("adoption.experience.title")}
        </Typography.Title>
      }
    >
      <Typography.Paragraph type="secondary">
        {t("adoption.experience.help")}
      </Typography.Paragraph>
      {e.sources.map((s) => (
        <SourceState
          key={s.system}
          result={s}
          systemName={t(`systems.${s.system}`)}
          onRetry={onRetry}
        />
      ))}
      {e.goodPercent !== null ? (
        <>
          <Progress
            percent={e.goodPercent}
            format={() => `${n(e.goodPercent!)}%`}
            aria-label={t("adoption.experience.good")}
          />
          <Typography.Text>
            {t("adoption.experience.summary", {
              good: n(e.sessions - e.poorSessions),
              total: n(e.sessions),
              poor: n(e.poorSessions),
            })}
          </Typography.Text>
          <br />
          <Typography.Text type="secondary">
            {t("adoption.measuredBy", { products: e.products.join(", ") })}
          </Typography.Text>
        </>
      ) : (
        <Typography.Text type="secondary">
          {e.products.length > 0
            ? t("adoption.experience.noSessions")
            : t("adoption.experience.notMeasured")}
        </Typography.Text>
      )}
    </Card>
  );
}

/** The Actions view: what to do about the weakest categories (A-082). */
function AdoptionActions({ d }: { d: Adoption }) {
  const { t, i18n } = useTranslation();
  const actions = adoptionActions(d.categories, d.people.value);
  if (actions.length === 0) {
    return (
      <Alert
        role="status"
        type="success"
        showIcon
        title={t("adoption.noActions")}
      />
    );
  }
  return (
    <Row gutter={[16, 16]}>
      {actions.map((a) => (
        <Col key={a.category} xs={24} md={12}>
          <Card
            title={
              <Typography.Title level={2} className="ba-h3">
                {t("adoption.actionTitle", {
                  category: t(`adoption.cat.${a.category}`),
                })}
              </Typography.Title>
            }
            extra={
              <Tag color={a.priority === "high" ? "error" : "warning"}>
                {t(`adoption.priority.${a.priority}`)}
              </Tag>
            }
          >
            <Typography.Paragraph>
              {a.inactive === null
                ? t("adoption.actionPercent", { percent: formatNumber(a.percent, i18n.language) })
                : t("adoption.actionInactive", {
                    percent: formatNumber(a.percent, i18n.language),
                    count: a.inactive,
                  })}
            </Typography.Paragraph>
            <Typography.Paragraph type="secondary">
              {t(`adoption.actionHelp.${a.category}`)}
            </Typography.Paragraph>
            <Space wrap>
              <Link to="/billing/licenses">{t("adoption.checkLicenses")}</Link>
              <Link to="/reports">{t("adoption.usageReports")}</Link>
            </Space>
          </Card>
        </Col>
      ))}
    </Row>
  );
}
