import { useState } from "react";
import { App, Button, Checkbox, Form, Radio, Select } from "antd";
import { useTranslation } from "react-i18next";
import { useSetBlueIdPolicy } from "../../api/products";
import { useKeptForm } from "../../components/KeptForm";
import { isDomainName } from "../../lib/settingsForms";
import { useFollowSaved } from "../../lib/savedValues";
import { useUnsaved } from "../../lib/unsavedForms";
import { useSaveFailed } from "./useSaveFailed";

interface Policy {
  whoMayInvite?: "NOBODY" | "ADMINS" | "MEMBERS";
  /** Contract 1.49; missing from an older BlueID. */
  ownersMayInvite?: boolean;
  domainMode?: "ALL" | "ALLOW" | "BLOCK";
  domains?: string[];
}

/** Sharing (A-064): BlueID's guest invitation policy (contract 1.26) — who may invite guests, and from which domains. */
export function GuestInvitationsForm({
  policy,
  canEdit,
}: {
  policy: Policy;
  canEdit: boolean;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const failed = useSaveFailed();
  const save = useSetBlueIdPolicy();
  const draft = useKeptForm<Policy>("policy:guest-invitations");
  const initial = canEdit ? { ...policy, ...draft.kept } : policy;
  const [form] = Form.useForm<Policy>();
  useFollowSaved(form, policy);
  const [dirty, setDirty] = useState(canEdit && !!draft.kept);
  useUnsaved(dirty);
  const mode = Form.useWatch("domainMode", form) ?? initial.domainMode;
  const who = Form.useWatch("whoMayInvite", form) ?? initial.whoMayInvite;
  const label = (key: string) => t(`settings.security.guests.${key}`);
  return (
    <Form
      form={form}
      layout="vertical"
      disabled={!canEdit}
      initialValues={initial}
      onValuesChange={() => setDirty(true)}
      onFinish={(v) => {
        const next: Policy = {
          ...v,
          domains: v.domainMode === "ALL" ? [] : (v.domains ?? []),
        };
        const values = Object.fromEntries(
          Object.entries(next).filter(
            ([k, x]) =>
              JSON.stringify(x) !== JSON.stringify(policy[k as keyof Policy]),
          ),
        );
        if (Object.keys(values).length === 0) return setDirty(false);
        void save.mutateAsync({ kind: "guest-invitations", values }).then(
          () => {
            draft.done();
            setDirty(false);
            void message.success(t("settings.security.saved"));
          },
          (e: unknown) => failed(e, () => draft.keep(values), form),
        );
      }}
    >
      {canEdit && draft.notice}
      <Form.Item name="whoMayInvite" label={label("who")}>
        <Radio.Group
          options={(["MEMBERS", "ADMINS", "NOBODY"] as const).map((x) => ({
            value: x,
            label: label(`who${x}`),
          }))}
        />
      </Form.Item>
      {policy.ownersMayInvite !== undefined && (
        <Form.Item
          name="ownersMayInvite"
          valuePropName="checked"
          extra={label(`owners${who ?? "ADMINS"}`)}
        >
          <Checkbox disabled={!canEdit || who !== "ADMINS"}>
            {label("owners")}
          </Checkbox>
        </Form.Item>
      )}
      <Form.Item name="domainMode" label={label("domainMode")}>
        <Radio.Group
          options={(["ALL", "ALLOW", "BLOCK"] as const).map((x) => ({
            value: x,
            label: label(`mode${x}`),
          }))}
        />
      </Form.Item>
      {mode !== "ALL" && (
        <Form.Item
          name="domains"
          label={label("domains")}
          extra={label("domainsHelp")}
          rules={[
            {
              required: true,
              type: "array",
              min: 1,
              max: 500,
              message: label("domainsRule"),
            },
            {
              validator: (_, v?: string[]) => {
                const wrong = (v ?? []).filter((x) => !isDomainName(x));
                return wrong.length === 0
                  ? Promise.resolve()
                  : Promise.reject(new Error(t("settings.security.guests.domainsInvalid", { list: wrong.join(", ") })));
              },
            },
          ]}
        >
          <Select
            mode="tags"
            tokenSeparators={[",", " ", ";"]}
            open={false}
            aria-label={label("domains")}
          />
        </Form.Item>
      )}
      {canEdit && (
        <Button type="primary" htmlType="submit" loading={save.isPending}>
          {t("common.save")}
        </Button>
      )}
    </Form>
  );
}
