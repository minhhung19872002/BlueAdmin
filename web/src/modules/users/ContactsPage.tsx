import { useState } from "react";
import {
  App,
  Button,
  Drawer,
  Form,
  Input,
  Space,
  Switch,
  Table,
  Tag,
  Typography,
} from "antd";
import { PlusOutlined, UploadOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import {
  useContacts,
  type ContactValues,
  type MailContact,
} from "../../api/contacts";
import { ExportButton } from "../../components/ExportButton";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { ContactImport } from "./ContactImport";

const textFields = [
  "givenName",
  "familyName",
  "company",
  "jobTitle",
  "phone",
] as const;
const limits: Record<string, number> = {
  displayName: 256,
  email: 320,
  givenName: 128,
  familyName: 128,
  company: 256,
  jobTitle: 256,
  phone: 64,
};

/** Contacts (admin center Users › Contacts, A-019): outside addresses in the organisation's address book, kept by BlueMail. */
export function ContactsPage() {
  const { t } = useTranslation();
  const { message, modal } = App.useApp();
  const [search, setSearch] = useState("");
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const c = useContacts(search, cursors[cursors.length - 1]);
  const [editing, setEditing] = useState<MailContact | "new" | null>(null);
  const guard = useDiscardGuard(() => setEditing(null));
  const [importing, setImporting] = useState(false);
  const data = c.list.data;
  const canEdit = data?.canEdit === true;

  const save = async (v: ContactValues) => {
    // Empty optional text is "clear" (null), as BlueMail expects.
    const clean = Object.fromEntries(
      Object.entries(v).map(([k, x]) => [
        k,
        typeof x === "string"
          ? x.trim() === ""
            ? null
            : x.trim()
          : (x ?? null),
      ]),
    ) as ContactValues;
    try {
      if (editing === "new") await c.create.mutateAsync(clean);
      else if (editing) {
        const changes = Object.fromEntries(
          Object.entries(clean).filter(
            ([k, x]) =>
              (editing as unknown as Record<string, unknown>)[k] !== x,
          ),
        ) as ContactValues;
        if (Object.keys(changes).length > 0)
          await c.update.mutateAsync({
            id: editing.id,
            etag: editing.etag ?? "",
            changes,
          });
      }
      void message.success(t("contacts.saved", { name: clean.displayName }));
      guard.done();
    } catch (e) {
      // Changed by someone else: opening the contact again then shows the latest.
      if (editing !== "new") void c.list.refetch();
      void message.error(errorText(t, e));
    }
  };

  const remove = (x: MailContact) =>
    modal.confirm({
      title: t("contacts.deleteTitle", { name: x.displayName }),
      content: t("contacts.deleteBody"),
      okText: t("common.delete"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () =>
        c.remove
          .mutateAsync(x.id)
          .catch((e: unknown) => void message.error(errorText(t, e))),
    });

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.users.contacts")}
      </Typography.Title>
      <Typography.Paragraph>{t("contacts.help")}</Typography.Paragraph>
      <div className="ba-command-row">
      <Space className="ba-toolbar ba-commands" wrap size={4}>
        {canEdit && (
          <Button
            type="primary"
            icon={<PlusOutlined />}
            onClick={() => setEditing("new")}
          >
            {t("contacts.add")}
          </Button>
        )}
        {canEdit && (
          <Button icon={<UploadOutlined />} onClick={() => setImporting(true)}>
            {t("contacts.import.title")}
          </Button>
        )}
        <ExportButton
          href={`/api/contacts/export${search ? `?search=${encodeURIComponent(search)}` : ""}`}
        >
          {t("contacts.export")}
        </ExportButton>
      </Space>
        <Input.Search
          className="ba-search-inline"
          allowClear
          aria-label={t("contacts.search")}
          placeholder={t("contacts.search")}
          maxLength={200}
          onSearch={(v) => {
            setSearch(v.trim());
            setCursors([null]);
          }}
        />
      </div>
      <ContactImport
        open={importing}
        onClose={() => setImporting(false)}
        run={(csv) => c.importCsv.mutateAsync(csv)}
      />
      {data && !data.contacts.ok && (
        <SourceState
          result={data.contacts}
          systemName={t("systems.MAIL")}
          onRetry={() => void c.list.refetch()}
        />
      )}
      <Loaded query={c.list}>
      {/* A focusable, named scroll region: the table can be wider than a phone and is then scrolled by keyboard too. */}
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("nav.users.contacts")}
      >
        <Table<MailContact>
          rowKey="id"
          loading={c.list.isPending || c.list.isPlaceholderData}
          dataSource={data?.contacts.value ?? []}
          // Nothing is claimed when BlueMail did not answer (said above).
          locale={{ emptyText: data && !data.contacts.ok ? "–" : t("contacts.empty") }}
          pagination={false}
          columns={[
            { title: t("users.col.displayName"), dataIndex: "displayName" },
            { title: t("contacts.email"), dataIndex: "email" },
            { title: t("contacts.company"), dataIndex: "company" },
            {
              title: t("contacts.directory"),
              dataIndex: "hiddenFromDirectory",
              render: (hidden: boolean) => (
                <Tag>{hidden ? t("contacts.hidden") : t("contacts.shown")}</Tag>
              ),
            },
            ...(canEdit
              ? [
                  {
                    key: "actions",
                    title: t("contacts.actions"),
                    render: (_: unknown, x: MailContact) => (
                      <Space>
                        <Button
                          type="link"
                          onClick={() => setEditing(x)}
                          aria-label={t("contacts.editName", {
                            name: x.displayName,
                          })}
                        >
                          {t("common.edit")}
                        </Button>
                        <Button
                          type="link"
                          danger
                          onClick={() => remove(x)}
                          aria-label={t("contacts.deleteName", {
                            name: x.displayName,
                          })}
                        >
                          {t("common.delete")}
                        </Button>
                      </Space>
                    ),
                  },
                ]
              : []),
          ]}
        />
      </div>
      </Loaded>
      <Space className="ba-toolbar">
        <Button
          disabled={cursors.length < 2}
          onClick={() => setCursors(cursors.slice(0, -1))}
        >
          {t("contacts.previous")}
        </Button>
        <Button
          disabled={!data?.nextCursor || c.list.isPlaceholderData}
          onClick={() =>
            data?.nextCursor && setCursors([...cursors, data.nextCursor])
          }
        >
          {t("contacts.next")}
        </Button>
      </Space>
      {editing !== null && (
        <Drawer
          open
          size={560}
          title={
            editing === "new"
              ? t("contacts.add")
              : t("contacts.editName", { name: editing.displayName })
          }
          onClose={guard.close}
          destroyOnHidden
        >
          {/* No shared form instance: it would keep the contact edited before and save it into this one. */}
          <Form<ContactValues>
            layout="vertical"
            initialValues={
              editing === "new" ? { hiddenFromDirectory: false } : editing
            }
            onValuesChange={guard.changed}
            onFinish={(v) => void save(v)}
          >
            <Form.Item
              name="displayName"
              label={t("users.col.displayName")}
              rules={[
                {
                  required: true,
                  whitespace: true,
                  message: t("users.required"),
                },
              ]}
            >
              <Input maxLength={limits.displayName} />
            </Form.Item>
            <Form.Item
              name="email"
              label={t("contacts.email")}
              rules={[
                {
                  required: true,
                  type: "email",
                  message: t("error.email_invalid"),
                },
              ]}
            >
              <Input maxLength={limits.email} inputMode="email" />
            </Form.Item>
            {textFields.map((f) => (
              <Form.Item key={f} name={f} label={t(`contacts.${f}`)}>
                <Input maxLength={limits[f]} />
              </Form.Item>
            ))}
            <Form.Item
              name="hiddenFromDirectory"
              label={t("contacts.hideLabel")}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
            <Space>
              <Button
                type="primary"
                htmlType="submit"
                loading={c.create.isPending || c.update.isPending}
              >
                {t("common.save")}
              </Button>
              <Button onClick={guard.close}>
                {t("home.cancel")}
              </Button>
            </Space>
          </Form>
        </Drawer>
      )}
    </div>
  );
}
