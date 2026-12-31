import { useState } from "react";
import { App, Button, Card, Form, InputNumber, Select, Space, Typography } from "antd";
import { ExportOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { openCheckout, type Price } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { formatMoney } from "../../lib/format";

/** Buys seats at once on the provider's page (docs/11 M-151), for a subscription that has a price online. */
export function BuyOnline({ sku, prices, provider }: { sku: string; prices: Price[]; provider: string }) {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const [seats, setSeats] = useState<number | null>(1);
  const [frequency, setFrequency] = useState(prices[0].billingFrequency);
  const [busy, setBusy] = useState(false);
  const price = prices.find((p) => p.billingFrequency === frequency) ?? prices[0];
  const every = (f: string) => t(`bills.recurring.every.${f}`, { defaultValue: f });

  const buy = () => {
    if (!seats) return;
    setBusy(true);
    openCheckout({ sku, seats, billingFrequency: price.billingFrequency })
      .then((r) => window.location.assign(r.url))
      .catch((e: unknown) => void message.error(errorText(t, e)))
      .finally(() => setBusy(false));
  };

  return (
    <Card size="small" title={t("billing.online.title")} className="ba-gap">
      <Form layout="vertical" component={false}>
        <Form.Item label={t("billing.online.seats")} htmlFor="buy-online-seats">
          <InputNumber id="buy-online-seats" min={1} max={100000} precision={0} value={seats} onChange={setSeats} />
        </Form.Item>
        <Form.Item label={t("bills.recurring.frequency")} htmlFor="buy-online-frequency">
          <Select
            id="buy-online-frequency"
            value={price.billingFrequency}
            onChange={setFrequency}
            options={prices.map((p) => ({
              value: p.billingFrequency,
              label: t("billing.online.perSeat", { amount: formatMoney(p.unitAmount, p.currency, i18n.language), every: every(p.billingFrequency) }),
            }))}
          />
        </Form.Item>
      </Form>
      <Space orientation="vertical" className="ba-full">
        <Typography.Text strong>
          {t("billing.online.total", { amount: formatMoney(price.unitAmount * (seats ?? 0), price.currency, i18n.language), every: every(price.billingFrequency) })}
        </Typography.Text>
        <Typography.Text type="secondary">{t("billing.online.help")}</Typography.Text>
        <Button type="primary" icon={<ExportOutlined />} loading={busy} disabled={!seats} onClick={buy}>
          {t("bills.pay.continue", { name: provider })}
        </Button>
      </Space>
    </Card>
  );
}
