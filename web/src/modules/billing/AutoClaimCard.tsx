import { useEffect, useState } from "react";
import { App, Button, Card, Select, Space, Switch, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useAutoClaim } from "../../api/billing";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";

/**
 * Auto-claim policy (A-048, BlueID 1.29, B-23): which SKU BlueID gives a member who first opens a product without a license of it.
 * One SKU per product; once per person; never to guests; only while a seat is free.
 */
export function AutoClaimCard({
  skus,
}: {
  skus: { sku: string; product: string }[];
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const autoClaim = useAutoClaim();
  const policy = autoClaim.get.data?.policy;
  const canEdit = autoClaim.get.data?.canEdit ?? false;
  const [enabled, setEnabled] = useState(false);
  const [chosen, setChosen] = useState<string[]>([]);
  useEffect(() => {
    if (policy?.value) {
      setEnabled(policy.value.enabled);
      setChosen(policy.value.rules.map((r) => r.sku));
    }
  }, [policy?.value]);
  // One SKU per product: picking a SKU drops another one of the same product.
  const productOf = (sku: string) =>
    skus.find((s) => s.sku === sku)?.product ?? sku;
  const pick = (next: string[]) => {
    const added = next.find((s) => !chosen.includes(s));
    setChosen(
      added
        ? next.filter((s) => s === added || productOf(s) !== productOf(added))
        : next,
    );
  };
  const save = () =>
    autoClaim.save
      .mutateAsync({ enabled, rules: chosen.map((sku) => ({ sku })) })
      .then(
        () => void message.success(t("common.saved")),
        (e: unknown) => void message.error(errorText(t, e)),
      );
  return (
    <Card
      className="ba-gap"
      title={<h2 className="ba-card-title">{t("billing.autoClaim.title")}</h2>}
    >
      <Typography.Paragraph>{t("billing.autoClaim.help")}</Typography.Paragraph>
      <Loaded query={autoClaim.get}>
      {policy && !policy.ok ? (
        <SourceState
          result={policy}
          systemName={t("systems.ID")}
          onRetry={() => void autoClaim.get.refetch()}
        />
      ) : (
        <Space orientation="vertical" className="ba-full">
          <Space>
            <Switch
              checked={enabled}
              disabled={!canEdit || !policy}
              onChange={setEnabled}
              aria-label={t("billing.autoClaim.enabled")}
            />
            <Typography.Text>{t("billing.autoClaim.enabled")}</Typography.Text>
          </Space>
          <Select
            mode="multiple"
            showSearch={{ optionFilterProp: "label" }}
            className="ba-full"
            aria-label={t("billing.autoClaim.skus")}
            placeholder={t("billing.autoClaim.skus")}
            disabled={!canEdit || !enabled}
            value={chosen}
            onChange={pick}
            options={skus.map((s) => ({
              value: s.sku,
              label: `${s.product} — ${s.sku}`,
            }))}
          />
          {canEdit && (
            <Button
              type="primary"
              loading={autoClaim.save.isPending}
              onClick={() => void save()}
            >
              {t("common.save")}
            </Button>
          )}
        </Space>
      )}
      </Loaded>
    </Card>
  );
}
