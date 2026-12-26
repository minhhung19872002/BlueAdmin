import { App, Button, Card, Form, Input, Modal, Table, Typography } from "antd";
import { useQueryClient } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import {
  useBlockedAppMutations,
  useBlockedApps,
  type BlockedApp,
} from "../../api/apps";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";

/**
 * Integrated apps › blocked apps (A-066; BlueID 1.34, B-29): nobody in the organization signs in to them. Consents and
 * assignments are kept, so unblocking brings the app back as it was.
 */
export function BlockedApps() {
  const { t } = useTranslation();
  const { moment: when } = useWhen();
  const { message, modal } = App.useApp();
  const data = useBlockedApps();
  const m = useBlockedAppMutations();
  const catalog = useQueryClient();
  const d = data.data;
  const unblock = (a: BlockedApp) =>
    modal.confirm({
      title: t("apps.blocked.unblockConfirm", { name: a.application }),
      content: t("apps.blocked.unblockHelp"),
      okText: t("apps.blocked.unblock"),
      onOk: () =>
        m.unblock
          .mutateAsync({ applicationId: a.applicationId, name: a.application })
          .then(
            () => {
              void message.success(t("apps.blocked.unblocked"));
              // "Get apps" stays open in its tab and says which apps are blocked.
              void catalog.invalidateQueries({ queryKey: ["apps", "catalog"] });
            },
            (e: unknown) => void message.error(errorText(t, e)),
          ),
    });
  return (
    <Card title={<h2 className="ba-card-title">{t("apps.blocked.title")}</h2>}>
      <Typography.Paragraph type="secondary">
        {t("apps.blocked.help")}
      </Typography.Paragraph>
      {d && !d.apps.ok ? (
        <SourceState
          result={d.apps}
          systemName={t("systems.ID")}
          onRetry={() => void data.refetch()}
        />
      ) : (
        <Loaded query={data}>
        <div
          className="ba-table-scroll"
          tabIndex={0}
          role="region"
          aria-label={t("apps.blocked.title")}
        >
          <Table<BlockedApp>
            rowKey="applicationId"
            size="small"
            loading={data.isFetching}
            pagination={false}
            dataSource={d?.apps.value ?? []}
            locale={{ emptyText: t("apps.blocked.none") }}
            columns={[
              { title: t("apps.col.name"), dataIndex: "application" },
              {
                title: t("apps.external.publisher"),
                key: "publisher",
                render: (_, a) => a.publisher ?? "—",
              },
              {
                title: t("apps.blocked.reason"),
                key: "reason",
                render: (_, a) => a.reason ?? "—",
              },
              {
                title: t("apps.blocked.since"),
                key: "at",
                render: (_, a) => when(a.blockedAt),
              },
              ...(d?.canEdit
                ? [
                    {
                      title: t("apps.actions"),
                      key: "actions",
                      render: (_: unknown, a: BlockedApp) => (
                        <Button
                          size="small"
                          aria-label={t("apps.blocked.unblockOf", {
                            name: a.application,
                          })}
                          onClick={() => unblock(a)}
                        >
                          {t("apps.blocked.unblock")}
                        </Button>
                      ),
                    },
                  ]
                : []),
            ]}
          />
        </div>
        </Loaded>
      )}
    </Card>
  );
}

/** Asks for an optional reason, then blocks the app for everyone in the organization. */
export function BlockApp({
  app,
  onClose,
}: {
  app: { applicationId: string; name: string };
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useBlockedAppMutations();
  const catalog = useQueryClient();
  const [form] = Form.useForm<{ reason?: string }>();
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.block
      .mutateAsync({
        applicationId: app.applicationId,
        name: app.name,
        reason: v.reason?.trim(),
      })
      .then(
        () => {
          void message.success(t("apps.blocked.done"));
          void catalog.invalidateQueries({ queryKey: ["apps", "catalog"] });
          onClose();
        },
        (e: unknown) => void message.error(errorText(t, e)),
      );
  };
  return (
    <Modal
      open
      title={t("apps.blocked.blockFor", { name: app.name })}
      onCancel={onClose}
      onOk={() => void submit()}
      okText={t("apps.blocked.block")}
      okButtonProps={{ danger: true }}
      confirmLoading={m.block.isPending}
    >
      <Typography.Paragraph>{t("apps.blocked.blockHelp")}</Typography.Paragraph>
      <Form form={form} layout="vertical">
        <Form.Item
          name="reason"
          label={t("apps.blocked.reasonOptional")}
          rules={[{ max: 500, message: t("apps.requests.reasonRule") }]}
        >
          <Input.TextArea rows={3} maxLength={500} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
