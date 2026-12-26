import { useEffect, useState } from "react";
import {
  Alert,
  App,
  Button,
  Card,
  Form,
  Input,
  InputNumber,
  Space,
  Spin,
  Tooltip,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { useOwnerlessPolicy } from "../../api/groups";
import { errorText } from "../../components/Gated";
import { ErrorView } from "../../components/Pages";
import { OperationProgress } from "../users/OperationProgress";

interface Values {
  membersToNotify: number;
  note: string;
  weeks: number;
}

/**
 * Ownerless groups (docs/11 M-133, M-218): how many members of a group nobody owns are asked to take it on, and a note from the admins.
 * "Notify members now" finds those groups and emails them a link of their own to accept or decline (BlueID contract 1.53).
 */
export function OwnerlessPolicyCard() {
  const { t } = useTranslation();
  const { moment } = useWhen();
  const { message, modal } = App.useApp();
  const p = useOwnerlessPolicy();
  const [form] = Form.useForm<Values>();
  const [operationId, setOperationId] = useState<string>();
  const d = p.get.data;
  useEffect(() => {
    if (d)
      form.setFieldsValue({
        membersToNotify: d.membersToNotify,
        note: d.note ?? "",
        weeks: d.weeks,
      });
    // Only when a setting changed: reading it again (after an email run) must not undo what is being typed.
  }, [d?.membersToNotify, d?.note, d?.weeks, form]);
  // The emails follow the saved settings, so what is typed but not saved would silently not count.
  const typed = Form.useWatch([], form) as Values | undefined;
  const unsaved =
    !!d &&
    !!typed &&
    (typed.membersToNotify !== d.membersToNotify ||
      typed.weeks !== d.weeks ||
      (typed.note ?? "").trim() !== (d.note ?? ""));
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const save = async () => {
    // The form shows what is missing.
    const v = await form.validateFields().catch(() => undefined);
    if (!v) return;
    p.save
      .mutateAsync({
        membersToNotify: v.membersToNotify,
        note: v.note?.trim() ? v.note.trim() : null,
        weeks: v.weeks,
      })
      .then(() => void message.success(t("common.saved")), fail);
  };
  const notify = () =>
    p.notify.mutateAsync().then((op) => setOperationId(op.id), fail);
  // Emails can't be taken back.
  const ask = () =>
    void modal.confirm({
      title: t("groupPolicy.ownerless.ask"),
      content: t("groupPolicy.ownerless.askBody", {
        count: d?.membersToNotify,
      }),
      okText: t("groupPolicy.ownerless.send"),
      onOk: notify,
    });
  return (
    <Card
      title={
        <h2 className="ba-card-title">{t("groupPolicy.ownerless.title")}</h2>
      }
      className="ba-gap"
    >
      <Typography.Paragraph type="secondary">
        {t("groupPolicy.ownerless.help")}
      </Typography.Paragraph>
      {p.get.isPending && <Spin />}
      {p.get.isError && (
        <ErrorView error={p.get.error} onRetry={() => void p.get.refetch()} />
      )}
      {d && (
        <Space orientation="vertical" className="ba-full">
          {!d.emailEnabled && (
            <Alert
              type="warning"
              showIcon
              title={t("groupPolicy.ownerless.noEmail")}
            />
          )}
          <Form
            form={form}
            layout="vertical"
            disabled={!d.canEdit}
            className="ba-form-grid"
          >
            <Form.Item
              name="membersToNotify"
              label={t("groupPolicy.ownerless.members")}
              rules={[
                {
                  required: true,
                  type: "number",
                  min: 1,
                  max: 90,
                  message: t("groupPolicy.ownerless.membersRule"),
                },
              ]}
            >
              <InputNumber min={1} max={90} precision={0} />
            </Form.Item>
            <Form.Item
              name="weeks"
              label={t("groupPolicy.ownerless.weeks")}
              extra={t("groupPolicy.ownerless.weeksHelp")}
              rules={[
                {
                  required: true,
                  type: "number",
                  min: 0,
                  max: 12,
                  message: t("groupPolicy.ownerless.weeksRule"),
                },
              ]}
            >
              <InputNumber min={0} max={12} precision={0} />
            </Form.Item>
            <Form.Item
              name="note"
              label={t("groupPolicy.ownerless.note")}
              rules={[{ max: 1000 }]}
            >
              <Input.TextArea rows={3} maxLength={1000} showCount />
            </Form.Item>
          </Form>
          <Typography.Text type="secondary">
            {d.lastNotifiedAt
              ? t("groupPolicy.ownerless.last", {
                  date: moment(d.lastNotifiedAt),
                  count: d.lastGroups,
                })
              : t("groupPolicy.ownerless.never")}
          </Typography.Text>
          {d.canEdit && (
            <Space wrap>
              <Button loading={p.save.isPending} onClick={() => void save()}>
                {t("groupPolicy.ownerless.save")}
              </Button>
              <Tooltip
                title={unsaved ? t("groupPolicy.ownerless.saveFirst") : ""}
              >
                <Button
                  type="primary"
                  disabled={!d.emailEnabled || unsaved}
                  loading={p.notify.isPending}
                  onClick={ask}
                >
                  {t("groupPolicy.ownerless.notify")}
                </Button>
              </Tooltip>
            </Space>
          )}
        </Space>
      )}
      {operationId && (
        <OperationProgress
          id={operationId}
          onClose={() => setOperationId(undefined)}
        />
      )}
    </Card>
  );
}
