import { useState } from "react";
import {
  App,
  Button,
  Drawer,
  Form,
  Input,
  List,
  Popconfirm,
  Select,
  Space,
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import {
  useDomains,
  useLicenseOptions,
  useUserTemplates,
  type UserTemplate,
  type UserTemplateInput,
} from "../../api/users";
import { errorText } from "../../components/Gated";
import { Loaded, pickerText } from "../../components/Loaded";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { countryCode, countryCodePattern } from "../../lib/userForm";

/** User templates (admin center "User templates", inventory A-018): list, create, edit, delete. */
export function UserTemplatesDrawer({
  writable,
  onClose,
  onUse,
}: {
  writable: boolean;
  onClose: () => void;
  onUse: (t: UserTemplate) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const templates = useUserTemplates();
  const domains = useDomains();
  const options = useLicenseOptions();
  const [editing, setEditing] = useState<UserTemplate | "new" | null>(null);
  const drawer = useDiscardGuard(onClose);
  const form = useDiscardGuard(() => {
    drawer.clean();
    setEditing(null);
  });
  const changed = () => {
    drawer.changed();
    form.changed();
  };
  const verified = domains.data?.ok ? (domains.data.value ?? []) : [];

  const save = async (v: UserTemplateInput) => {
    try {
      if (editing === "new") await templates.create.mutateAsync(v);
      else if (editing)
        await templates.update.mutateAsync({ id: editing.id, updatedAt: editing.updatedAt, ...v });
      void message.success(t("users.templates.saved", { name: v.name }));
      form.done();
    } catch (e) {
      void message.error(errorText(t, e));
    }
  };

  return (
    <Drawer
      open
      size={640}
      title={t("users.templates.title")}
      onClose={drawer.close}
      destroyOnHidden
    >
      {editing === null ? (
        <>
          <Typography.Paragraph>
            {t("users.templates.help")}
          </Typography.Paragraph>
          {writable && (
            <Button
              type="primary"
              className="ba-gap"
              onClick={() => setEditing("new")}
            >
              {t("users.templates.add")}
            </Button>
          )}
          <Loaded query={templates.list}>
          <List<UserTemplate>
            loading={templates.list.isPending}
            dataSource={templates.list.data ?? []}
            locale={{ emptyText: t("users.templates.empty") }}
            renderItem={(tpl) => (
              <List.Item
                actions={[
                  <Button key="use" type="link" onClick={() => onUse(tpl)}>
                    {t("users.templates.use")}
                  </Button>,
                  ...(writable
                    ? [
                        <Button
                          key="edit"
                          type="link"
                          onClick={() => setEditing(tpl)}
                          aria-label={t("users.templates.editName", {
                            name: tpl.name,
                          })}
                        >
                          {t("common.edit")}
                        </Button>,
                        <Popconfirm
                          key="delete"
                          title={t("users.templates.deleteTitle", {
                            name: tpl.name,
                          })}
                          okText={t("common.delete")}
                          cancelText={t("home.cancel")}
                          okButtonProps={{ danger: true }}
                          onConfirm={() =>
                            templates.remove
                              .mutateAsync(tpl.id)
                              .catch(
                                (e: unknown) =>
                                  void message.error(errorText(t, e)),
                              )
                          }
                        >
                          <Button
                            type="link"
                            danger
                            aria-label={t("users.templates.deleteName", {
                              name: tpl.name,
                            })}
                          >
                            {t("common.delete")}
                          </Button>
                        </Popconfirm>,
                      ]
                    : []),
                ]}
              >
                <List.Item.Meta
                  title={tpl.name}
                  description={
                    <Space wrap size={4}>
                      {tpl.description && (
                        <Typography.Text type="secondary">
                          {tpl.description}
                        </Typography.Text>
                      )}
                      {tpl.domain && <Tag>@{tpl.domain}</Tag>}
                      {tpl.licenses.map((l) => (
                        <Tag key={l}>{l}</Tag>
                      ))}
                    </Space>
                  }
                />
              </List.Item>
            )}
          />
          </Loaded>
        </>
      ) : (
        // No shared form instance: it would keep what was typed for the template edited before and save it into this one.
        <Form<UserTemplateInput>
          layout="vertical"
          initialValues={editing === "new" ? { licenses: [] } : editing}
          onValuesChange={changed}
          onFinish={(v) => void save(v)}
        >
          <Form.Item
            name="name"
            label={t("users.templates.name")}
            rules={[
              {
                required: true,
                whitespace: true,
                message: t("users.required"),
              },
            ]}
          >
            <Input maxLength={64} />
          </Form.Item>
          <Form.Item
            name="description"
            label={t("users.templates.description")}
          >
            <Input maxLength={200} />
          </Form.Item>
          <Form.Item name="domain" label={t("users.field.domain")}>
            <Select
              allowClear
              loading={domains.isPending}
              notFoundContent={pickerText(t, domains, domains.data?.ok)}
              options={verified.map((d) => ({
                value: d.name,
                label: `@${d.unicodeName ?? d.name}`,
              }))}
            />
          </Form.Item>
          <Form.Item name="licenses" label={t("users.col.licenses")}>
            <Select
              mode="multiple"
              loading={options.isPending}
              notFoundContent={pickerText(t, options)}
              options={(options.data?.options ?? []).map((o) => ({
                value: o.sku,
                label: `${o.productName ?? o.product} — ${o.sku}`,
              }))}
            />
          </Form.Item>
          {(["jobTitle", "department", "office", "usageLocation"] as const).map(
            (f) => (
              <Form.Item
                key={f}
                name={f}
                label={t(`users.field.${f}`)}
                normalize={f === "usageLocation" ? countryCode : undefined}
                rules={f === "usageLocation" ? [{ pattern: countryCodePattern, message: t("error.location_invalid") }] : []}
              >
                <Input maxLength={f === "usageLocation" ? 2 : 128} />
              </Form.Item>
            ),
          )}
          <Space>
            <Button
              type="primary"
              htmlType="submit"
              loading={templates.create.isPending || templates.update.isPending}
            >
              {t("common.save")}
            </Button>
            <Button onClick={form.close}>{t("home.cancel")}</Button>
          </Space>
        </Form>
      )}
    </Drawer>
  );
}
