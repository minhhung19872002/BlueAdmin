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
import { GroupPicker } from "../../components/GroupPicker";
import { MemberPages } from "../../components/MemberPages";
import { useKeptForm } from "../../components/KeptForm";
import { UserPicker, type UserOption } from "../../components/UserPicker";

const ROOT = "__root";

type KeptUnitAdmin = { unitId: string; role?: string; person?: UserOption };

/** Administrative units (admin center Roles › Administrative units, A-032): BlueID's organisational units. */
export function OrgUnitsPage({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const list = useOrgUnits();
  const m = useOrgUnitMutations();
  const [adding, setAdding] = useState(false);
  const canAssignRoles = can(me, "RolesWrite");
  // Giving a role in a unit asks for a fresh sign-in: the unit opens again with the role and person that were chosen.
  const draft = useKeptForm<KeptUnitAdmin>("unit-admin");
  const [resume, setResume] = useState(canAssignRoles ? draft.kept : undefined);
  const [openId, setOpenId] = useState<string | null>(resume?.unitId ?? null);
  const [form] = Form.useForm<{ name: string; parentId?: string }>();
  const units = list.data?.units.value ?? [];
  const canEdit = list.data?.canEdit === true;
  const fail = (e: unknown) => {
    if (e instanceof ApiError && e.code === "reauth_required")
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
        <Modal
          open
          title={t("orgUnits.add")}
          okText={t("orgUnits.add")}
          cancelText={t("home.cancel")}
          confirmLoading={m.create.isPending}
          onCancel={() => setAdding(false)}
          onOk={() => form.submit()}
          destroyOnHidden
        >
          <Form
            form={form}
            layout="vertical"
            onFinish={(v) =>
              void m.create
                .mutateAsync({ name: v.name, parentId: v.parentId ?? null })
                .then((u) => {
                  setAdding(false);
                  form.resetFields();
                  setOpenId(u.id);
                }, fail)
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

function OrgUnitDrawer({
  id,
  units,
  canAssignRoles,
  kept,
  notice,
  onLeave,
  onClose,
  fail,
}: {
  id: string;
  units: OrgUnitRow[];
  canAssignRoles: boolean;
  /** The role and person chosen before a fresh sign-in. */
  kept?: KeptUnitAdmin;
  notice: ReactNode;
  /** Called with them just before going to sign in again. */
  onLeave: (v: KeptUnitAdmin) => void;
  onClose: () => void;
  fail: (e: unknown) => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [pages, setPages] = useState<(string | null)[]>([null]);
  const d = useOrgUnit(id, pages[pages.length - 1]);
  const m = useOrgUnitMutations();
  const [people, setPeople] = useState<string[]>([]);
  const [group, setGroup] = useState<string>();
  const [role, setRole] = useState(kept?.role);
  const [person, setPerson] = useState(kept?.person);
  const failRole = (e: unknown) => {
    if (e instanceof ApiError && e.code === "reauth_required" && (role || person)) onLeave({ unitId: id, role, person });
    fail(e);
  };
  const data = d.data;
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
      onClose={onClose}
      destroyOnHidden
      loading={d.isPending}
    >
      {(role || person) && notice}
      <Loaded query={d} />
      {data && (
        <>
          {canEdit && (
            <Form
              layout="vertical"
              key={data.unit.id + data.unit.name + (data.unit.parentId ?? "")}
              initialValues={{
                name: data.unit.name,
                parentId: data.unit.parentId ?? ROOT,
              }}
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
                  .then(() => void message.success(t("orgUnits.saved")), fail);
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
          {canEdit && (
            <Space.Compact block className="ba-gap">
              <UserPicker
                multiple
                value={people}
                onChange={() => undefined}
                onChangeMany={setPeople}
                label={t("orgUnits.addPeople")}
              />
              <Button
                disabled={people.length === 0}
                loading={m.members.isPending}
                onClick={() =>
                  void m.members
                    .mutateAsync({ id, add: people })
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
                  canEdit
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
                value={group}
                onChange={setGroup}
                label={t("orgUnits.findGroup")}
                without={(data.groups.value ?? []).map((g) => g.id)}
              />
              <Button
                disabled={!group}
                loading={m.groups.isPending}
                onClick={() =>
                  void m.groups
                    .mutateAsync({ id, add: [group!] })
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
                    }, failRole)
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
                            m.removeAdmin.mutateAsync(a.assignmentId).catch(failRole)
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
                  title={a.userPrincipalName ?? a.userId}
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
