import { useState, type ReactNode } from "react";
import {
  App,
  Button,
  Drawer,
  Form,
  Input,
  List,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { PlusOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { ApiError, signInUrl } from "../../api/client";
import { can, type Me } from "../../api/me";
import {
  useOrgUnit,
  useOrgUnitMutations,
  useOrgUnits,
  type OrgUnitRow,
} from "../../api/orgUnits";
import { Loaded } from "../../components/Loaded";
import { SourceState } from "../../components/SourceState";
import { errorText } from "../../components/Gated";
import { useDiscardGuard } from "../../lib/useDiscardGuard";
import { GroupPicker } from "../../components/GroupPicker";
import { MemberPages } from "../../components/MemberPages";
import { useKeptForm } from "../../components/KeptForm";
import { UserPicker, type UserOption } from "../../components/UserPicker";

const ROOT = "__root";

type NewUnit = { name: string; parentId?: string };
type UnitChanges = { name?: string; parentId?: string };
/** What was typed or picked and not saved yet, in an open unit or in the form of a new one. */
type KeptUnit = {
  unitId?: string;
  edited?: UnitChanges;
  people?: UserOption[];
  group?: UserOption;
  role?: string;
  person?: UserOption;
  adding?: NewUnit;
};

const isReauth = (e: unknown) =>
  e instanceof ApiError && e.code === "reauth_required";

/** Administrative units (admin center Roles › Administrative units, A-032): BlueID's organisational units. */
export function OrgUnitsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const list = useOrgUnits();
  const canAssignRoles = can(me, "RolesWrite");
  // Every change here can ask for a fresh sign-in: the unit, or the form of a new one, opens again with what was not saved yet.
  const draft = useKeptForm<KeptUnit>("unit");
  const [resume, setResume] = useState(draft.kept);
  const [adding, setAdding] = useState(resume?.adding !== undefined);
  const [openId, setOpenId] = useState<string | null>(resume?.unitId ?? null);
  const units = list.data?.units.value ?? [];
  const canEdit = list.data?.canEdit === true;
  const fail = (e: unknown) => {
    if (isReauth(e))
      window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };

  return (
    <div className="ba-page">
      <Typography.Title level={1} className="ba-h1">
        {t("nav.roles.orgUnits")}
      </Typography.Title>
      <Typography.Paragraph>{t("orgUnits.help")}</Typography.Paragraph>
      {canEdit && (
        <Space className="ba-toolbar ba-commands">
          <Button
            type="primary"
            icon={<PlusOutlined />}
            onClick={() => setAdding(true)}
          >
            {t("orgUnits.add")}
          </Button>
        </Space>
      )}
      {list.data && !list.data.units.ok && (
        <SourceState
          result={list.data.units}
          systemName={t("systems.ID")}
          onRetry={() => void list.refetch()}
        />
      )}
      <Loaded query={list}>
      {(!list.data || list.data.units.ok) && (
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table<OrgUnitRow>
        rowKey="id"
        loading={list.isPending}
        pagination={false}
        dataSource={units}
        locale={{ emptyText: t("orgUnits.empty") }}
        columns={[
          {
            title: t("orgUnits.name"),
            dataIndex: "path",
            render: (v: string, r) => (
              <Button
                type="link"
                className="ba-link-cell"
                onClick={() => setOpenId(r.id)}
              >
                {v}
              </Button>
            ),
          },
        ]}
      />
      </div>
      )}
      </Loaded>
      {adding && (
        <AddUnitModal
          units={units}
          kept={resume?.adding}
          notice={resume?.adding && draft.notice}
          onLeave={(v) => draft.keep({ adding: v })}
          onClose={() => {
            setAdding(false);
            setResume(undefined);
          }}
          onAdded={setOpenId}
          fail={fail}
        />
      )}
      {openId && (
        <OrgUnitDrawer
          id={openId}
          units={units}
          canAssignRoles={canAssignRoles}
          kept={resume}
          notice={resume && draft.notice}
          onLeave={draft.keep}
          onClose={() => {
            setOpenId(null);
            setResume(undefined);
          }}
          fail={fail}
        />
      )}
    </div>
  );
}

function AddUnitModal({
  units,
  kept,
  notice,
  onLeave,
  onClose,
  onAdded,
  fail,
}: {
  units: OrgUnitRow[];
  /** What was typed before a fresh sign-in. */
  kept?: NewUnit;
  notice: ReactNode;
  onLeave: (v: NewUnit) => void;
  onClose: () => void;
  onAdded: (id: string) => void;
  fail: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const m = useOrgUnitMutations();
  const [form] = Form.useForm<NewUnit>();
  const guard = useDiscardGuard(onClose);
  return (
    <Modal
      open
      title={t("orgUnits.add")}
      okText={t("orgUnits.add")}
      cancelText={t("home.cancel")}
      confirmLoading={m.create.isPending}
      onCancel={guard.close}
      onOk={() => form.submit()}
      destroyOnHidden
    >
      {notice}
      <Form
        form={form}
        layout="vertical"
        initialValues={kept}
        onValuesChange={guard.changed}
        onFinish={(v) =>
          void m.create
            .mutateAsync({ name: v.name, parentId: v.parentId ?? null })
            .then(
              (u) => {
                guard.done();
                onAdded(u.id);
              },
              (e: unknown) => {
                if (isReauth(e)) onLeave(v);
                fail(e);
              },
            )
        }
      >
        <Form.Item
          name="name"
          label={t("orgUnits.name")}
          rules={[
            {
              required: true,
              whitespace: true,
              message: t("users.required"),
            },
          ]}
        >
          <Input maxLength={128} />
        </Form.Item>
        <Form.Item name="parentId" label={t("orgUnits.parent")}>
          <Select
            allowClear
            placeholder={t("orgUnits.top")}
            options={units.map((u) => ({ value: u.id, label: u.path }))}
          />
        </Form.Item>
      </Form>
    </Modal>
  );
}

function OrgUnitDrawer({
  id,
  units,
  canAssignRoles,
  kept,
  notice,
  onLeave,
  onClose,
  fail: failed,
}: {
  id: string;
  units: OrgUnitRow[];
  canAssignRoles: boolean;
  /** What was not saved before a fresh sign-in. */
  kept?: KeptUnit;
  notice: ReactNode;
  /** Called with it just before going to sign in again. */
  onLeave: (v: KeptUnit) => void;
  onClose: () => void;
  fail: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [pages, setPages] = useState<(string | null)[]>([null]);
  const d = useOrgUnit(id, pages[pages.length - 1]);
  const m = useOrgUnitMutations();
  const [people, setPeople] = useState(kept?.people ?? []);
  const [group, setGroup] = useState(kept?.group);
  const [role, setRole] = useState(canAssignRoles ? kept?.role : undefined);
  const [person, setPerson] = useState(canAssignRoles ? kept?.person : undefined);
  // Only what the admin changed: the rest follows the unit as it is now.
  const [edited, setEdited] = useState<UnitChanges>(kept?.edited ?? {});
  const guard = useDiscardGuard(onClose);
  const data = d.data;
  const unsaved =
    (edited.name !== undefined && edited.name.trim() !== data?.unit.name) ||
    (edited.parentId !== undefined && edited.parentId !== (data?.unit.parentId ?? ROOT)) ||
    people.length > 0 ||
    Boolean(group || role || person);
  const fail = (e: unknown) => {
    if (isReauth(e) && unsaved) onLeave({ unitId: id, edited, people, group, role, person });
    failed(e);
  };
  const close = () => {
    if (unsaved) guard.changed();
    else guard.clean();
    guard.close();
  };
  const canEdit = data?.canEdit === true;
  // A unit cannot move under itself or one of its own units.
  const below = (u: OrgUnitRow): boolean =>
    u.id === id ||
    (u.parentId !== null &&
      below(
        units.find((x) => x.id === u.parentId) ?? {
          ...u,
          parentId: null,
          id: "",
        },
      ));
  const roleName = (code: string) =>
    t(`roles.name.${code}`, { defaultValue: code });

  return (
    <Drawer
      open
      size={640}
      title={data?.unit.path ?? t("nav.roles.orgUnits")}
      onClose={close}
      destroyOnHidden
      loading={d.isPending}
    >
      {unsaved && notice}
      <Loaded query={d} />
      {data && (
        <>
          {canEdit && (
            <Form
              layout="vertical"
              key={data.unit.id + data.unit.name + (data.unit.parentId ?? "")}
              initialValues={{
                name: edited.name ?? data.unit.name,
                parentId: edited.parentId ?? data.unit.parentId ?? ROOT,
              }}
              onValuesChange={(v: UnitChanges) => setEdited((x) => ({ ...x, ...v }))}
              onFinish={(v: { name: string; parentId: string }) => {
                const name = v.name.trim();
                const renamed = name !== data.unit.name;
                // Sent only when changed: the unit may have moved since this was read.
                const moved = v.parentId !== (data.unit.parentId ?? ROOT);
                if (!renamed && !moved) {
                  void message.info(t("error.no_changes"));
                  return;
                }
                void m.update
                  .mutateAsync({
                    id,
                    name: renamed ? name : undefined,
                    parentId: moved && v.parentId !== ROOT ? v.parentId : null,
                    moveToRoot: moved && v.parentId === ROOT,
                  })
                  .then(() => {
                    setEdited({});
                    void message.success(t("orgUnits.saved"));
                  }, fail);
              }}
            >
              <Form.Item
                name="name"
                label={t("orgUnits.name")}
                rules={[
                  {
                    required: true,
                    whitespace: true,
                    message: t("users.required"),
                  },
                ]}
              >
                <Input maxLength={128} />
              </Form.Item>
              <Form.Item name="parentId" label={t("orgUnits.parent")}>
                <Select
                  options={[
                    { value: ROOT, label: t("orgUnits.top") },
                    ...units
                      .filter((u) => !below(u))
                      .map((u) => ({ value: u.id, label: u.path })),
                  ]}
                />
              </Form.Item>
              <Space wrap className="ba-gap">
                <Button
                  type="primary"
                  htmlType="submit"
                  loading={m.update.isPending}
                >
                  {t("common.save")}
                </Button>
                <Popconfirm
                  title={t("orgUnits.deleteTitle", { name: data.unit.name })}
                  description={t("orgUnits.deleteBody")}
                  okText={t("common.delete")}
                  cancelText={t("home.cancel")}
                  okButtonProps={{ danger: true }}
                  onConfirm={() => m.remove.mutateAsync(id).then(onClose, fail)}
                >
                  <Button danger>{t("orgUnits.delete")}</Button>
                </Popconfirm>
              </Space>
            </Form>
          )}

          <Typography.Title level={2} className="ba-h3">
            {t("orgUnits.members")}
          </Typography.Title>
          {!data.members.ok && (
            <SourceState result={data.members} systemName={t("systems.ID")} onRetry={() => void d.refetch()} />
          )}
          {data.canEditMembers && (
            <Space.Compact block className="ba-gap">
              <UserPicker
                multiple
                value={people.map((p) => p.value)}
                labels={people}
                onChange={() => undefined}
                onChangeOptions={setPeople}
                label={t("orgUnits.addPeople")}
              />
              <Button
                disabled={people.length === 0}
                loading={m.members.isPending}
                onClick={() =>
                  void m.members
                    .mutateAsync({ id, add: people.map((p) => p.value) })
                    .then(() => setPeople([]), fail)
                }
              >
                {t("orgUnits.addPeopleButton")}
              </Button>
            </Space.Compact>
          )}
          {data.members.ok && (
          <List
            dataSource={data.members.value ?? []}
            locale={{ emptyText: t("orgUnits.noMembers") }}
            renderItem={(p) => (
              <List.Item
                actions={
                  data.canEditMembers
                    ? [
                        <Popconfirm
                          key="remove"
                          title={t("orgUnits.removeConfirm", { name: p.displayName })}
                          okText={t("orgUnits.remove")}
                          cancelText={t("home.cancel")}
                          okButtonProps={{ danger: true }}
                          onConfirm={() =>
                            m.members.mutateAsync({ id, remove: [p.id] }).catch(fail)
                          }
                        >
                          <Button
                            type="link"
                            danger
                            aria-label={t("orgUnits.removeName", {
                              name: p.displayName,
                            })}
                          >
                            {t("orgUnits.remove")}
                          </Button>
                        </Popconfirm>,
                      ]
                    : []
                }
              >
                <List.Item.Meta
                  title={p.displayName}
                  description={p.userPrincipalName}
                />
              </List.Item>
            )}
          />
          )}
          <MemberPages cursors={pages} next={data.membersNextCursor} busy={d.isPlaceholderData} empty={data.members.ok && (data.members.value ?? []).length === 0} onChange={setPages} />

          <Typography.Title level={2} className="ba-h3">
            {t("orgUnits.groups")}
          </Typography.Title>
          <Typography.Paragraph type="secondary">
            {t("orgUnits.groupsHelp")}
          </Typography.Paragraph>
          {!data.groups.ok && (
            <SourceState result={data.groups} systemName={t("systems.ID")} onRetry={() => void d.refetch()} />
          )}
          {data.canEditGroups && (
            <Space.Compact block className="ba-gap">
              <GroupPicker
                value={group?.value}
                name={group?.label}
                onChange={(v, name) => setGroup(v ? { value: v, label: name ?? v } : undefined)}
                label={t("orgUnits.findGroup")}
                without={(data.groups.value ?? []).map((g) => g.id)}
              />
              <Button
                disabled={!group}
                loading={m.groups.isPending}
                onClick={() =>
                  void m.groups
                    .mutateAsync({ id, add: [group!.value] })
                    .then(() => setGroup(undefined), fail)
                }
              >
                {t("orgUnits.addGroup")}
              </Button>
            </Space.Compact>
          )}
          {data.groups.ok && (
            <List
              dataSource={data.groups.value ?? []}
              locale={{ emptyText: t("orgUnits.noGroups") }}
              renderItem={(g) => (
                <List.Item
                  actions={
                    data.canEditGroups
                      ? [
                          <Popconfirm
                            key="remove"
                            title={t("orgUnits.removeConfirm", { name: g.displayName })}
                            okText={t("orgUnits.remove")}
                            cancelText={t("home.cancel")}
                            okButtonProps={{ danger: true }}
                            onConfirm={() =>
                              m.groups.mutateAsync({ id, remove: [g.id] }).catch(fail)
                            }
                          >
                            <Button
                              type="link"
                              danger
                              aria-label={t("orgUnits.removeName", {
                                name: g.displayName,
                              })}
                            >
                              {t("orgUnits.remove")}
                            </Button>
                          </Popconfirm>,
                        ]
                      : []
                  }
                >
                  <List.Item.Meta title={g.displayName} description={g.mail} />
                </List.Item>
              )}
            />
          )}
          {data.moreGroups && (
            <Typography.Text type="secondary">
              {t("orgUnits.moreGroups")}
            </Typography.Text>
          )}

          <Typography.Title level={2} className="ba-h3">
            {t("orgUnits.admins")}
          </Typography.Title>
          <Typography.Paragraph type="secondary">
            {t("orgUnits.adminsHelp")}
          </Typography.Paragraph>
          {!data.admins.ok && (
            <SourceState result={data.admins} systemName={t("systems.ID")} onRetry={() => void d.refetch()} />
          )}
          {canAssignRoles && data.scopableRoles.length > 0 && (
            <Space wrap className="ba-gap">
              <Select
                aria-label={t("orgUnits.role")}
                placeholder={t("orgUnits.role")}
                className="ba-filter-select"
                value={role}
                onChange={setRole}
                options={data.scopableRoles.map((r) => ({
                  value: r,
                  label: roleName(r),
                }))}
              />
              <UserPicker
                value={person?.value}
                labels={person && [person]}
                onChange={() => undefined}
                onChangeOptions={(o) => setPerson(o[0])}
                label={t("orgUnits.adminPerson")}
              />
              <Button
                disabled={!role || !person}
                loading={m.assignAdmin.isPending}
                onClick={() =>
                  void m.assignAdmin
                    .mutateAsync({ id, role: role!, userId: person!.value })
                    .then(() => {
                      setRole(undefined);
                      setPerson(undefined);
                    }, fail)
                }
              >
                {t("orgUnits.assign")}
              </Button>
            </Space>
          )}
          {data.admins.ok && (
          <List
            dataSource={data.admins.value ?? []}
            locale={{ emptyText: t("orgUnits.noAdmins") }}
            renderItem={(a) => (
              <List.Item
                actions={
                  canAssignRoles
                    ? [
                        <Popconfirm
                          key="remove"
                          title={t("roles.removeTitle", { role: roleName(a.role), name: a.userPrincipalName ?? a.userId })}
                          okText={t("orgUnits.remove")}
                          cancelText={t("home.cancel")}
                          okButtonProps={{ danger: true }}
                          onConfirm={() =>
                            m.removeAdmin.mutateAsync(a.assignmentId).catch(fail)
                          }
                        >
                          <Button
                            type="link"
                            danger
                            aria-label={t("orgUnits.removeName", {
                              name: a.userPrincipalName ?? a.userId,
                            })}
                          >
                            {t("orgUnits.remove")}
                          </Button>
                        </Popconfirm>,
                      ]
                    : []
                }
              >
                <List.Item.Meta
                  title={(a.userPrincipalName ?? a.userId) + (a.isGroup ? ` (${t("roles.groupHolder")})` : "")}
                  description={<Tag>{roleName(a.role)}</Tag>}
                />
              </List.Item>
            )}
          />
          )}
        </>
      )}
    </Drawer>
  );
}
