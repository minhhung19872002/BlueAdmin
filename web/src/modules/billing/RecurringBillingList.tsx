import { App, Select, Space, Switch, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { useRecurringBilling, type RecurringBilling } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { formatMoney } from "../../lib/format";

/** Recurring billing on or off and how often it is charged, per subscription (docs/11 M-158, M-160). */
export function RecurringBillingList() {
  const { t, i18n } = useTranslation();
  const { day: date } = useWhen();
  const { message, modal } = App.useApp();
  const r = useRecurringBilling();
  const list = r.list.data?.subscriptions;
  const manage = !!r.list.data?.manage.available;
  const every = (f: string) => t(`bills.recurring.every.${f}`, { defaultValue: f });

  const save = (v: { sku: string; autoRenew?: boolean; billingFrequency?: string }) =>
    r.update
      .mutateAsync(v)
      .then(() => void message.success(t("bills.recurring.saved", { sku: v.sku })))
      .catch((e: unknown) => void message.error(errorText(t, e)));

  const turn = (s: RecurringBilling, on: boolean) => {
    if (on) return void save({ sku: s.sku, autoRenew: true });
    modal.confirm({
      title: t("bills.recurring.offTitle", { sku: s.sku }),
      content: t("bills.recurring.offBody"),
      okText: t("bills.recurring.off"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () => save({ sku: s.sku, autoRenew: false }),
    });
  };

  const change = (s: RecurringBilling, f: string) =>
    modal.confirm({
      title: t("bills.recurring.changeTitle", { sku: s.sku, every: every(f) }),
      content: t("bills.recurring.changeBody"),
      okText: t("bills.recurring.change"),
      cancelText: t("home.cancel"),
      onOk: () => save({ sku: s.sku, billingFrequency: f }),
    });

  return (
    <Space orientation="vertical" className="ba-full">
      <Typography.Text>{t("bills.recurring.help")}</Typography.Text>
      {list && !list.ok && <SourceState result={list} systemName={t("systems.BILLING")} onRetry={() => void r.list.refetch()} />}
      <Loaded query={r.list}>
        {(!list || list.ok) && (
          <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t("bills.tab.recurring")}>
            <Table<RecurringBilling>
              rowKey="sku"
              size="small"
              loading={r.list.isPending}
              pagination={false}
              dataSource={list?.value ?? []}
              columns={[
                { title: t("billing.col.sku"), key: "sku", className: "ba-nowrap", render: (_, s) => <Typography.Text code>{s.sku}</Typography.Text> },
                {
                  title: t("bills.tab.recurring"),
                  key: "renew",
                  render: (_, s) => (
                    <Switch
                      checked={s.autoRenew}
                      disabled={!manage || r.update.isPending}
                      aria-label={t("bills.recurring.of", { sku: s.sku })}
                      onChange={(on) => turn(s, on)}
                    />
                  ),
                },
                {
                  title: t("bills.recurring.frequency"),
                  key: "frequency",
                  render: (_, s) =>
                    manage && (s.frequencies?.length ?? 0) > 1 ? (
                      <Select
                        aria-label={t("bills.recurring.frequencyOf", { sku: s.sku })}
                        value={s.billingFrequency}
                        disabled={r.update.isPending}
                        onChange={(f) => change(s, f)}
                        options={s.frequencies!.map((f) => ({ value: f, label: every(f) }))}
                      />
                    ) : (
                      every(s.billingFrequency)
                    ),
                },
                {
                  title: t("bills.recurring.next"),
                  key: "next",
                  render: (_, s) =>
                    s.nextChargeAt
                      ? s.nextAmount === null
                        ? date(s.nextChargeAt)
                        : t("bills.recurring.nextOn", { amount: formatMoney(s.nextAmount, s.currency, i18n.language), date: date(s.nextChargeAt) })
                      : t("bills.recurring.none"),
                },
              ]}
            />
          </div>
        )}
      </Loaded>
    </Space>
  );
}
