import { useState } from "react";
import {
  App,
  Button,
  Card,
  Form,
  Input,
  Modal,
  Select,
  Space,
  Spin,
  Switch,
  Table,
  Typography,
  type FormInstance,
} from "antd";
import { useTranslation } from "react-i18next";
import {
  useCrossTenant,
  type CrossTenantChange,
  type CrossTenantSettings,
} from "../../api/products";
import { errorText } from "../../components/Gated";
import { ErrorView } from "../../components/Pages";
import { SourceState } from "../../components/SourceState";
import { showRefused } from "../../lib/refusedField";
import { useFollowSaved } from "../../lib/savedValues";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { isDomainName } from "../../lib/settingsForms";

const guestKeys = [
  "inboundAllowed",
  "outboundAllowed",
  "inboundTrustMfa",
] as const;
const productKeys = [
  "externalAccessInbound",
  "externalAccessOutbound",
  "directConnectInbound",
  "directConnectOutbound",
] as const;

/** A partner's product value: null follows the default. The Select needs a string. */
const toChoice = (v: boolean | null) =>
  v === null ? "DEFAULT" : v ? "ALLOW" : "BLOCK";
const fromChoice = (v: string) => (v === "DEFAULT" ? null : v === "ALLOW");

/**
 * Cross-tenant access (A-067): how people of this organization and of partner organizations work together — as guests,
 * by external access (chat and calls) and direct connect (shared channels). Both organizations must allow (contract 4.1, 4.6).
 */
export function CrossTenantPage() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const ct = useCrossTenant();
  const [defaults] = Form.useForm<CrossTenantSettings>();
  const [editing, setEditing] = useState<{
    tenantId: string | null;
    name: string;
    settings: CrossTenantSettings;
  } | null>(null);
  const value = ct.get.data?.policy.value;
  if (ct.get.isPending) return <Spin />;
  if (ct.get.isError)
    return (
      <ErrorView error={ct.get.error} onRetry={() => void ct.get.refetch()} />
    );
  const d = ct.get.data;
  const label = (key: string) => t(`crossTenant.${key}`);
  const fail = (e: unknown) => void message.error(errorText(t, e));
  const saveDefaults = async () => {
    const v = await defaults.validateFields().catch(() => null);
    if (!v) return;
    ct.save
      .mutateAsync({ ...value!.default, ...v })
      .then(() => void message.success(t("common.saved")), fail);
  };
  const choice = (v: boolean | null) => label(`choice${toChoice(v)}`);
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.settings.crossTenant")}
      </Typography.Title>
      <Typography.Paragraph>{label("intro")}</Typography.Paragraph>
      {!value ? (
        <SourceState
          result={d.policy}
          systemName={t("systems.ID")}
          onRetry={() => void ct.get.refetch()}
        />
      ) : (
        <Space orientation="vertical" className="ba-full" size="large">
          <Card
            title={<h2 className="ba-card-title">{label("defaultTitle")}</h2>}
          >
            <Typography.Paragraph>{label("defaultHelp")}</Typography.Paragraph>
            {/* Saving a partner must not undo switches not saved yet. */}
            <FollowDefaults form={defaults} saved={value.default} />
            <Form
              form={defaults}
              layout="horizontal"
              labelCol={{ flex: "400px" }}
              labelAlign="left"
              labelWrap
              colon={false}
              disabled={!d.canEdit}
              initialValues={value.default}
            >
              {[...guestKeys, ...productKeys].map((k) => (
                <Form.Item
                  key={k}
                  name={k}
                  label={label(k)}
                  valuePropName="checked"
                >
                  <Switch aria-label={label(k)} />
                </Form.Item>
              ))}
              {d.canEdit && (
                <Button
                  type="primary"
                  loading={ct.save.isPending}
                  onClick={() => void saveDefaults()}
                >
                  {t("common.save")}
                </Button>
              )}
            </Form>
          </Card>
          <Card
            title={<h2 className="ba-card-title">{label("partnersTitle")}</h2>}
          >
            <Typography.Paragraph>{label("partnersHelp")}</Typography.Paragraph>
            {d.canEdit && (
              <Button
                className="ba-gap"
                onClick={() =>
                  setEditing({
                    tenantId: null,
                    name: "",
                    settings: {
                      ...value.default,
                      externalAccessInbound: null,
                      externalAccessOutbound: null,
                      directConnectInbound: null,
                      directConnectOutbound: null,
                    },
                  })
                }
              >
                {label("addPartner")}
              </Button>
            )}
            <div
              className="ba-table-scroll"
              tabIndex={0}
              role="region"
              aria-label={label("partnersTitle")}
            >
              <Table
                rowKey="tenantId"
                size="small"
                pagination={false}
                dataSource={value.partners}
                locale={{ emptyText: label("noPartners") }}
                columns={[
                  { title: label("organization"), dataIndex: "name" },
                  {
                    title: label("guests"),
                    key: "guests",
                    render: (_, p) =>
                      `${label("in")}: ${p.settings.inboundAllowed ? t("common.yes") : t("common.no")} · ${label("out")}: ${p.settings.outboundAllowed ? t("common.yes") : t("common.no")}`,
                  },
                  {
                    title: label("externalAccess"),
                    key: "ext",
                    render: (_, p) =>
                      `${choice(p.settings.externalAccessInbound)} / ${choice(p.settings.externalAccessOutbound)}`,
                  },
                  {
                    title: label("directConnect"),
                    key: "dc",
                    render: (_, p) =>
                      `${choice(p.settings.directConnectInbound)} / ${choice(p.settings.directConnectOutbound)}`,
                  },
                  ...(d.canEdit
                    ? [
                        {
                          title: label("actions"),
                          key: "actions",
                          render: (
                            _: unknown,
                            p: (typeof value.partners)[number],
                          ) => (
                            <Space>
                              <Button
                                size="small"
                                aria-label={t("crossTenant.editOf", {
                                  name: p.name,
                                })}
                                onClick={() => setEditing(p)}
                              >
                                {t("common.edit")}
                              </Button>
                              <Button
                                size="small"
                                danger
                                aria-label={t("crossTenant.removeOf", {
                                  name: p.name,
                                })}
                                onClick={() =>
                                  modal.confirm({
                                    title: t("crossTenant.removeConfirm", {
                                      name: p.name,
                                    }),
                                    content: label("removeHelp"),
                                    okText: label("remove"),
                                    okButtonProps: { danger: true },
                                    onOk: () =>
                                      ct.remove
                                        .mutateAsync({
                                          id: p.tenantId,
                                          name: p.name,
                                        })
                                        .then(() => undefined, fail),
                                  })
                                }
                              >
                                {label("remove")}
                              </Button>
                            </Space>
                          ),
                        },
                      ]
                    : []),
                ]}
              />
            </div>
          </Card>
        </Space>
      )}
      {editing && (
        <PartnerModal
          partner={editing}
          onClose={() => setEditing(null)}
          onSave={(c) =>
            ct.save
              .mutateAsync(c)
              .then(() => void message.success(t("common.saved")))
          }
          saving={ct.save.isPending}
        />
      )}
    </div>
  );
}

/** Rendered with the form: before the answer comes there are no values to follow. */
function FollowDefaults({ form, saved }: { form: FormInstance<CrossTenantSettings>; saved: CrossTenantSettings }) {
  useFollowSaved(form, saved);
  return null;
}

type PartnerValues = Pick<CrossTenantSettings, (typeof guestKeys)[number]> &
  Record<(typeof productKeys)[number], string> & { partnerDomain?: string };

function PartnerModal({
  partner,
  onClose,
  onSave,
  saving,
}: {
  partner: {
    tenantId: string | null;
    name: string;
    settings: CrossTenantSettings;
  };
  onClose: () => void;
  onSave: (c: CrossTenantChange) => Promise<void>;
  saving: boolean;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const guard = useDiscardGuard(onClose);
  const [form] = Form.useForm<PartnerValues>();
  const label = (key: string) => t(`crossTenant.${key}`);
  const adding = partner.tenantId === null;
  const title = adding
    ? label("addPartner")
    : t("crossTenant.editTitle", { name: partner.name });
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    onSave({
      partnerTenantId: partner.tenantId,
      partnerDomain: adding ? v.partnerDomain : null,
      inboundAllowed: v.inboundAllowed,
      outboundAllowed: v.outboundAllowed,
      inboundTrustMfa: v.inboundTrustMfa,
      externalAccessInbound: fromChoice(v.externalAccessInbound),
      externalAccessOutbound: fromChoice(v.externalAccessOutbound),
      directConnectInbound: fromChoice(v.directConnectInbound),
      directConnectOutbound: fromChoice(v.directConnectOutbound),
    }).then(guard.done, (e: unknown) => {
      if (!showRefused(form, t, e)) void message.error(errorText(t, e));
    });
  };
  return (
    <Modal
      open
      title={title}
      onCancel={guard.close}
      onOk={() => void submit()}
      okText={t("common.save")}
      confirmLoading={saving}
    >
      <Form
        form={form}
        onValuesChange={guard.changed}
        layout="vertical"
        initialValues={{
          ...partner.settings,
          ...Object.fromEntries(
            productKeys.map((k) => [k, toChoice(partner.settings[k])]),
          ),
        }}
      >
        {adding && (
          <Form.Item
            name="partnerDomain"
            label={label("partnerDomain")}
            extra={label("partnerDomainHelp")}
            rules={[
              { required: true, message: label("partnerDomainRule") },
              {
                validator: (_, v?: string) =>
                  !v || isDomainName(v.trim())
                    ? Promise.resolve()
                    : Promise.reject(new Error(label("partnerDomainRule"))),
              },
            ]}
          >
            <Input inputMode="url" />
          </Form.Item>
        )}
        {guestKeys.map((k) => (
          <Form.Item key={k} name={k} label={label(k)} valuePropName="checked">
            <Switch aria-label={label(k)} />
          </Form.Item>
        ))}
        {productKeys.map((k) => (
          <Form.Item key={k} name={k} label={label(k)}>
            <Select
              aria-label={label(k)}
              showSearch={{ optionFilterProp: "label" }}
              options={(["DEFAULT", "ALLOW", "BLOCK"] as const).map((c) => ({
                value: c,
                label: label(`choice${c}`),
              }))}
            />
          </Form.Item>
        ))}
      </Form>
    </Modal>
  );
}
