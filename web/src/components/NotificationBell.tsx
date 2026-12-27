import { useState } from "react";
import {
  Badge,
  Button,
  Drawer,
  Empty,
  List,
  Progress,
  Space,
  Spin,
  Tag,
  Typography,
} from "antd";
import { BellOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { Link } from "react-router-dom";
import { useMe } from "../api/me";
import { useNotifications } from "../api/service";
import { ExportLink } from "./ExportButton";
import { Loaded } from "./Loaded";
import { PushToggle, usePushState } from "./PushToggle";

const running = (s: string) => s === "Queued" || s === "Running";
const stateColor: Record<string, string> = {
  Succeeded: "success",
  PartiallySucceeded: "warning",
  Failed: "error",
  Interrupted: "error",
  Running: "processing",
  Queued: "default",
};

/**
 * Notifications (admin center top bar, A-005): unread message center posts and the admin's own background operations
 * (bulk actions, imports, offboarding) of the last week, with their progress and results.
 */
export function NotificationBell() {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const n = useNotifications();
  const me = useMe().data;
  const pushAllowed = me !== undefined && !me.isSupportSession && !me.partner;
  usePushState(pushAllowed);
  const d = n.data;
  const active = (d?.operations ?? []).filter((o) => running(o.state)).length;
  const count = (d?.unreadPosts ?? 0) + active;

  return (
    <>
      <Button
        type="text"
        className="ba-header-text"
        onClick={() => setOpen(true)}
        aria-label={t("notifications.open", { count })}
      >
        {/* The count is in the button's name; the animated digits of the badge are decoration. */}
        <span aria-hidden="true">
          <Badge count={count} size="small" overflowCount={99}>
            <BellOutlined className="ba-header-text" />
          </Badge>
        </span>
      </Button>
      <Drawer
        open={open}
        onClose={() => setOpen(false)}
        title={t("notifications.title")}
        size={440}
      >
        <PushToggle allowed={pushAllowed} />
        <Loaded query={n} />
        {n.isPending && <Spin />}
        {d && d.posts.length === 0 && d.operations.length === 0 && (
          <Empty description={t("notifications.none")} />
        )}
        {d && d.operations.length > 0 && (
          <List
            header={
              <Typography.Text strong>
                {t("notifications.operations")}
              </Typography.Text>
            }
            dataSource={d.operations}
            renderItem={(o) => (
              <List.Item
                actions={
                  running(o.state)
                    ? []
                    : [
                        <ExportLink
                          key="csv"
                          href={`/api/operations/${encodeURIComponent(o.id)}/results.csv`}
                        >
                          {t("operation.download")}
                        </ExportLink>,
                      ]
                }
              >
                <Space orientation="vertical" size={0} className="ba-full">
                  <Space wrap>
                    <Typography.Text>
                      {t(`operation.kind.${o.kind}`, { defaultValue: o.kind })}
                    </Typography.Text>
                    <Tag color={stateColor[o.state]}>
                      {t(`operation.state.${o.state}`, {
                        defaultValue: o.state,
                      })}
                    </Tag>
                  </Space>
                  {running(o.state) ? (
                    <Progress
                      percent={
                        o.total > 0 ? Math.round((o.done * 100) / o.total) : 0
                      }
                      size="small"
                      aria-label={t("operation.progress")}
                    />
                  ) : (
                    <Typography.Text type="secondary">
                      {t("operation.counts", {
                        done: o.done,
                        total: o.total,
                        failed: o.failed,
                      })}
                    </Typography.Text>
                  )}
                </Space>
              </List.Item>
            )}
          />
        )}
        {d && d.posts.length > 0 && (
          <List
            header={
              <Space>
                <Typography.Text strong>
                  {t("notifications.posts", { count: d.unreadPosts })}
                </Typography.Text>
                <Link to="/messages" onClick={() => setOpen(false)}>
                  {t("notifications.allPosts")}
                </Link>
              </Space>
            }
            dataSource={d.posts}
            renderItem={(p) => (
              <List.Item>
                <Link
                  to={`/messages/${encodeURIComponent(p.id)}`}
                  onClick={() => setOpen(false)}
                >
                  {p.title}
                </Link>
              </List.Item>
            )}
          />
        )}
      </Drawer>
    </>
  );
}
