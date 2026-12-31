import { App, Button, Form, Select, Switch, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useInvoiceDelivery, type InvoiceDelivery } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";

/** New invoices by email with the PDF (docs/11 M-181); the payment provider keeps the addresses and sends them. */
export function InvoiceDeliveryForm() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const d = useInvoiceDelivery();
  const [form] = Form.useForm<InvoiceDelivery>();
  const enabled = Form.useWatch("enabled", form);
  const source = d.get.data?.delivery;
  const editable = !!d.get.data?.manage.available;

  const save = (v: InvoiceDelivery) =>
    d.save
      .mutateAsync(v)
      .then(() => void message.success(t("common.saved")))
      .catch((e: unknown) => void message.error(errorText(t, e)));

  return (
    <section className="ba-gap">
      <Typography.Title level={2}>{t("billingNotify.invoices.title")}</Typography.Title>
      <Typography.Paragraph>{t("billingNotify.invoices.help")}</Typography.Paragraph>
      <Loaded query={d.get}>
        {source && !source.ok && <SourceState result={source} systemName={t("systems.BILLING")} onRetry={() => void d.get.refetch()} />}
        {source?.ok && source.value && (
          <Form<InvoiceDelivery> form={form} name="invoices" layout="vertical" disabled={!editable} initialValues={source.value} onFinish={(v) => void save(v)}>
            <Form.Item name="enabled" label={t("billingNotify.invoices.enabled")} valuePropName="checked">
              <Switch />
            </Form.Item>
            <Form.Item
              name="recipients"
              label={t("billingNotify.invoices.recipients")}
              extra={t("billingNotify.recipientsHelp")}
              rules={[{ required: !!enabled, type: "array", message: t("users.required") }]}
            >
              <Select mode="tags" tokenSeparators={[",", " ", ";"]} maxCount={10} open={false} aria-label={t("billingNotify.invoices.recipients")} />
            </Form.Item>
            <Form.Item name="attachPdf" label={t("billingNotify.invoices.attachPdf")} valuePropName="checked">
              <Switch />
            </Form.Item>
            {editable && (
              <Button type="primary" htmlType="submit" loading={d.save.isPending}>
                {t("billingNotify.invoices.save")}
              </Button>
            )}
          </Form>
        )}
      </Loaded>
    </section>
  );
}
