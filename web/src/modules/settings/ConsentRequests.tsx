import { useState } from "react";
import {
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Segmented,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import {
  useConsentRequestMutations,
  useConsentRequests,
  type ConsentRequest,
  type ConsentRequestStatus,
} from "../../api/apps";
import { ApiError, signInUrl } from "../../api/client";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";

const filters = ["PENDING", "APPROVED", "DENIED", "ALL"] as const;
const statusColor: Record<ConsentRequestStatus, string> = {
  PENDING: "processing",
  APPROVED: "success",
  DENIED: "error",
};

/**
 * Integrated apps › requested apps (A-066; BlueID 1.33, B-28): what people asked for when they may not consent themselves.
 * Approving gives organization-wide consent with the request's scopes; denying answers every pending request for that app.
 */
export function ConsentRequests() {
  const { t } = useTranslation();
  const { moment: when } = useWhen();
  const { message, modal } = App.useApp();
  const [status, setStatus] = useState<(typeof filters)[number]>("PENDING");
  const data = useConsentRequests(status);
  const m = useConsentRequestMutations();
  const [denying, setDenying] = useState<ConsentRequest | null>(null);
  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === "reauth_required")
      window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };
  const d = data.data;
  const approve = (r: ConsentRequest) =>
    modal.confirm({
      title: t("apps.requests.approveConfirm", { name: r.application }),
      content: t("apps.requests.approveHelp", { scopes: r.scopes.join(", ") }),
      okText: t("apps.requests.approve"),
      onOk: () =>
        m.approve.mutateAsync(r).then(() => {
          void message.success(t("apps.requests.approved"));
        }, fail),
    });
  return (
    <Card title={<h2 className="ba-card-title">{t("apps.requests.title")}</h2>}>
      <Typography.Paragraph type="secondary">
        {t("apps.requests.help")}
      </Typography.Paragraph>
      <Segmented
        className="ba-gap"
        aria-label={t("apps.requests.filterLabel")}
        value={status}
        onChange={(v) => setStatus(v)}
        options={filters.map((k) => ({
          value: k,
          label: t(`apps.requests.filter.${k}`),
        }))}
      />
      {d && !d.requests.ok ? (
        <SourceState
          result={d.requests}
          systemName={t("systems.ID")}
          onRetry={() => void data.refetch()}
        />
      ) : (
        <Loaded query={data}>
        <div
          className="ba-table-scroll"
          tabIndex={0}
          role="region"
          aria-label={t("apps.requests.title")}
        >
          <Table<ConsentRequest>
            rowKey="id"
            size="small"
            loading={data.isFetching}
            pagination={false}
            dataSource={d?.requests.value ?? []}
            locale={{ emptyText: t("apps.requests.none") }}
            columns={[
              {
                title: t("apps.col.name"),
                key: "app",
                render: (_, r) => (
                  <Space orientation="vertical" size={0}>
                    <Typography.Text>{r.application}</Typography.Text>
                    {r.publisher && (
                      <Typography.Text type="secondary">
                        {r.publisher}
                      </Typography.Text>
                    )}
                  </Space>
                ),
              },
              {
                title: t("apps.requests.scopes"),
                key: "scopes",
                render: (_, r) => (
                  <Space wrap size={4}>
                    {r.scopes.map((s) => (
                      <Tag key={s}>{s}</Tag>
                    ))}
                  </Space>
                ),
              },
              {
                title: t("apps.requests.requestedBy"),
                key: "by",
                render: (_, r) =>
                  r.requestedBy.userPrincipalName ?? r.requestedBy.userId,
              },
              {
                title: t("apps.requests.reason"),
                key: "reason",
                render: (_, r) => r.reason ?? "—",
              },
              {
                title: t("apps.requests.requestedAt"),
                key: "at",
                render: (_, r) => when(r.requestedAt),
              },
              {
                title: t("apps.requests.status"),
                key: "status",
                render: (_, r) => (
                  <Space orientation="vertical" size={0}>
                    <Tag color={statusColor[r.status]}>
                      {t(`apps.requests.filter.${r.status}`, {
                        defaultValue: r.status,
                      })}
                    </Tag>
                    {r.decisionReason && (
                      <Typography.Text type="secondary">
                        {r.decisionReason}
                      </Typography.Text>
                    )}
                  </Space>
                ),
              },
              ...(d?.canEdit
                ? [
                    {
                      title: t("apps.actions"),
                      key: "actions",
                      render: (_: unknown, r: ConsentRequest) =>
                        r.status === "PENDING" && (
                          <Space wrap>
                            <Button
                              size="small"
                              type="primary"
                              aria-label={t("apps.requests.approveOf", {
                                name: r.application,
                                user: r.requestedBy.userPrincipalName ?? "",
                              })}
                              onClick={() => approve(r)}
                            >
                              {t("apps.requests.approve")}
                            </Button>
                            <Button
                              size="small"
                              danger
                              aria-label={t("apps.requests.denyOf", {
                                name: r.application,
                                user: r.requestedBy.userPrincipalName ?? "",
                              })}
                              onClick={() => setDenying(r)}
                            >
                              {t("apps.requests.deny")}
                            </Button>
                          </Space>
                        ),
                    },
                  ]
                : []),
            ]}
          />
        </div>
        </Loaded>
      )}
      {denying && (
        <DenyRequest
          request={denying}
          onClose={() => setDenying(null)}
          onError={fail}
        />
      )}
    </Card>
  );
}

function DenyRequest({
  request,
  onClose,
  onError,
}: {
  request: ConsentRequest;
  onClose: () => void;
  onError: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const m = useConsentRequestMutations();
  const [form] = Form.useForm<{ reason?: string }>();
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    m.deny.mutateAsync({ request, reason: v.reason?.trim() }).then(() => {
      void message.success(t("apps.requests.denied"));
      onClose();
    }, onError);
  };
  return (
    <Modal
      open
      title={t("apps.requests.denyFor", { name: request.application })}
      onCancel={onClose}
      onOk={() => void submit()}
      okText={t("apps.requests.deny")}
      okButtonProps={{ danger: true }}
      confirmLoading={m.deny.isPending}
    >
      <Typography.Paragraph>{t("apps.requests.denyHelp")}</Typography.Paragraph>
      <Form form={form} layout="vertical">
        <Form.Item
          name="reason"
          label={t("apps.requests.denyReason")}
          rules={[{ max: 500, message: t("apps.requests.reasonRule") }]}
        >
          <Input.TextArea rows={3} maxLength={500} showCount />
        </Form.Item>
      </Form>
    </Modal>
  );
}
