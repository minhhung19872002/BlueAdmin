import { useEffect } from "react";
import {
  Alert,
  App,
  Button,
  Form,
  Radio,
  Select,
  Switch,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { can, type Me } from "../../api/me";
import {
  useBillingNotifications,
  type BillingNotifications,
} from "../../api/billing";
import { Loaded } from "../../components/Loaded";
import { errorText } from "../../components/Gated";
import { InvoiceDeliveryForm } from "./InvoiceDeliveryForm";

type Values = Omit<BillingNotifications, "emailEnabled">;

/** Billing notifications (A-047): who gets billing emails, and how long before a subscription ends the reminder goes out. */
export function BillingNotificationsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const n = useBillingNotifications();
  const [form] = Form.useForm<Values>();
  const editable = can(me, "BillingManage");
  const data = n.get.data;

  useEffect(() => {
    if (data) form.setFieldsValue(data);
  }, [data, form]);

  const save = async () => {
    const v = await form.validateFields();
    n.save
      .mutateAsync({ ...v, locale: v.locale ?? null })
      .then(() => void message.success(t("common.saved")))
      .catch((e: unknown) => void message.error(errorText(t, e)));
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.billing.notifications")}
      </Typography.Title>
      <Typography.Paragraph>{t("billingNotify.help")}</Typography.Paragraph>
      {data && !data.emailEnabled && (
        <Alert
          type="warning"
          showIcon
          className="ba-gap"
          title={t("messages.emailOff")}
        />
      )}
      {/* Never an empty form when the settings did not come: saving it would drop the recipients there are. */}
      <Loaded query={n.get}>
      <Form
        form={form}
        layout="vertical"
        disabled={!editable || !data}
        className="ba-form-grid"
      >
        <Form.Item
          name="recipients"
          label={t("billingNotify.recipients")}
          extra={t("billingNotify.recipientsHelp")}
        >
          <Select
            mode="tags"
            tokenSeparators={[",", " ", ";"]}
            maxCount={10}
            open={false}
            aria-label={t("billingNotify.recipients")}
          />
        </Form.Item>
        <Form.Item
          name="expiryReminders"
          label={t("billingNotify.expiry")}
          valuePropName="checked"
        >
          <Switch />
        </Form.Item>
        <Form.Item name="daysBefore" label={t("billingNotify.daysBefore")}>
          <Radio.Group
            optionType="button"
            options={[7, 14, 30].map((d) => ({
              value: d,
              label: t("billingNotify.days", { count: d }),
            }))}
          />
        </Form.Item>
        <Form.Item name="locale" label={t("billingNotify.language")}>
          <Select
            className="ba-filter-select"
            allowClear
            showSearch={{ optionFilterProp: "label" }}
            placeholder={t("billingNotify.languageDefault")}
            options={[
              { value: "vi", label: t("settings.profile.localeName.vi") },
              { value: "en", label: t("settings.profile.localeName.en") },
            ]}
          />
        </Form.Item>
      </Form>
      {editable && (
        <Button
          type="primary"
          loading={n.save.isPending}
          disabled={!data}
          onClick={() => void save()}
        >
          {t("common.save")}
        </Button>
      )}
      </Loaded>
      <InvoiceDeliveryForm />
    </div>
  );
}
