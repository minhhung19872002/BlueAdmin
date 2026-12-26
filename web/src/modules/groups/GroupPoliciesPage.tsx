import { useEffect, useState } from "react";
import { useQueries } from "@tanstack/react-query";
import {
  Alert,
  App,
  Button,
  Form,
  Input,
  InputNumber,
  Radio,
  Select,
  Spin,
  Switch,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { http } from "../../api/client";
import { useGroupPolicy, useGroups, type GroupDetail, type GroupPolicy } from "../../api/groups";
import { Loaded, pickerText } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { groupPolicyBody, type GroupPolicyValues } from "../../lib/groupForms";
import { OwnerlessPolicyCard } from "./OwnerlessPolicyCard";

const toValues = (p: GroupPolicy): GroupPolicyValues => ({
  prefix: p.naming.prefix ?? "",
  suffix: p.naming.suffix ?? "",
  blockedWords: p.naming.blockedWords ?? [],
  enabled: p.expiration.enabled,
  days: p.expiration.days,
  appliesTo: p.expiration.appliesTo,
  groupIds: p.expiration.groupIds ?? [],
});

/** Group policies (A-023): naming and expiry. BlueID applies them wherever a group is made or renamed (contract 1.28). */
export function GroupPoliciesPage() {
  const { t } = useTranslation();
  const { day } = useWhen();
  const { message } = App.useApp();
  const p = useGroupPolicy();
  const [form] = Form.useForm<GroupPolicyValues>();
  const data = p.get.data;
  const policy = data?.policy;
  const appliesTo = Form.useWatch("appliesTo", form);
  const enabled = Form.useWatch("enabled", form);
  const prefix = Form.useWatch("prefix", form) ?? "";
  const suffix = Form.useWatch("suffix", form) ?? "";

  useEffect(() => {
    if (policy?.value) form.setFieldsValue(toValues(policy.value));
  }, [policy?.value, form]);

  const save = async () => {
    // The form shows what is missing.
    const v = await form.validateFields().catch(() => undefined);
    if (!v || !data?.eTag || !policy?.value) return;
    p.save
      .mutateAsync({
        eTag: data.eTag,
        policy: groupPolicyBody(v, policy.value),
      })
      .then(() => void message.success(t("common.saved")))
      .catch((e: unknown) => {
        void message.error(errorText(t, e));
        void p.get.refetch();
      });
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.groups.policies")}
      </Typography.Title>
      <Typography.Paragraph>{t("groupPolicy.help")}</Typography.Paragraph>
      {p.get.isPending && <Spin />}
      <Loaded query={p.get} />
      {policy && !policy.ok && (
        <SourceState
          result={policy}
          systemName={t("systems.ID")}
          onRetry={() => void p.get.refetch()}
        />
      )}
      {policy?.ok && (
        <Form
          form={form}
          layout="vertical"
          disabled={!data?.canEdit}
          className="ba-form-grid"
        >
          <Typography.Title level={2} className="ba-h3">
            {t("groupPolicy.naming")}
          </Typography.Title>
          <Form.Item
            name="prefix"
            label={t("groupPolicy.prefix")}
            rules={[{ max: 50 }]}
          >
            <Input maxLength={50} />
          </Form.Item>
          <Form.Item
            name="suffix"
            label={t("groupPolicy.suffix")}
            rules={[{ max: 50 }]}
          >
            <Input maxLength={50} />
          </Form.Item>
          <Typography.Paragraph type="secondary">
            {t("groupPolicy.preview", {
              name: `${prefix}${t("groupPolicy.sample")}${suffix}`,
            })}
          </Typography.Paragraph>
          <Form.Item
            name="blockedWords"
            label={t("groupPolicy.blockedWords")}
            extra={t("groupPolicy.blockedWordsHelp")}
            rules={[
              {
                validator: (_, v?: string[]) =>
                  (v ?? []).every((w) => w.trim().length <= 64)
                    ? Promise.resolve()
                    : Promise.reject(new Error(t("error.too_long"))),
              },
            ]}
          >
            <Select
              mode="tags"
              tokenSeparators={[","]}
              open={false}
              aria-label={t("groupPolicy.blockedWords")}
            />
          </Form.Item>

          <Typography.Title level={2} className="ba-h3">
            {t("groupPolicy.expiration")}
          </Typography.Title>
          <Form.Item
            name="enabled"
            label={t("groupPolicy.expiryOn")}
            valuePropName="checked"
          >
            <Switch />
          </Form.Item>
          {enabled && (
            <>
              <Form.Item
                name="days"
                label={t("groupPolicy.days")}
                rules={[
                  { required: true },
                  { type: "number", min: 30, max: 3650 },
                ]}
              >
                <InputNumber min={30} max={3650} precision={0} />
              </Form.Item>
              <Form.Item name="appliesTo" label={t("groupPolicy.appliesTo")}>
                <Radio.Group
                  options={[
                    { value: "ALL", label: t("groupPolicy.all") },
                    { value: "GROUPS", label: t("groupPolicy.selected") },
                  ]}
                />
              </Form.Item>
              {appliesTo === "GROUPS" && (
                <Form.Item
                  name="groupIds"
                  label={t("groupPolicy.groups")}
                  rules={[
                    {
                      required: true,
                      type: "array",
                      min: 1,
                      message: t("groupPolicy.groupsRequired"),
                    },
                  ]}
                >
                  <PolicyGroups />
                </Form.Item>
              )}
              <Alert
                type="info"
                showIcon
                className="ba-gap"
                title={t("groupPolicy.expiryNote")}
              />
              {policy.value?.expiration.since && (
                <Typography.Paragraph type="secondary">
                  {t("groupPolicy.since", {
                    date: day(policy.value.expiration.since),
                  })}
                </Typography.Paragraph>
              )}
            </>
          )}
        </Form>
      )}
      {policy?.ok && data?.canEdit && (
        <Button
          type="primary"
          loading={p.save.isPending}
          onClick={() => void save()}
        >
          {t("common.save")}
        </Button>
      )}
      <OwnerlessPolicyCard />
    </div>
  );
}

/** Most chosen groups shown by name; the rest are counted ("+ 12"), so a long list does not ask BlueID for hundreds of names. */
const maxShown = 20;

/** The groups the expiry covers: searched at BlueID while typing (a list holds only 50), the chosen ones shown by name. */
function PolicyGroups({
  value = [],
  onChange,
}: {
  value?: string[];
  onChange?: (ids: string[]) => void;
}) {
  const { t } = useTranslation();
  const [search, setSearch] = useState("");
  const [known, setKnown] = useState<Record<string, string>>({});
  const found = useGroups("", search, null);
  const list = found.data?.groups.value ?? [];
  const names = {
    ...known,
    ...Object.fromEntries(list.map((g) => [g.id, g.displayName])),
  };
  // Names of the saved groups the search did not bring.
  const missing = value.slice(0, maxShown).filter((id) => !names[id]);
  const read = useQueries({
    queries: missing.map((id) => ({
      queryKey: ["group", id],
      queryFn: ({ signal }: { signal: AbortSignal }) =>
        http.get<GroupDetail>(`/api/groups/${encodeURIComponent(id)}`, signal),
      staleTime: 300_000,
    })),
  });
  const nameOf = (id: string) => {
    if (names[id]) return names[id];
    const q = read[missing.indexOf(id)];
    return q?.data?.group.displayName ?? (q?.isPending ? t("app.loading") : id);
  };
  return (
    <Select
      mode="multiple"
      showSearch={{ filterOption: false, onSearch: setSearch }}
      aria-label={t("groupPolicy.groups")}
      maxTagCount={maxShown}
      value={value}
      onChange={(ids: string[]) => {
        setKnown(names);
        onChange?.(ids);
      }}
      labelRender={(l) => nameOf(String(l.value))}
      loading={found.isFetching}
      options={list.map((g) => ({ value: g.id, label: g.displayName }))}
      notFoundContent={pickerText(t, found, found.data?.groups.ok !== false)}
    />
  );
}
