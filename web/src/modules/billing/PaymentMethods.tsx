import { App, Button, Space, Table, Tag, Typography } from "antd";
import { ExportOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { usePaymentMethods, type PaymentMethod } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { usePortal } from "./usePortal";

/** Payment methods (docs/11 M-175): kept at the provider; a new one is typed in on its page. */
export function PaymentMethods() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const m = usePaymentMethods();
  const portal = usePortal();
  const list = m.list.data?.methods;
  const manage = !!m.list.data?.manage.available;
  const name = (p: PaymentMethod) => (p.last4 ? t("bills.card", { brand: p.brand ?? p.type, last4: p.last4 }) : (p.brand ?? p.type));

  const setDefault = (p: PaymentMethod) =>
    m.setDefault
      .mutateAsync(p.id)
      .then(() => void message.success(t("bills.methods.defaultSet", { name: name(p) })))
      .catch((e: unknown) => void message.error(errorText(t, e)));

  const remove = (p: PaymentMethod) =>
    modal.confirm({
      title: t("bills.methods.removeTitle", { name: name(p) }),
      content: t("bills.methods.removeBody"),
      okText: t("bills.methods.remove"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () =>
        m.remove
          .mutateAsync(p.id)
          .then(() => void message.success(t("bills.methods.removed", { name: name(p) })))
          .catch((e: unknown) => void message.error(errorText(t, e))),
    });

  return (
    <Space orientation="vertical" className="ba-full">
      {manage && (
        <Button type="primary" icon={<ExportOutlined />} loading={portal.busy} onClick={() => portal.open("PAYMENT_METHODS")}>
          {t("bills.methods.add", { name: m.list.data?.portalName ?? t("systems.BILLING") })}
        </Button>
      )}
      {list && !list.ok && <SourceState result={list} systemName={t("systems.BILLING")} onRetry={() => void m.list.refetch()} />}
      <Loaded query={m.list}>
        {(!list || list.ok) && (
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("bills.tab.methods")}>
            <Table<PaymentMethod>
              rowKey="id"
              size="small"
              loading={m.list.isPending}
              pagination={false}
              dataSource={list?.value ?? []}
              locale={{ emptyText: t("bills.noMethod") }}
              columns={[
                {
                  title: t("bills.method"),
                  key: "method",
                  render: (_, p) => (
                    <Space wrap>
                      {name(p)}
                      {p.isDefault && <Tag color="success">{t("bills.methods.default")}</Tag>}
                    </Space>
                  ),
                },
                {
                  title: t("bills.expires"),
                  key: "expires",
                  render: (_, p) => (p.expMonth && p.expYear ? `${String(p.expMonth).padStart(2, "0")}/${p.expYear}` : ""),
                },
                ...(manage
                  ? [
                      {
                        title: t("users.col.actions"),
                        key: "actions",
                        render: (_: unknown, p: PaymentMethod) =>
                          p.isDefault ? null : (
                            <Space wrap>
                              <Button size="small" aria-label={t("bills.methods.makeDefaultOf", { name: name(p) })} onClick={() => void setDefault(p)}>
                                {t("bills.methods.makeDefault")}
                              </Button>
                              <Button size="small" danger aria-label={t("bills.methods.removeOf", { name: name(p) })} onClick={() => remove(p)}>
                                {t("bills.methods.remove")}
                              </Button>
                            </Space>
                          ),
                      },
                    ]
                  : []),
              ]}
            />
          </div>
        )}
      </Loaded>
      <Typography.Text type="secondary">{t("bills.noCards")}</Typography.Text>
    </Space>
  );
}
