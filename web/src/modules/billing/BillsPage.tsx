import { useState } from "react";
import {
  App,
  Button,
  DatePicker,
  Descriptions,
  Select,
  Segmented,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { DownloadOutlined, ExportOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import {
  invoiceDocument,
  invoiceExportUrl,
  invoiceStatuses,
  openBillingPortal,
  useBillingAccount,
  useInvoices,
  type BillingAccount,
  type Invoice,
  type InvoiceFilter,
} from "../../api/billing";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { formatMoney } from "../../lib/format";

const statusColor: Record<string, string> = {
  PAID: "success",
  OPEN: "warning",
  UNCOLLECTIBLE: "error",
};

type Dayish = { toISOString(): string } | null;

/** Sends the admin to the provider's page (D17): BlueAdmin keeps no card or account data of its own. */
function usePortal() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [busy, setBusy] = useState(false);
  const open = (flow: "PAYMENT_METHODS" | "ACCOUNT") => {
    setBusy(true);
    openBillingPortal(flow)
      .then((r) => window.location.assign(r.url))
      .catch((e: unknown) => {
        setBusy(false);
        void message.error(errorText(t, e));
      });
  };
  return { open, busy };
}

/** Bills & payments (A-044, A-046): invoices from the payment provider, and the payment method it shows. */
export function BillsPage() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<"invoices" | "methods">("invoices");
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.billing.bills")}
      </Typography.Title>
      <Typography.Paragraph>{t("bills.help")}</Typography.Paragraph>
      <Segmented
        className="ba-pivot"
        value={tab}
        onChange={(v) => setTab(v as "invoices" | "methods")}
        options={[
          { value: "invoices", label: t("bills.tab.invoices") },
          { value: "methods", label: t("bills.tab.methods") },
        ]}
      />
      <div className="ba-gap">
        {tab === "invoices" ? <Invoices /> : <PaymentMethods />}
      </div>
    </div>
  );
}

function Invoices() {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const [from, setFrom] = useState<Dayish>(null);
  const [to, setTo] = useState<Dayish>(null);
  const [status, setStatus] = useState("");
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const filter: InvoiceFilter = {
    from: from?.toISOString() ?? null,
    to: to?.toISOString() ?? null,
    status,
  };
  const q = useInvoices(filter, cursors[cursors.length - 1]);
  const list = q.data?.invoices;
  const reset = () => setCursors([null]);
  const date = (s: string | null) =>
    s ? new Date(s).toLocaleDateString(i18n.language) : "";

  const download = (i: Invoice) =>
    invoiceDocument(i.id)
      .then((r) => window.open(r.url, "_blank", "noopener"))
      .catch((e: unknown) => void message.error(errorText(t, e)));

  return (
    <Space orientation="vertical" className="ba-full">
      <div className="ba-command-row">
        <Space className="ba-toolbar ba-commands">
          <Button icon={<DownloadOutlined />} href={invoiceExportUrl(filter)}>
            {t("bills.export")}
          </Button>
        </Space>
      </div>
      <Space wrap>
        <DatePicker
          aria-label={t("bills.from")}
          placeholder={t("bills.from")}
          onChange={(d: Dayish) => {
            setFrom(d);
            reset();
          }}
        />
        <DatePicker
          aria-label={t("bills.to")}
          placeholder={t("bills.to")}
          onChange={(d: Dayish) => {
            setTo(d);
            reset();
          }}
        />
        <Select
          aria-label={t("bills.status")}
          className="ba-filter-select"
          value={status}
          showSearch={{ optionFilterProp: "label" }}
          onChange={(v) => {
            setStatus(v);
            reset();
          }}
          options={[
            { value: "", label: t("bills.anyStatus") },
            ...invoiceStatuses.map((s) => ({
              value: s,
              label: t(`bills.state.${s}`),
            })),
          ]}
        />
      </Space>
      {list && !list.ok && (
        <SourceState
          result={list}
          systemName={t("systems.BILLING")}
          onRetry={() => void q.refetch()}
        />
      )}
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("bills.tab.invoices")}
      >
        <Table<Invoice>
          rowKey="id"
          size="small"
          loading={q.isPending}
          pagination={false}
          dataSource={list?.value ?? []}
          columns={[
            { title: t("bills.col.number"), dataIndex: "number" },
            {
              title: t("bills.col.issued"),
              dataIndex: "issuedAt",
              render: (s: string) => date(s),
            },
            {
              title: t("bills.col.period"),
              key: "period",
              render: (_, i) =>
                i.periodStart && i.periodEnd
                  ? `${date(i.periodStart)} – ${date(i.periodEnd)}`
                  : "",
            },
            {
              title: t("bills.col.total"),
              key: "total",
              render: (_, i) => formatMoney(i.total, i.currency, i18n.language),
            },
            {
              title: t("bills.col.due"),
              key: "due",
              render: (_, i) =>
                i.amountDue > 0
                  ? t("bills.dueBy", {
                      amount: formatMoney(
                        i.amountDue,
                        i.currency,
                        i18n.language,
                      ),
                      date: date(i.dueAt),
                    })
                  : "",
            },
            {
              title: t("bills.status"),
              dataIndex: "status",
              render: (s: string) => (
                <Tag color={statusColor[s]}>
                  {t(`bills.state.${s}`, { defaultValue: s })}
                </Tag>
              ),
            },
            {
              title: t("users.col.actions"),
              key: "pdf",
              render: (_, i) => (
                <Button
                  size="small"
                  icon={<DownloadOutlined />}
                  aria-label={t("bills.pdf", { number: i.number })}
                  onClick={() => void download(i)}
                >
                  {t("bills.pdfShort")}
                </Button>
              ),
            },
          ]}
        />
      </div>
      <Space>
        <Button
          disabled={cursors.length <= 1}
          onClick={() => setCursors(cursors.slice(0, -1))}
        >
          {t("common.previous")}
        </Button>
        <Button
          disabled={!q.data?.nextCursor}
          onClick={() => setCursors([...cursors, q.data!.nextCursor])}
        >
          {t("common.next")}
        </Button>
      </Space>
    </Space>
  );
}

function PaymentMethods() {
  const { t } = useTranslation();
  const q = useBillingAccount();
  const portal = usePortal();
  const account = q.data?.account;
  const pm = account?.value?.paymentMethod;
  return (
    <Space orientation="vertical" className="ba-full">
      {account && !account.ok && (
        <SourceState
          result={account}
          systemName={t("systems.BILLING")}
          onRetry={() => void q.refetch()}
        />
      )}
      {account?.ok && (
        <Descriptions
          bordered
          size="small"
          column={1}
          items={[
            {
              key: "method",
              label: t("bills.method"),
              children: pm
                ? t("bills.card", {
                    brand: pm.brand ?? pm.type,
                    last4: pm.last4 ?? "",
                  })
                : t("bills.noMethod"),
            },
            ...(pm?.expMonth && pm.expYear
              ? [
                  {
                    key: "exp",
                    label: t("bills.expires"),
                    children: `${String(pm.expMonth).padStart(2, "0")}/${pm.expYear}`,
                  },
                ]
              : []),
          ]}
        />
      )}
      <Typography.Paragraph type="secondary">
        {t("bills.noCards")}
      </Typography.Paragraph>
      {q.data?.manage.available && (
        <Button
          type="primary"
          icon={<ExportOutlined />}
          loading={portal.busy}
          onClick={() => portal.open("PAYMENT_METHODS")}
        >
          {t("bills.manageAt", {
            name: q.data.portalName ?? t("systems.BILLING"),
          })}
        </Button>
      )}
    </Space>
  );
}

/** Billing accounts (A-045): the organization's account at the provider; details change on the provider's page. */
export function BillingAccountsPage() {
  const { t, i18n } = useTranslation();
  const q = useBillingAccount();
  const portal = usePortal();
  const account = q.data?.account;
  const a: BillingAccount | null | undefined = account?.value;
  const address = a?.address
    ? [
        a.address.line1,
        a.address.line2,
        a.address.city,
        a.address.postalCode,
        a.address.country,
      ]
        .filter(Boolean)
        .join(", ")
    : "";
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.billing.accounts")}
      </Typography.Title>
      <Typography.Paragraph>{t("bills.accountHelp")}</Typography.Paragraph>
      {account && !account.ok && (
        <SourceState
          result={account}
          systemName={t("systems.BILLING")}
          onRetry={() => void q.refetch()}
        />
      )}
      {a && (
        <Descriptions
          bordered
          size="small"
          column={1}
          items={[
            { key: "name", label: t("bills.account.name"), children: a.name },
            {
              key: "email",
              label: t("bills.account.email"),
              children: a.email,
            },
            {
              key: "address",
              label: t("bills.account.address"),
              children: address,
            },
            { key: "tax", label: t("bills.account.taxId"), children: a.taxId },
            {
              key: "currency",
              label: t("bills.account.currency"),
              children: a.currency,
            },
            {
              key: "balance",
              label: t("bills.account.balance"),
              children: formatMoney(a.balance, a.currency, i18n.language),
            },
            {
              key: "next",
              label: t("bills.account.nextInvoice"),
              children: a.nextInvoiceAt
                ? new Date(a.nextInvoiceAt).toLocaleDateString(i18n.language)
                : "",
            },
          ]}
        />
      )}
      {q.data?.manage.available && (
        <div className="ba-gap">
          <Button
            icon={<ExportOutlined />}
            loading={portal.busy}
            onClick={() => portal.open("ACCOUNT")}
          >
            {t("bills.editAt", {
              name: q.data.portalName ?? t("systems.BILLING"),
            })}
          </Button>
        </div>
      )}
    </div>
  );
}
