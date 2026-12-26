import { useState } from "react";
import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Spin,
  Switch,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import {
  useNotificationSender,
  type NotificationSender,
} from "../../api/products";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { showRefused } from "../../lib/refusedField";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { SourceState } from "../../components/SourceState";

/** Organization profile › email notifications from your domain (A-068, like the M365 setting of the same name). */
export function NotificationSenderCard() {
  const { t } = useTranslation();
  const { moment } = useWhen();
  const { get, test } = useNotificationSender();
  const { message } = App.useApp();
  const [editing, setEditing] = useState(false);
  const d = get.data;
  if (!d)
    return (
      <Card title={t("settings.sender.title")}>
        <Loaded query={get}>
          <Spin />
        </Loaded>
      </Card>
    );
  return (
    <Card title={t("settings.sender.title")}>
      <Space orientation="vertical" className="ba-full">
        <Typography.Paragraph type="secondary">
          {t("settings.sender.help")}
        </Typography.Paragraph>
        {!d.mailConfigured && (
          <Alert
            role="status"
            type="info"
            showIcon
            title={t("settings.sender.noMail")}
          />
        )}
        <Typography.Text>
          {d.address
            ? t("settings.sender.from", {
                address: d.displayName
                  ? `${d.displayName} <${d.address}>`
                  : d.address,
              })
            : t("settings.sender.platform")}
        </Typography.Text>
        {d.address && d.lastOk === false && (
          <Alert
            role="status"
            type="warning"
            showIcon
            title={
              d.lastError === "not_provided"
                ? t("settings.sender.notProvided")
                : t("settings.sender.failed", { code: d.lastError ?? "" })
            }
          />
        )}
        {d.address && d.lastOk && d.lastAttemptAt && (
          <Typography.Text type="secondary">
            {t("settings.sender.lastSent", {
              date: moment(d.lastAttemptAt),
            })}
          </Typography.Text>
        )}
        {d.canEdit && (
          <div>
            <Space wrap>
              <Button onClick={() => setEditing(true)}>
                {t("settings.sender.edit")}
              </Button>
              <Button
                loading={test.isPending}
                onClick={() =>
                  test.mutateAsync().then(
                    () => void message.success(t("settings.sender.testSent")),
                    (e: unknown) => void message.error(errorText(t, e)),
                  )
                }
              >
                {t("settings.sender.test")}
              </Button>
            </Space>
          </div>
        )}
      </Space>
      {editing && <EditSender d={d} onClose={() => setEditing(false)} />}
    </Card>
  );
}

function EditSender({
  d,
  onClose,
}: {
  d: NotificationSender;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const { save, get } = useNotificationSender();
  const guard = useDiscardGuard(onClose);
  const domains = d.domains.value ?? [];
  const at = d.address?.indexOf("@") ?? -1;
  const [own, setOwn] = useState(d.address !== null);
  const [form] = Form.useForm<{
    local: string;
    domain: string;
    displayName?: string;
  }>();
  const submit = async () => {
    const v = own ? await form.validateFields().catch(() => null) : null;
    if (own && !v) return;
    save
      .mutateAsync(
        v
          ? {
              address: `${v.local.trim()}@${v.domain}`,
              displayName: v.displayName?.trim() || null,
            }
          : { address: null, displayName: null },
      )
      .then(
        () => {
          void message.success(t("settings.sender.saved"));
          guard.done();
        },
        (e: unknown) => {
          const address = (e as { code?: string }).code === "sender_domain_unverified" ? "domain" : "local";
          if (!showRefused(form, t, e, { address })) void message.error(errorText(t, e));
        },
      );
  };
  return (
    <Modal
      open
      title={t("settings.sender.title")}
      onCancel={guard.close}
      onOk={() => void submit()}
      okText={t("common.save")}
      okButtonProps={{ disabled: own && !d.domains.ok }}
      confirmLoading={save.isPending}
    >
      <Space orientation="vertical" className="ba-full">
        <Space>
          <Switch
            checked={own}
            onChange={(v) => {
              setOwn(v);
              guard.changed();
            }}
            aria-label={t("settings.sender.useOwn")}
          />
          <Typography.Text>{t("settings.sender.useOwn")}</Typography.Text>
        </Space>
        {own &&
          (d.domains.ok ? (
            <Form
              form={form}
              onValuesChange={guard.changed}
              layout="vertical"
              initialValues={{
                local: at > 0 ? d.address!.slice(0, at) : "",
                domain: at > 0 ? d.address!.slice(at + 1) : domains[0],
                displayName: d.displayName ?? "",
              }}
            >
              <Form.Item
                name="local"
                label={t("settings.sender.local")}
                rules={[
                  {
                    required: true,
                    whitespace: true,
                    message: t("settings.sender.localRule"),
                  },
                  {
                    // The server's rule: letters and digits, with . _ + - between them.
                    pattern: /^\s*[A-Za-z0-9]([A-Za-z0-9._+-]{0,62}[A-Za-z0-9])?\s*$/,
                    message: t("settings.sender.localFormat"),
                  },
                ]}
              >
                <Input />
              </Form.Item>
              <Form.Item
                name="domain"
                label={t("settings.sender.domain")}
                rules={[
                  { required: true, message: t("settings.sender.domainRule") },
                ]}
              >
                <Select
                  aria-label={t("settings.sender.domain")}
                  options={domains.map((x) => ({ value: x, label: x }))}
                />
              </Form.Item>
              <Form.Item
                name="displayName"
                label={t("settings.sender.name")}
              >
                <Input maxLength={64} />
              </Form.Item>
              <Typography.Paragraph type="secondary">
                {t("settings.sender.editHelp")}
              </Typography.Paragraph>
            </Form>
          ) : (
            <SourceState
              result={d.domains}
              systemName={t("systems.ID")}
              onRetry={() => void get.refetch()}
            />
          ))}
      </Space>
    </Modal>
  );
}
