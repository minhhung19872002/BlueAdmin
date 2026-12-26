import { useState } from "react";
import {
  Button,
  Card,
  Col,
  Drawer,
  Input,
  Row,
  Segmented,
  Select,
  Space,
  Spin,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import { useBilling, type BilledProduct } from "../../api/billing";
import { SourceState } from "../../components/SourceState";
import { ErrorView } from "../../components/Pages";

const categoryOf: Record<string, string> = {
  MAIL: "communication",
  CHAT: "communication",
  DRIVE: "files",
  OFFICE: "productivity",
};

const owned = (p: BilledProduct) =>
  p.skus.some((s) => s.seats.state === "Ok" && !!s.seats.value);

/**
 * Marketplace (A-043): the Blue products this platform offers (operator configuration), which ones the organization owns
 * (BlueID's subscriptions), and "Buy" — a purchase request to the operator, as on Your products (no online payment).
 */
export function MarketplacePage() {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const billing = useBilling();
  const [view, setView] = useState<"all" | "owned">("all");
  const [search, setSearch] = useState("");
  const [sort, setSort] = useState<"name" | "category">("name");
  const [open, setOpen] = useState<BilledProduct | null>(null);
  if (billing.isError)
    return (
      <ErrorView error={billing.error} onRetry={() => void billing.refetch()} />
    );
  const d = billing.data;
  const category = (p: BilledProduct) =>
    t(`marketplace.category.${categoryOf[p.key] ?? "other"}`);
  const q = search.trim().toLowerCase();
  const products = (d?.products ?? [])
    .filter((p) => view === "all" || owned(p))
    .filter(
      (p) =>
        !q ||
        p.name.toLowerCase().includes(q) ||
        p.skus.some((s) => s.sku.toLowerCase().includes(q)),
    )
    .sort(
      (a, b) =>
        (sort === "category" ? category(a).localeCompare(category(b)) : 0) ||
        a.name.localeCompare(b.name),
    );

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.billing.marketplace")}
      </Typography.Title>
      <Typography.Paragraph>{t("marketplace.help")}</Typography.Paragraph>
      {d && (
        <SourceState
          result={d.subscriptions}
          systemName={t("systems.ID")}
          onRetry={() => void billing.refetch()}
        />
      )}
        <Segmented
          className="ba-gap ba-pivot"
          value={view}
          onChange={(v) => setView(v as "all" | "owned")}
          options={[
            { value: "all", label: t("marketplace.all") },
            { value: "owned", label: t("marketplace.owned") },
          ]}
        />
      <div className="ba-command-row">
      <Space wrap className="ba-toolbar">
        <Select
          aria-label={t("marketplace.sort")}
          className="ba-filter-select"
          value={sort}
          showSearch={{ optionFilterProp: "label" }}
          onChange={setSort}
          options={[
            { value: "name", label: t("marketplace.sortName") },
            { value: "category", label: t("marketplace.sortCategory") },
          ]}
        />
      </Space>
        <Input.Search
          allowClear
          className="ba-search-inline"
          aria-label={t("marketplace.search")}
          placeholder={t("marketplace.search")}
          onChange={(e) => setSearch(e.target.value)}
        />
      </div>
      {billing.isPending && <Spin />}
      {d && products.length === 0 && (
        <Typography.Paragraph>{t("common.noResults")}</Typography.Paragraph>
      )}
      <Row gutter={[16, 16]}>
        {products.map((p) => (
          <Col key={p.key} xs={24} md={12} xl={8}>
            <Card title={<h2 className="ba-card-title">{p.name}</h2>}>
              <Space wrap>
                <Typography.Text type="secondary">
                  {category(p)}
                </Typography.Text>
                {owned(p) && (
                  <Tag color="success">{t("marketplace.ownedTag")}</Tag>
                )}
              </Space>
              <Typography.Paragraph>
                {t(`marketplace.desc.${p.key}`, {
                  defaultValue: t("marketplace.descDefault", { name: p.name }),
                })}
              </Typography.Paragraph>
              <Button
                onClick={() => setOpen(p)}
                aria-label={t("marketplace.details", { name: p.name })}
              >
                {t("marketplace.detailsShort")}
              </Button>
            </Card>
          </Col>
        ))}
      </Row>
      <Drawer
        open={!!open}
        size={480}
        title={open?.name}
        onClose={() => setOpen(null)}
        destroyOnHidden
      >
        {open && (
          <Space orientation="vertical" className="ba-full">
            <Typography.Paragraph>
              {t(`marketplace.desc.${open.key}`, {
                defaultValue: t("marketplace.descDefault", { name: open.name }),
              })}
            </Typography.Paragraph>
            {open.skus.map((s) => (
              <Card key={s.sku} size="small">
                <Space wrap>
                  <Typography.Text code>{s.sku}</Typography.Text>
                  {s.seats.state === "Ok" && s.seats.value ? (
                    <Tag color="success">
                      {t("billing.seatsUsed", {
                        used: s.seats.value.used,
                        seats: s.seats.value.seats,
                      })}
                    </Tag>
                  ) : (
                    <Typography.Text type="secondary">
                      {t(
                        s.seats.state === "Ok"
                          ? "billing.notBought"
                          : "billing.filter.unknown",
                      )}
                    </Typography.Text>
                  )}
                  {d?.purchaseRequest.available && (
                    <Button
                      size="small"
                      type="primary"
                      onClick={() =>
                        navigate(`/billing?buy=${encodeURIComponent(s.sku)}`)
                      }
                    >
                      {t("marketplace.buy")}
                    </Button>
                  )}
                </Space>
              </Card>
            ))}
            {open.adminCenterUrl && (
              <Typography.Link
                href={open.adminCenterUrl}
                target="_blank"
                rel="noopener noreferrer"
              >
                {t("billing.openAdmin", { product: open.name })}
              </Typography.Link>
            )}
          </Space>
        )}
      </Drawer>
    </div>
  );
}
