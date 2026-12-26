import { useState } from "react";
import { App, Button, Form, Input, Modal, Select, Table, Tag } from "antd";
import { ExclamationCircleOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type { Me } from "../../api/me";
import {
  useSupportActions,
  useSupportList,
  type SupportRequest,
} from "../../api/service";
import { errorText } from "../../components/Gated";
import { ListCut } from "../../components/ListCut";
import { Loaded } from "../../components/Loaded";
import { formatDateTime } from "../../lib/format";
import { supportStatusColor } from "../support/SupportThread";

const services = ["ID", "MAIL", "CHAT", "DRIVE", "OFFICE", "SITE", "ADMIN"];

/** "Report an issue" (A-072): a service problem the admin sees, sent to the platform operator's desk as a support request. */
export function ReportIssueButton({ me }: { me: Me }) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const navigate = useNavigate();
  const actions = useSupportActions(false);
  const [open, setOpen] = useState(false);
  const [form] = Form.useForm<{
    service: string;
    title: string;
    description: string;
  }>();
  const submit = async () => {
    const v = await form.validateFields().catch(() => null);
    if (!v) return;
    actions.create
      .mutateAsync({
        ...v,
        severity: "B",
        kind: "ServiceIssue",
        contact: {
          name: me.displayName ?? me.userPrincipalName ?? "",
          email: me.email ?? me.userPrincipalName ?? "",
        },
      })
      .then(
        (r) => {
          void message.success(t("health.report.sent", { number: r.number }));
          setOpen(false);
          form.resetFields();
          navigate(`/support/${r.id}`);
        },
        (e: unknown) => void message.error(errorText(t, e)),
      );
  };
  return (
    <>
      <Button icon={<ExclamationCircleOutlined />} onClick={() => setOpen(true)}>{t("health.report.button")}</Button>
      <Modal
        open={open}
        title={t("health.report.button")}
        onCancel={() => setOpen(false)}
        onOk={() => void submit()}
        okText={t("health.report.send")}
        confirmLoading={actions.create.isPending}
      >
        <Form form={form} layout="vertical">
          <Form.Item
            name="service"
            label={t("health.col.service")}
            rules={[
              { required: true, message: t("health.report.serviceRule") },
            ]}
          >
            <Select
              aria-label={t("health.col.service")}
              showSearch={{ optionFilterProp: "label" }}
              options={services.map((s) => ({
                value: s,
                label: t(`systems.${s}`),
              }))}
            />
          </Form.Item>
          <Form.Item
            name="title"
            label={t("health.report.title")}
            rules={[
              {
                required: true,
                whitespace: true,
                max: 200,
                message: t("health.report.titleRule"),
              },
            ]}
          >
            <Input />
          </Form.Item>
          <Form.Item
            name="description"
            label={t("health.report.description")}
            extra={t("health.report.descriptionHelp")}
            rules={[
              {
                required: true,
                whitespace: true,
                max: 10000,
                message: t("health.report.descriptionRule"),
              },
            ]}
          >
            <Input.TextArea rows={5} />
          </Form.Item>
        </Form>
      </Modal>
    </>
  );
}

/** The organization's reported issues, newest first; a row opens its thread with the operator. */
export function ReportedIssues({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const list = useSupportList(false, { status: "all", kind: "ServiceIssue" });
  return (
    <Loaded query={list}>
    <ListCut show={list.data?.more} text={t("health.report.cut", { count: list.data?.items.length })} />
    <div
      className="ba-table-scroll"
      tabIndex={0}
      role="region"
      aria-label={t("health.report.tab")}
    >
      <Table<SupportRequest>
        rowKey="id"
        size="small"
        loading={list.isFetching}
        pagination={false}
        dataSource={list.data?.items ?? []}
        locale={{ emptyText: t("health.report.none") }}
        columns={[
          {
            title: t("health.report.title"),
            key: "title",
            render: (_, r) => (
              <Button
                type="link"
                className="ba-link-cell"
                onClick={() => navigate(`/support/${r.id}`)}
              >
                {r.title}
              </Button>
            ),
          },
          {
            title: t("health.col.service"),
            key: "service",
            render: (_, r) => t(`systems.${r.service}`),
          },
          {
            title: t("health.col.status"),
            key: "status",
            render: (_, r) => (
              <Tag color={supportStatusColor[r.status]}>
                {t(`support.status.${r.status}`)}
              </Tag>
            ),
          },
          {
            title: t("health.report.reported"),
            key: "at",
            render: (_, r) =>
              formatDateTime(r.createdAt, me.locale, me.timeZone),
          },
        ]}
      />
    </div>
    </Loaded>
  );
}
