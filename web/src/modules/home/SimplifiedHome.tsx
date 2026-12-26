import { useState } from "react";
import { Button, List, Segmented, Space, Table, Tag, Typography } from "antd";
import { PlusOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useWhen } from "../../app/when";
import { Link, useNavigate } from "react-router-dom";
import { can, type Me } from "../../api/me";
import { useUsers, type UserRow } from "../../api/users";
import { useGroups, type Group } from "../../api/groups";
import {
  useBilling,
  useSetupGuide,
  type Subscription,
} from "../../api/billing";
import { usePosts } from "../../api/service";
import { useAdminCenters } from "../../api/insights";
import { LearnTab } from "./LearnTab";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";

type View = "users" | "teams" | "products" | "changes" | "learn" | "setup";

const stepColor: Record<string, string> = {
  Done: "success",
  Todo: "warning",
  Blocked: "error",
};

/**
 * The simplified view of home (admin center "simplified view", A-008): the everyday lists in tabs — people, groups, products,
 * upcoming changes and setup — each with its own first step. Tabs follow the admin's permissions.
 */
export function SimplifiedHome({ me }: { me: Me }) {
  const { t } = useTranslation();
  const views = (
    [
      ["users", "UsersRead"],
      ["teams", "GroupsRead"],
      ["products", "BillingRead"],
      ["changes", "MessagesRead"],
      ["learn", "AdminCenter"],
      ["setup", "DomainsRead"],
    ] as const
  ).filter(([, p]) => can(me, p));
  const [view, setView] = useState<View>(views[0]?.[0]);
  if (!view) return null;

  return (
    <section aria-label={t("home.simple.label")} className="ba-gap">
      <Typography.Title level={2} className="ba-h3">
        {t("home.organization")}
      </Typography.Title>
      {/* The same tabs as the lists; they scroll on a phone, where antd's tab overflow button breaks the tablist role. */}
      <Segmented
        className="ba-pivot"
        aria-label={t("home.simple.label")}
        value={view}
        onChange={(v) => setView(v)}
        options={views.map(([k]) => ({
          value: k,
          label: t(`home.simple.${k}`),
        }))}
      />
      <div className="ba-gap">
        {view === "users" && <UsersTab me={me} />}
        {view === "teams" && <TeamsTab me={me} />}
        {view === "products" && <ProductsTab />}
        {view === "changes" && <ChangesTab />}
        {view === "learn" && <LearnTab me={me} />}
        {view === "setup" && <SetupTab />}
      </div>
    </section>
  );
}

function UsersTab({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const q = useUsers({
    view: "active",
    search: "",
    orderBy: "displayName",
    top: 10,
    cursor: null,
  });
  const d = q.data;
  return (
    <Space orientation="vertical" className="ba-full">
      <Space wrap className="ba-commands">
        {can(me, "UsersWrite") && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => navigate("/users?add=1")}>
            {t("home.quick.addUser")}
          </Button>
        )}
        <Link to="/users">
          {typeof d?.count === "number"
            ? t("home.simple.allUsers", { count: d.count })
            : t("home.simple.allUsersPlain")}
        </Link>
      </Space>
      {d && !d.users.ok && (
        <SourceState
          result={d.users}
          systemName={t("systems.ID")}
          onRetry={() => void q.refetch()}
        />
      )}
      <Loaded query={q}>
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("home.simple.users")}
      >
        <Table<UserRow>
          rowKey="id"
          size="small"
          pagination={false}
          loading={q.isPending}
          dataSource={d?.users.value ?? []}
          columns={[
            {
              title: t("users.col.displayName"),
              key: "name",
              render: (_, u) => (
                <Link to={`/users/${encodeURIComponent(u.id)}`}>
                  {u.displayName}
                </Link>
              ),
            },
            {
              title: t("users.col.userPrincipalName"),
              dataIndex: "userPrincipalName",
            },
          ]}
        />
      </div>
      </Loaded>
    </Space>
  );
}

function TeamsTab({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const q = useGroups("", "", null);
  const d = q.data;
  // docs/11 M-005: chat spaces are made in BlueChat's own admin page; link there when BlueChat publishes one.
  const centers = useAdminCenters(can(me, "AdminCenter"));
  const chat = centers.data?.find((c) => c.system === "CHAT")?.links[0];
  return (
    <Space orientation="vertical" className="ba-full">
      <Space wrap className="ba-commands">
        {can(me, "GroupsWrite") && (
          <Button type="primary" icon={<PlusOutlined />} onClick={() => navigate("/groups?add=1")}>
            {t("home.quick.addGroup")}
          </Button>
        )}
        <Link to="/groups">{t("home.simple.allGroups")}</Link>
        {chat && (
          <a href={chat.url} target="_blank" rel="noreferrer">
            {t("home.simple.createSpace")}
          </a>
        )}
      </Space>
      {d && !d.groups.ok && (
        <SourceState
          result={d.groups}
          systemName={t("systems.ID")}
          onRetry={() => void q.refetch()}
        />
      )}
      <Loaded query={q}>
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("home.simple.teams")}
      >
        <Table<Group>
          rowKey="id"
          size="small"
          pagination={false}
          loading={q.isPending}
          dataSource={(d?.groups.value ?? []).slice(0, 10)}
          columns={[
            {
              title: t("home.simple.groupName"),
              key: "name",
              render: (_, g) => g.displayName,
            },
            { title: t("home.simple.groupMail"), dataIndex: "mail" },
          ]}
        />
      </div>
      </Loaded>
    </Space>
  );
}

function ProductsTab() {
  const { t } = useTranslation();
  const q = useBilling();
  const subs = q.data?.subscriptions;
  return (
    <Space orientation="vertical" className="ba-full">
      <Link to="/billing">{t("home.simple.allProducts")}</Link>
      {subs && !subs.ok && (
        <SourceState
          result={subs}
          systemName={t("systems.ID")}
          onRetry={() => void q.refetch()}
        />
      )}
      <Loaded query={q}>
      <div
        className="ba-table-scroll"
        tabIndex={0}
        role="region"
        aria-label={t("home.simple.products")}
      >
        <Table<Subscription>
          rowKey="sku"
          size="small"
          pagination={false}
          loading={q.isPending}
          dataSource={subs?.value ?? []}
          columns={[
            {
              title: t("home.simple.license"),
              dataIndex: "sku",
              render: (s: string) => s,
            },
            {
              title: t("home.simple.seats"),
              key: "seats",
              render: (_, s) =>
                t("home.simple.seatsUsed", { used: s.used, seats: s.seats }),
            },
            {
              title: t("home.simple.status"),
              key: "status",
              render: (_, s) =>
                s.expiresSoon ? (
                  <Tag color="warning">{t("home.simple.expiresSoon")}</Tag>
                ) : s.isTrial ? (
                  <Tag>{t("home.simple.trial")}</Tag>
                ) : null,
            },
          ]}
        />
      </div>
      </Loaded>
    </Space>
  );
}

function ChangesTab() {
  const { t } = useTranslation();
  const { day } = useWhen();
  const q = usePosts({
    view: "inbox",
    service: "",
    category: "PlanForChange",
    tag: "",
    q: "",
    skip: 0,
  });
  return (
    <Space orientation="vertical" className="ba-full">
      <Link to="/messages">{t("notifications.allPosts")}</Link>
      <Loaded query={q}>
      <List
        size="small"
        bordered
        loading={q.isPending}
        locale={{ emptyText: t("home.simple.noChanges") }}
        dataSource={(q.data?.items ?? []).slice(0, 10)}
        renderItem={(p) => (
          <List.Item>
            <Space orientation="vertical" size={0}>
              <Link to={`/messages/${encodeURIComponent(p.id)}`}>
                {p.title}
              </Link>
              {p.actBy && (
                <Typography.Text type="secondary">
                  {t("home.simple.actBy", {
                    date: day(p.actBy),
                  })}
                </Typography.Text>
              )}
            </Space>
          </List.Item>
        )}
      />
      </Loaded>
    </Space>
  );
}

function SetupTab() {
  const { t } = useTranslation();
  const q = useSetupGuide();
  return (
    <Space orientation="vertical" className="ba-full">
      {q.data && (
        <Typography.Text>
          {t("home.simple.setupDone", {
            done: q.data.done,
            total: q.data.total,
          })}
        </Typography.Text>
      )}
      <Loaded query={q}>
      <List
        size="small"
        bordered
        loading={q.isPending}
        dataSource={q.data?.steps ?? []}
        renderItem={(s) => (
          <List.Item
            extra={
              <Tag color={stepColor[s.state] ?? "warning"}>
                {t(`setup.state.${s.state}`, { defaultValue: s.state })}
              </Tag>
            }
          >
            {s.url && s.url.startsWith("/") ? (
              <Link to={s.url}>{t(`setup.step.${s.key}.title`)}</Link>
            ) : (
              t(`setup.step.${s.key}.title`)
            )}
          </List.Item>
        )}
      />
      </Loaded>
      <Link to="/setup">{t("home.simple.openSetup")}</Link>
    </Space>
  );
}
