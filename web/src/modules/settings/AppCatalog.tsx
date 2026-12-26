import { useState } from "react";
import { Fact, Facts } from "../../components/Facts";
import {
  Alert,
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
  Tag,
  Typography,
} from "antd";
import { useTranslation } from "react-i18next";
import {
  catalogCategories,
  useAddFromCatalog,
  useAppCatalog,
  useAppListing,
  useSaveAppListing,
  type AppListingChange,
  type CatalogApp,
} from "../../api/apps";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { showRefused } from "../../lib/refusedField";
import { useUnsaved } from "../../lib/unsavedForms";
import { SourceState } from "../../components/SourceState";

/**
 * Integrated apps › Get apps (A-066; BlueID 1.35, B-30): other publishers' apps a platform operator approved. Adding one shows who
 * publishes it and what it asks for first; granting admin consent stays a separate step (permissions or requested apps).
 */
export function AppCatalog() {
  const { t } = useTranslation();
  const [search, setSearch] = useState("");
  const [category, setCategory] = useState<string | null>(null);
  const [cursors, setCursors] = useState<string[]>([]);
  const [adding, setAdding] = useState<CatalogApp | null>(null);
  const cursor = cursors.length > 0 ? cursors[cursors.length - 1] : null;
  const data = useAppCatalog(search, category, cursor);
  const d = data.data;
  const page = d?.apps.ok ? d.apps.value : null;
  const reset = () => setCursors([]);
  return (
    <Card title={<h2 className="ba-card-title">{t("apps.catalog.title")}</h2>}>
      <Typography.Paragraph type="secondary">
        {t("apps.catalog.help")}
      </Typography.Paragraph>
      {d && !d.apps.ok ? (
        <SourceState
          result={d.apps}
          systemName={t("systems.ID")}
          onRetry={() => void data.refetch()}
        />
      ) : (
        <>
          <Space className="ba-toolbar" wrap>
            <Input.Search
              allowClear
              maxLength={100}
              aria-label={t("apps.catalog.search")}
              placeholder={t("apps.catalog.search")}
              onSearch={(v) => {
                setSearch(v.trim());
                reset();
              }}
            />
            <Select
              allowClear
              className="ba-filter-select"
              aria-label={t("apps.catalog.category")}
              placeholder={t("apps.catalog.allCategories")}
              value={category}
              onChange={(v: string | undefined) => {
                setCategory(v ?? null);
                reset();
              }}
              options={catalogCategories.map((c) => ({
                value: c,
                label: t(`apps.catalog.categories.${c}`),
              }))}
            />
          </Space>
          <Loaded query={data}>
          <div
            className="ba-table-scroll"
            tabIndex={0}
            role="region"
            aria-label={t("apps.catalog.title")}
          >
            <Table<CatalogApp>
              rowKey="applicationId"
              size="small"
              loading={data.isFetching}
              pagination={false}
              dataSource={page?.items ?? []}
              locale={{ emptyText: t("apps.catalog.none") }}
              columns={[
                {
                  title: t("apps.col.name"),
                  key: "name",
                  className: "ba-col-text",
                  render: (_, a) => (
                    <>
                      <Typography.Text strong>{a.application}</Typography.Text>
                      {a.description && (
                        <Typography.Paragraph type="secondary">
                          {a.description}
                        </Typography.Paragraph>
                      )}
                    </>
                  ),
                },
                {
                  title: t("apps.external.publisher"),
                  key: "publisher",
                  render: (_, a) => <Publisher app={a} />,
                },
                {
                  title: t("apps.catalog.category"),
                  key: "category",
                  render: (_, a) => t(`apps.catalog.categories.${a.category}`, { defaultValue: a.category }),
                },
                {
                  title: t("apps.actions"),
                  key: "actions",
                  render: (_, a) =>
                    a.blocked ? (
                      <Tag color="error">{t("apps.catalog.blocked")}</Tag>
                    ) : a.added ? (
                      <Tag color="success">{t("apps.external.added")}</Tag>
                    ) : d?.canEdit ? (
                      <Button
                        size="small"
                        aria-label={t("apps.catalog.addOf", {
                          name: a.application,
                        })}
                        onClick={() => setAdding(a)}
                      >
                        {t("apps.catalog.add")}
                      </Button>
                    ) : null,
                },
              ]}
            />
          </div>
          </Loaded>
          <Space className="ba-pager" wrap>
            <Button
              disabled={cursors.length === 0}
              onClick={() => setCursors((c) => c.slice(0, -1))}
            >
              {t("apps.catalog.previous")}
            </Button>
            <Button
              disabled={!page?.nextCursor}
              onClick={() =>
                page?.nextCursor &&
                setCursors((c) => [...c, page.nextCursor as string])
              }
            >
              {t("apps.catalog.next")}
            </Button>
          </Space>
        </>
      )}
      {adding && <AddCatalogApp app={adding} onClose={() => setAdding(null)} />}
    </Card>
  );
}

function Publisher({ app }: { app: CatalogApp }) {
  const { t } = useTranslation();
  return (
    <Space size={4} wrap>
      <span>{app.publisher}</span>
      {app.verifiedPublisher ? (
        <Tag color="success">
          {t("apps.catalog.verified", { domain: app.publisherDomain })}
        </Tag>
      ) : (
        <Tag color="warning">{t("apps.catalog.unverified")}</Tag>
      )}
    </Space>
  );
}

/** Shows who publishes the app and what it asks for, then adds it to the organization. */
function AddCatalogApp({
  app,
  onClose,
}: {
  app: CatalogApp;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const add = useAddFromCatalog();
  const link = (url: string | null) =>
    url ? (
      <Typography.Link href={url} target="_blank" rel="noopener noreferrer">
        {url}
      </Typography.Link>
    ) : (
      "—"
    );
  return (
    <Modal
      open
      title={t("apps.catalog.addTitle", { name: app.application })}
      onCancel={onClose}
      okText={t("apps.catalog.add")}
      confirmLoading={add.isPending}
      onOk={() =>
        add.mutateAsync(app.clientId).then(
          () => {
            void message.success(
              t("apps.external.added_one", { name: app.application }),
            );
            onClose();
          },
          (e: unknown) => void message.error(errorText(t, e)),
        )
      }
    >
      {!app.verifiedPublisher && (
        <Alert
          type="warning"
          showIcon
          className="ba-gap"
          title={t("apps.catalog.unverifiedHelp")}
        />
      )}
      <Facts>
        <Fact label={t("apps.external.publisher")}>
          <Publisher app={app} />
        </Fact>
        <Fact label={t("apps.catalog.permissions")}>
          {app.scopes.join(", ") || "—"}
        </Fact>
        <Fact label={t("apps.catalog.adminPermissions")}>
          {app.adminConsentScopes.join(", ") ||
            t("apps.catalog.noAdminPermissions")}
        </Fact>
        <Fact label={t("apps.catalog.homepage")}>
          {link(app.homepageUrl)}
        </Fact>
        <Fact label={t("apps.catalog.privacy")}>
          {link(app.privacyUrl)}
        </Fact>
        <Fact label={t("apps.catalog.terms")}>
          {link(app.termsUrl)}
        </Fact>
      </Facts>
      <Typography.Paragraph type="secondary">
        {t("apps.catalog.addHelp")}
      </Typography.Paragraph>
    </Modal>
  );
}

/**
 * Catalog listing of one of the organization's own multi-tenant apps (B-30): what other organizations would see once a platform
 * operator approves it. Any change sends it back to review; the last approved version stays visible meanwhile.
 */
export function CatalogListing({
  appId,
  name,
  canEdit,
}: {
  appId: string;
  name: string;
  canEdit: boolean;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const listing = useAppListing(appId);
  const save = useSaveAppListing(appId);
  const [form] = Form.useForm<AppListingChange>();
  const [dirty, setDirty] = useState(false);
  useUnsaved(dirty);
  const value = listing.data?.ok ? listing.data.value : null;
  const listed = Form.useWatch("listed", form);
  const https = {
    pattern: /^https:\/\/\S+$/,
    message: t("apps.listing.httpsRule"),
  };
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    save.mutateAsync({ ...v, listed: !!v.listed, name }).then(
      (r) => {
        setDirty(false);
        void message.success(
          r.listed ? t("apps.listing.submitted") : t("apps.listing.withdrawn"),
        );
      },
      (e: unknown) => {
        if (!showRefused(form, t, e)) void message.error(errorText(t, e));
      },
    );
  };
  return (
    <Card
      size="small"
      title={<h3 className="ba-card-title">{t("apps.listing.title")}</h3>}
    >
      <Typography.Paragraph type="secondary">
        {t("apps.listing.help")}
      </Typography.Paragraph>
      {listing.data && !listing.data.ok ? (
        <SourceState
          result={listing.data}
          systemName={t("systems.ID")}
          onRetry={() => void listing.refetch()}
        />
      ) : value ? (
        <>
          {value.status && (
            <Alert
              role="status"
              showIcon
              className="ba-gap"
              type={
                value.status === "LISTED"
                  ? "success"
                  : value.status === "REJECTED"
                    ? "error"
                    : "info"
              }
              title={
                t(`apps.listing.status.${value.status}`) +
                (value.visible && value.status !== "LISTED"
                  ? " · " + t("apps.listing.stillVisible")
                  : "")
              }
              description={
                value.reviewReason
                  ? t("apps.listing.reason", { reason: value.reviewReason })
                  : undefined
              }
            />
          )}
          <Form
            form={form}
            layout="vertical"
            disabled={!canEdit}
            onValuesChange={() => setDirty(true)}
            initialValues={value}
          >
            <Form.Item
              name="listed"
              label={t("apps.listing.listed")}
              valuePropName="checked"
            >
              <Switch />
            </Form.Item>
            <Form.Item
              name="description"
              label={t("apps.listing.description")}
              rules={[
                { max: 1000 },
                {
                  required: !!listed,
                  whitespace: true,
                  message: t("apps.listing.descriptionRule"),
                },
              ]}
            >
              <Input.TextArea rows={3} maxLength={1000} showCount />
            </Form.Item>
            <Form.Item
              name="category"
              label={t("apps.catalog.category")}
              rules={[
                { required: !!listed, message: t("apps.listing.categoryRule") },
              ]}
            >
              <Select
                allowClear
                options={catalogCategories.map((c) => ({
                  value: c,
                  label: t(`apps.catalog.categories.${c}`),
                }))}
              />
            </Form.Item>
            <Form.Item
              name="homepageUrl"
              label={t("apps.catalog.homepage")}
              rules={[
                https,
                { required: !!listed, message: t("apps.listing.urlRequired") },
              ]}
            >
              <Input inputMode="url" maxLength={2000} />
            </Form.Item>
            <Form.Item
              name="privacyUrl"
              label={t("apps.catalog.privacy")}
              rules={[https]}
            >
              <Input inputMode="url" maxLength={2000} />
            </Form.Item>
            <Form.Item
              name="termsUrl"
              label={t("apps.catalog.terms")}
              rules={[https]}
            >
              <Input inputMode="url" maxLength={2000} />
            </Form.Item>
            {canEdit && (
              <Button
                type="primary"
                loading={save.isPending}
                onClick={() => void submit()}
              >
                {t("apps.listing.save")}
              </Button>
            )}
          </Form>
        </>
      ) : (
        <Loaded query={listing}>{listing.isPending && <Spin />}</Loaded>
      )}
    </Card>
  );
}
