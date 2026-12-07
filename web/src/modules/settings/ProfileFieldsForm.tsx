import { App, Space, Switch, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useSetBlueIdPolicy } from "../../api/products";
import { errorText } from "../../components/Gated";

interface Policy {
  pronouns?: boolean;
  namePronunciation?: boolean;
}

/**
 * Pronouns and name pronunciation on profiles (A-065, BlueID 1.30 B-24). Turning a field off erases what everyone entered
 * (BlueID D69), so the admin confirms first.
 */
export function ProfileFieldsForm({
  policy,
  canEdit,
}: {
  policy: Policy;
  canEdit: boolean;
}) {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const save = useSetBlueIdPolicy();
  const set = (key: keyof Policy, value: boolean) => {
    const run = () =>
      save
        .mutateAsync({ kind: "profile-fields", values: { [key]: value } })
        .then(
          () => void message.success(t("settings.security.saved")),
          (e: unknown) => void message.error(errorText(t, e)),
        );
    if (value) return void run();
    modal.confirm({
      title: t("settings.security.profileFields.offConfirm", {
        field: t(`settings.security.profileFields.${key}`),
      }),
      content: t("settings.security.profileFields.offHelp"),
      okText: t("settings.security.profileFields.turnOff"),
      okButtonProps: { danger: true },
      onOk: run,
    });
  };
  return (
    <Space orientation="vertical">
      <Typography.Paragraph type="secondary">
        {t("settings.security.profileFields.help")}
      </Typography.Paragraph>
      {(["pronouns", "namePronunciation"] as const).map((key) => (
        <Space key={key}>
          <Switch
            checked={policy[key] ?? false}
            disabled={!canEdit}
            loading={save.isPending}
            aria-label={t(`settings.security.profileFields.${key}`)}
            onChange={(v) => set(key, v)}
          />
          <Typography.Text>
            {t(`settings.security.profileFields.${key}`)}
          </Typography.Text>
        </Space>
      ))}
    </Space>
  );
}
