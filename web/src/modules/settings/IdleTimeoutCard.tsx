import { App, Card, Select, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useIdleTimeout } from "../../api/products";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";

/** Idle session timeout (A-063): applies to the admin center's own sessions. */
export function IdleTimeoutCard({ canEdit }: { canEdit: boolean }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const idle = useIdleTimeout();
  const d = idle.get.data;
  return (
    <Card
      title={
        <h2 className="ba-card-title">{t("settings.security.idle.title")}</h2>
      }
    >
      <Typography.Paragraph>
        {t("settings.security.idle.help")}
      </Typography.Paragraph>
      <Loaded query={idle.get}>
      <Select
        aria-label={t("settings.security.idle.title")}
        className="ba-filter-select"
        disabled={!canEdit || !d}
        loading={idle.get.isPending || idle.save.isPending}
        value={d ? (d.minutes ?? 0) : undefined}
        showSearch={{ optionFilterProp: "label" }}
        onChange={(v: number) =>
          idle.save
            .mutateAsync(v === 0 ? null : v)
            .then(() => void message.success(t("settings.security.idle.saved")))
            .catch((e: unknown) => void message.error(errorText(t, e)))
        }
        options={[
          {
            value: 0,
            label: t("settings.security.idle.off", {
              minutes: d?.platformMinutes ?? 60,
            }),
          },
          ...(d?.choices ?? []).map((m) => ({
            value: m,
            label: t("settings.security.idle.minutes", { count: m }),
          })),
        ]}
      />
      </Loaded>
    </Card>
  );
}
