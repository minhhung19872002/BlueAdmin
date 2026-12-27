import { useState } from "react";
import { App, Button, Input, Space, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useDeletedSites, type Site } from "../../api/sites";
import { useWhen } from "../../app/when";
import { errorText } from "../../components/Gated";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { formatBytes } from "../../lib/format";
import { siteOwnerName } from "../../lib/siteOwner";

/** Deleted sites (SharePoint admin center › Deleted sites): what BlueDrive still keeps, and restore (docs/05, 12.1). */
export function DeletedSites() {
  const { t, i18n } = useTranslation();
  const { message, modal } = App.useApp();
  const { moment } = useWhen();
  const [search, setSearch] = useState("");
  const [cursors, setCursors] = useState<(string | null)[]>([null]);
  const s = useDeletedSites(search, cursors[cursors.length - 1]);
  const data = s.list.data;
  const rows = data?.sites.value ?? [];

  const restore = (x: Site) =>
    modal.confirm({
      title: t("sites.restoreTitle", { name: x.site.name }),
      content: t("sites.restoreBody"),
      okText: t("sites.restore"),
      cancelText: t("home.cancel"),
      onOk: () =>
        s.restore
          .mutateAsync(x.site.id)
          .then(() => {
            void message.success(t("sites.restored", { name: x.site.name }));
            // The last row of a later page: that page is gone.
            if (rows.length === 1)
              setCursors((c) => (c.length > 1 ? c.slice(0, -1) : c));
          })
          .catch((e: unknown) => void message.error(errorText(t, e))),
    });

  const purge = (x: Site) =>
    modal.confirm({
      title: t("sites.purgeTitle", { name: x.site.name }),
      content: t("sites.purgeBody"),
      okText: t("sites.purge"),
      okButtonProps: { danger: true },
      cancelText: t("home.cancel"),
      onOk: () =>
        s.purge
          .mutateAsync(x.site.id)
          .then(() => {
            void message.success(t("sites.purged", { name: x.site.name }));
            if (rows.length === 1)
              setCursors((c) => (c.length > 1 ? c.slice(0, -1) : c));
          })
          .catch((e: unknown) => void message.error(errorText(t, e))),
    });
  // An older BlueDrive says neither who deleted a site nor until when it is kept, and cannot delete it for good.
  const more = rows.some((x) => x.deletedBy || x.site.restoreUntil);

  if (data && !data.sites.ok)
    return (
      <>
        <Typography.Paragraph>{t("sites.deletedHelp")}</Typography.Paragraph>
        <SourceState
          result={data.sites}
          systemName={t("systems.DRIVE")}
          onRetry={() => void s.list.refetch()}
        />
      </>
    );

  return (
    <>
      <Typography.Paragraph>{t("sites.deletedHelp")}</Typography.Paragraph>
      <div className="ba-command-row">
        <Input.Search
          className="ba-search-inline"
          allowClear
          aria-label={t("sites.searchDeleted")}
          placeholder={t("sites.searchDeleted")}
          maxLength={200}
          onSearch={(v) => {
            setSearch(v.trim());
            setCursors([null]);
          }}
        />
      </div>
      <Loaded query={s.list}>
        <div
          className="ba-table-scroll"
          tabIndex={0}
          role="region"
          aria-label={t("sites.tab.deleted")}
        >
          <Table<Site>
            rowKey={(x) => x.site.id}
            loading={s.list.isFetching}
            dataSource={rows}
            locale={{
              emptyText: search
                ? t("sites.noDeletedMatch")
                : t("sites.emptyDeleted"),
            }}
            pagination={false}
            columns={[
              {
                title: t("sites.col.name"),
                key: "name",
                render: (_, x) => x.site.name,
              },
              {
                // Not a link: the address opens nothing until the site is back.
                title: t("sites.col.url"),
                key: "url",
                render: (_, x) => x.site.url,
              },
              {
                title: t("sites.col.owner"),
                key: "owner",
                render: (_, x) =>
                  x.owners[0] ? siteOwnerName(x.owners[0]) : "",
              },
              {
                title: t("sites.col.storage"),
                key: "storage",
                render: (_, x) =>
                  formatBytes(x.site.storageUsedBytes, i18n.language),
              },
              {
                title: t("sites.col.deleted"),
                key: "deleted",
                render: (_, x) => moment(x.site.deletedAt),
              },
              ...(more
                ? [
                    {
                      title: t("sites.col.deletedBy"),
                      key: "deletedBy",
                      render: (_: unknown, x: Site) =>
                        x.deletedBy ? siteOwnerName(x.deletedBy) : "",
                    },
                    {
                      title: t("sites.col.restoreUntil"),
                      key: "restoreUntil",
                      render: (_: unknown, x: Site) =>
                        x.site.restoreUntil
                          ? moment(x.site.restoreUntil)
                          : t("sites.onHold"),
                    },
                  ]
                : []),
              ...(data?.canEdit
                ? [
                    {
                      key: "actions",
                      render: (_: unknown, x: Site) => (
                        <Space>
                          <Button
                            onClick={() => restore(x)}
                            aria-label={t("sites.restoreName", {
                              name: x.site.name,
                            })}
                          >
                            {t("sites.restore")}
                          </Button>
                          {x.site.restoreUntil && (
                            <Button
                              danger
                              onClick={() => purge(x)}
                              aria-label={t("sites.purgeName", {
                                name: x.site.name,
                              })}
                            >
                              {t("sites.purge")}
                            </Button>
                          )}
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
    </>
  );
}
