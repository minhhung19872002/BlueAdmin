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
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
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
 * "Notify members now" finds those groups and emails them; an admin then makes the person who answers an owner in the group panel.
 */
export function OwnerlessPolicyCard() {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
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
  }, [d, form]);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const save = async () => {
    const v = await form.validateFields();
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
              <InputNumber min={1} max={90} />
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
              <InputNumber min={0} max={12} />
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
                  date: new Date(d.lastNotifiedAt).toLocaleString(
                    i18n.language,
                  ),
                  count: d.lastGroups,
                })
              : t("groupPolicy.ownerless.never")}
          </Typography.Text>
          {d.canEdit && (
            <Space wrap>
              <Button loading={p.save.isPending} onClick={() => void save()}>
                {t("groupPolicy.ownerless.save")}
              </Button>
              <Button
                type="primary"
                disabled={!d.emailEnabled}
                loading={p.notify.isPending}
                onClick={() => void notify()}
              >
                {t("groupPolicy.ownerless.notify")}
              </Button>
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
