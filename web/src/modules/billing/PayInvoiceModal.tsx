import { useState } from "react";
import { App, Form, InputNumber, Modal, Radio, Space, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { payInvoice, type Invoice } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { currencyDigits, formatMoney } from "../../lib/format";

/** Pay now (docs/11 M-174): all that is due or a part of it; the money changes hands on the provider's page. */
export function PayInvoiceModal({ invoice, provider, onClose }: { invoice: Invoice; provider: string; onClose: () => void }) {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const [part, setPart] = useState(false);
  const [amount, setAmount] = useState<number | null>(null);
  const [busy, setBusy] = useState(false);
  const digits = currencyDigits(invoice.currency);
  const unit = 10 ** digits;

  const pay = () => {
    setBusy(true);
    payInvoice(invoice.id, part && amount ? Math.round(amount * unit) : undefined)
      .then((r) => window.location.assign(r.url))
      .catch((e: unknown) => void message.error(errorText(t, e)))
      .finally(() => setBusy(false));
  };

  return (
    <Modal
      open
      title={t("bills.pay.title", { number: invoice.number })}
      okText={t("bills.pay.continue", { name: provider })}
      cancelText={t("home.cancel")}
      confirmLoading={busy}
      okButtonProps={{ disabled: part && !amount }}
      onOk={pay}
      onCancel={onClose}
    >
      <Space orientation="vertical" className="ba-full">
        <Radio.Group
          aria-label={t("bills.pay.amount")}
          value={part}
          onChange={(e) => setPart(e.target.value as boolean)}
          options={[
            { value: false, label: t("bills.pay.all", { amount: formatMoney(invoice.amountDue, invoice.currency, i18n.language) }) },
            { value: true, label: t("bills.pay.part") },
          ]}
        />
        {part && (
          <Form layout="vertical" component={false}>
            <Form.Item label={t("bills.pay.amountIn", { currency: invoice.currency })} htmlFor="pay-amount">
              <InputNumber id="pay-amount" className="ba-full" min={1 / unit} max={invoice.amountDue / unit} precision={digits} value={amount} onChange={setAmount} />
            </Form.Item>
          </Form>
        )}
        <Typography.Text type="secondary">{t("bills.noCards")}</Typography.Text>
      </Space>
    </Modal>
  );
}
