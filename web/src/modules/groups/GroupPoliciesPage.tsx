import { useEffect } from "react";
import {
  Alert,
  App,
  Button,
  Form,
  Input,
  InputNumber,
  Radio,
  Select,
  Switch,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import { useGroupPolicy, useGroups, type GroupPolicy } from "../../api/groups";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { OwnerlessPolicyCard } from "./OwnerlessPolicyCard";

interface Values {
  prefix: string;
  suffix: string;
  blockedWords: string[];
  enabled: boolean;
  days: number;
  appliesTo: "ALL" | "GROUPS";
  groupIds: string[];
}

const toValues = (p: GroupPolicy): Values => ({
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
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const p = useGroupPolicy();
  const groups = useGroups("", "", null);
  const [form] = Form.useForm<Values>();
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
    const v = await form.validateFields();
    if (!data?.eTag) return;
    p.save
      .mutateAsync({
        eTag: data.eTag,
        policy: {
          naming: {
            prefix: v.prefix,
            suffix: v.suffix,
            blockedWords: v.blockedWords,
          },
          expiration: {
            enabled: v.enabled,
            days: v.days,
            appliesTo: v.appliesTo,
            groupIds: v.appliesTo === "GROUPS" ? v.groupIds : [],
          },
        },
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
                <InputNumber min={30} max={3650} />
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
                  <Select
                    mode="multiple"
                    showSearch={{ optionFilterProp: "label" }}
                    aria-label={t("groupPolicy.groups")}
                    options={(groups.data?.groups.value ?? []).map((g) => ({
                      value: g.id,
                      label: g.displayName,
                    }))}
                  />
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
                    date: new Date(
                      policy.value.expiration.since,
                    ).toLocaleDateString(i18n.language),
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
