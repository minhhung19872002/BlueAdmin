import { useState } from "react";
import {
  Alert,
  App,
  Button,
  Drawer,
  Form,
  Input,
  InputNumber,
  Modal,
  Segmented,
  Select,
  Space,
  Table,
  Typography,
} from "antd";
import { PlusOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { Link, useSearchParams } from "react-router-dom";
import {
  sharingLevels,
  useSites,
  type Sharing,
  type Site,
  type SiteChanges,
} from "../../api/sites";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { UserPicker } from "../../components/UserPicker";
import { formatBytes } from "../../lib/format";
import { quotaChange, quotaInGb } from "../../lib/groupForms";
import { siteOwnerName as ownerName } from "../../lib/siteOwner";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { DeletedSites } from "./DeletedSites";

/** Sites (admin center Resources › Sites, A-027): BlueDrive's shared spaces, with owners, storage and outside sharing. Deleted ones have their own tab. */
export function SitesPage() {
  const { t } = useTranslation();
  const [params, setParams] = useSearchParams();
  const deleted = params.get("tab") === "deleted";
  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.groups.sites")}
      </Typography.Title>
      <Segmented
        className="ba-pivot"
        aria-label={t("nav.groups.sites")}
        value={deleted ? "deleted" : "active"}
        onChange={(v) => setParams(v === "deleted" ? { tab: "deleted" } : {})}
        options={[
          { value: "active", label: t("sites.tab.active") },
          { value: "deleted", label: t("sites.tab.deleted") },
        ]}
      />
      {deleted ? <DeletedSites /> : <ActiveSites />}
    </div>
  );
}

function ActiveSites() {
  const { t, i18n } = useTranslation();
  const { message, modal } = App.useApp();
  const [search, setSearch] = useState("");
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const s = useSites(search, cursors[cursors.length - 1]);
  const [adding, setAdding] = useState(false);
  const [open, setOpen] = useState<Site | null>(null);
  const data = s.list.data;
  const canEdit = data?.canEdit === true;
  const bytes = (n: number) => formatBytes(n, i18n.language);

  const remove = (x: Site) =>
    modal.confirm({
      title: t("sites.deleteTitle", { name: x.site.name }),
      content: t("sites.deleteBody"),
      okText: t("common.delete"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () =>
        s.remove
          .mutateAsync(x.site.id)
          .then(() => {
            void message.success(t("sites.deleted", { name: x.site.name }));
            setOpen(null);
          })
          .catch((e: unknown) => void message.error(errorText(t, e))),
    });

  return (
    <>
      <Typography.Paragraph>{t("sites.help")}</Typography.Paragraph>
      <div className="ba-command-row">
      <Space className="ba-toolbar ba-commands" wrap size={4}>
        {canEdit && (
          <Button
            type="primary"
            icon={<PlusOutlined />}
            onClick={() => setAdding(true)}
          >
            {t("sites.add")}
          </Button>
        )}
      </Space>
        <Input.Search
          className="ba-search-inline"
          allowClear
          aria-label={t("sites.search")}
          placeholder={t("sites.search")}
          maxLength={200}
          onSearch={(v) => {
            setSearch(v.trim());
            setCursors([null]);
          }}
        />
      </div>
      {data && !data.sites.ok && (
        <SourceState
          result={data.sites}
          systemName={t("systems.DRIVE")}
          onRetry={() => void s.list.refetch()}
        />
      )}
      <Loaded query={s.list}>
      {(!data || data.sites.ok) && (
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("nav.groups.sites")}
      >
        <Table<Site>
          rowKey={(x) => x.site.id}
          loading={s.list.isFetching}
          dataSource={data?.sites.value ?? []}
          locale={{ emptyText: t("sites.empty") }}
          pagination={false}
          columns={[
            {
              title: t("sites.col.name"),
              key: "name",
              render: (_, x) => (
                <Button type="link" onClick={() => setOpen(x)}>
                  {x.site.name}
                </Button>
              ),
            },
            {
              title: t("sites.col.url"),
              key: "url",
              render: (_, x) =>
                x.site.url && (
                  <a href={x.site.url} target="_blank" rel="noreferrer">
                    {x.site.url}
                  </a>
                ),
            },
            {
              title: t("sites.col.owner"),
              key: "owner",
              render: (_, x) => (x.owners[0] ? ownerName(x.owners[0]) : ""),
            },
            {
              title: t("sites.col.storage"),
              key: "storage",
              render: (_, x) =>
                x.site.storageQuotaBytes
                  ? t("sites.storageOf", {
                      used: bytes(x.site.storageUsedBytes),
                      quota: bytes(x.site.storageQuotaBytes),
                    })
                  : bytes(x.site.storageUsedBytes),
            },
            {
              title: t("sites.col.sharing"),
              key: "sharing",
              render: (_, x) =>
                x.site.externalSharing
                  ? t(`sites.sharing.${x.site.externalSharing}`)
                  : x.site.effectiveExternalSharing
                    ? t("sites.orgLevel", {
                        level: t(`sites.sharing.${x.site.effectiveExternalSharing}`),
                      })
                    : t("sites.sharing.ORG_DEFAULT"),
            },
          ]}
        />
      </div>
      )}
      </Loaded>
      <Space className="ba-toolbar">
        <Button
          disabled={cursors.length === 1}
          onClick={() => setCursors(cursors.slice(0, -1))}
        >
          {t("common.previous")}
        </Button>
        <Button
          disabled={s.list.isPlaceholderData || !data?.nextCursor}
          onClick={() => setCursors([...cursors, data!.nextCursor])}
        >
          {t("common.next")}
        </Button>
      </Space>
      {adding && (
        <AddSiteModal
          onClose={() => setAdding(false)}
          onSave={async (v) => {
            try {
              await s.create.mutateAsync(v);
              void message.success(t("sites.added", { name: v.name }));
              setAdding(false);
            } catch (e) {
              void message.error(errorText(t, e));
            }
          }}
        />
      )}
      {open && (
        <SiteDrawer
          site={open}
          canEdit={canEdit}
          onClose={() => setOpen(null)}
          onDelete={() => remove(open)}
          onSave={async (changes) => {
            try {
              const r = await s.update.mutateAsync({
                id: open.site.id,
                etag: open.site.etag ?? "",
                changes,
              });
              void message.success(t("sites.saved", { name: r.site.name }));
              setOpen(r);
              return true;
            } catch (e) {
              void message.error(errorText(t, e));
              // Someone else may have changed the site: opening it again must show the latest, not the same old version.
              void s.list.refetch();
              return false;
            }
          }}
        />
      )}
    </>
  );
}

function AddSiteModal({
  onClose,
  onSave,
}: {
  onClose: () => void;
  onSave: (v: { name: string; owners: string[] }) => Promise<void>;
}) {
  const { t } = useTranslation();
  const [form] = Form.useForm<{ name: string; owners: string[] }>();
  const guard = useDiscardGuard(onClose);
  const [saving, setSaving] = useState(false);
  return (
    <Modal
      open
      title={t("sites.add")}
      okText={t("sites.add")}
      cancelText={t("home.cancel")}
      confirmLoading={saving}
      onCancel={guard.close}
      onOk={() =>
        void form.validateFields().then(async (v) => {
          setSaving(true);
          try {
            await onSave({ name: v.name.trim(), owners: v.owners });
          } finally {
            setSaving(false);
          }
        }, () => undefined)
      }
      destroyOnHidden
    >
      <Form form={form} layout="vertical" initialValues={{ owners: [] }} onValuesChange={guard.changed}>
        <Form.Item
          name="name"
          label={t("sites.col.name")}
          rules={[
            {
              required: true,
              whitespace: true,
              max: 255,
              message: t("sites.nameRequired"),
            },
          ]}
        >
          <Input maxLength={255} />
        </Form.Item>
        <Form.Item
          name="owners"
          label={t("sites.owners")}
          extra={t("sites.ownersHelp")}
          rules={[
            {
              validator: (_, v: string[] | undefined) =>
                v && v.length > 0
                  ? Promise.resolve()
                  : Promise.reject(new Error(t("sites.ownersRequired"))),
            },
          ]}
        >
          <OwnersField label={t("sites.owners")} />
        </Form.Item>
      </Form>
    </Modal>
  );
}

/** The owners picker as a form control (value = ids, the first is the primary owner). */
function OwnersField({
  value,
  onChange,
  label,
  initialOptions,
  disabled,
}: {
  value?: string[];
  onChange?: (v: string[]) => void;
  label: string;
  initialOptions?: { value: string; label: string }[];
  disabled?: boolean;
}) {
  return (
    <UserPicker
      multiple
      label={label}
      value={value}
      disabled={disabled}
      initialOptions={initialOptions}
      onChange={() => undefined}
      onChangeMany={(ids) => onChange?.(ids)}
    />
  );
}

function SiteDrawer({
  site,
  canEdit,
  onClose,
  onSave,
  onDelete,
}: {
  site: Site;
  canEdit: boolean;
  onClose: () => void;
  /** True when it was saved. */
  onSave: (changes: SiteChanges) => Promise<boolean>;
  onDelete: () => void;
}) {
  const { t, i18n } = useTranslation();
  const { message } = App.useApp();
  const [form] = Form.useForm<{
    name: string;
    quotaGb: number | null;
    sharing: Sharing | "ORG_DEFAULT";
    owners: string[];
  }>();
  const [saving, setSaving] = useState(false);
  const guard = useDiscardGuard(onClose);
  const x = site.site;

  const save = async () => {
    // The form shows what is missing.
    const v = await form.validateFields().catch(() => undefined);
    if (!v) return;
    const changes: SiteChanges = {};
    if (v.name.trim() !== x.name) changes.name = v.name.trim();
    const quota = quotaChange(v.quotaGb, x.storageQuotaBytes);
    if (quota !== undefined) changes.storageQuotaBytes = quota;
    const sharing = v.sharing === "ORG_DEFAULT" ? null : v.sharing;
    if (sharing !== x.externalSharing) changes.externalSharing = sharing;
    if (!x.groupId && v.owners.join(",") !== x.owners.join(",")) changes.owners = v.owners;
    if (Object.keys(changes).length === 0) {
      void message.info(t("error.no_changes"));
      return;
    }
    setSaving(true);
    try {
      if (await onSave(changes)) guard.clean();
    } finally {
      setSaving(false);
    }
  };

  return (
    <Drawer
      open
      onClose={guard.close}
      title={x.name}
      size="large"
      destroyOnHidden
      extra={
        canEdit && (
          <Space>
            {!x.groupId && (
              <Button danger onClick={onDelete}>
                {t("common.delete")}
              </Button>
            )}
            <Button type="primary" loading={saving} onClick={() => void save()}>
              {t("common.save")}
            </Button>
          </Space>
        )
      }
    >
      <Typography.Paragraph type="secondary">
        {t("sites.storageUsed", {
          used: formatBytes(x.storageUsedBytes, i18n.language),
        })}
      </Typography.Paragraph>
      {x.groupId && (
        <Alert
          type="info"
          showIcon
          className="ba-gap"
          title={t("sites.ofGroup")}
          action={
            <Link to={`/groups/${encodeURIComponent(x.groupId)}`}>
              {t("sites.openGroup")}
            </Link>
          }
        />
      )}
      <Form
        form={form}
        layout="vertical"
        disabled={!canEdit}
        onValuesChange={guard.changed}
        initialValues={{
          name: x.name,
          quotaGb: quotaInGb(x.storageQuotaBytes),
          sharing: x.externalSharing ?? "ORG_DEFAULT",
          owners: x.owners,
        }}
      >
        <Form.Item
          name="name"
          label={t("sites.col.name")}
          rules={[
            {
              required: true,
              whitespace: true,
              max: 255,
              message: t("sites.nameRequired"),
            },
          ]}
        >
          <Input maxLength={255} />
        </Form.Item>
        <Form.Item
          name="quotaGb"
          label={t("sites.quota")}
          extra={t("sites.quotaHelp")}
          // A limit can be changed, not taken away.
          rules={[
            {
              validator: (_, v: number | null) =>
                v || !x.storageQuotaBytes || v === quotaInGb(x.storageQuotaBytes)
                  ? Promise.resolve()
                  : Promise.reject(new Error(t("sites.quotaHelp"))),
            },
          ]}
        >
          <InputNumber min={0.1} max={100000} step={1} />
        </Form.Item>
        <Form.Item name="sharing" label={t("sites.col.sharing")}>
          <Select
            showSearch={{ optionFilterProp: "label" }}
            options={(["ORG_DEFAULT", ...sharingLevels] as const).map((k) => ({
              value: k,
              label: t(`sites.sharing.${k}`),
            }))}
          />
        </Form.Item>
        {x.groupId ? (
          <Form.Item label={t("sites.owners")}>
            {site.owners.map(ownerName).join(", ")}
          </Form.Item>
        ) : (
          <Form.Item
            name="owners"
            label={t("sites.owners")}
            extra={t("sites.ownersHelp")}
            rules={[
              {
                validator: (_, v: string[] | undefined) =>
                  v && v.length > 0
                    ? Promise.resolve()
                    : Promise.reject(new Error(t("sites.ownersRequired"))),
              },
            ]}
          >
            <OwnersField
              label={t("sites.owners")}
              initialOptions={site.owners.map((o) => ({
                value: o.id,
                label: o.userPrincipalName
                  ? `${ownerName(o)} (${o.userPrincipalName})`
                  : ownerName(o),
              }))}
            />
          </Form.Item>
        )}
      </Form>
    </Drawer>
  );
}
