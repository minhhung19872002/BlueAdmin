import { useState } from "react";
import { Alert, App, Button, Checkbox, Modal, Table, Typography } from "antd";
import { useMutation } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import { ApiError, http, signInUrl } from "../../api/client";
import { errorText } from "../../components/Gated";
import { reasonText } from "../../lib/reasonText";

interface ResetItem {
  id: string;
  displayName: string | null;
  password: string | null;
  code: string | null;
}

/**
 * Reset the passwords of the selected people (A-008). BlueID makes each password; they are shown here once and kept nowhere,
 * as for one person (ResetPasswordDialog).
 */
export function BulkResetPasswordDialog({
  userIds,
  names,
  mustChange: keptMustChange = true,
  onLeave,
  onClose,
}: {
  userIds: string[];
  /** Listed when the admin comes back from a fresh sign-in and no longer sees who was picked. */
  names?: string[];
  mustChange?: boolean;
  /** Called just before going to sign in again. */
  onLeave?: (mustChange: boolean) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [mustChange, setMustChange] = useState(keptMustChange);
  const [items, setItems] = useState<ResetItem[] | null>(null);
  const reset = useMutation({
    mutationFn: () =>
      http.post<ResetItem[]>("/api/users/reset-passwords", {
        userIds,
        mustChange,
      }),
  });

  const run = async () => {
    try {
      setItems(await reset.mutateAsync());
    } catch (e) {
      if (e instanceof ApiError && e.code === "reauth_required") {
        onLeave?.(mustChange);
        window.location.assign(signInUrl(undefined, true));
      } else void message.error(errorText(t, e));
    }
  };

  if (items) {
    const all = items
      .filter((i) => i.password)
      .map((i) => `${i.displayName ?? i.id}\t${i.password}`)
      .join("\n");
    return (
      <Modal
        open
        width={640}
        title={t("users.bulkPw.title", { count: userIds.length })}
        onOk={onClose}
        onCancel={onClose}
        okText={t("users.resetPw.close")}
        footer={(_, { OkBtn }) => (
          <>
            <Button onClick={() => window.print()}>
              {t("users.wizard.print")}
            </Button>
            <OkBtn />
          </>
        )}
        // Shown only now: a click beside the window must not lose them.
        mask={{ closable: false }}
        destroyOnHidden
      >
        <div className="ba-print-area">
        <Alert
          type="warning"
          showIcon
          title={t("users.resetPw.once")}
          className="ba-gap"
        />
        {all && (
          <Typography.Paragraph
            className="ba-no-print"
            copyable={{
              text: all,
              tooltips: [t("users.bulkPw.copyAll"), t("users.bulkPw.copied")],
            }}
          >
            {t("users.bulkPw.copyAll")}
          </Typography.Paragraph>
        )}
        <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
        <Table<ResetItem>
          rowKey="id"
          size="small"
          pagination={false}
          dataSource={items}
          columns={[
            {
              title: t("users.col.displayName"),
              render: (_, i) => i.displayName ?? i.id,
            },
            {
              title: t("users.resetPw.password"),
              render: (_, i) =>
                i.password ? (
                  <Typography.Text code copyable={{ text: i.password }}>
                    {i.password}
                  </Typography.Text>
                ) : (
                  <Typography.Text type="danger">
                    {reasonText(t, i.code ?? "source_unavailable")}
                  </Typography.Text>
                ),
            },
          ]}
        />
        </div>
        </div>
      </Modal>
    );
  }
  return (
    <Modal
      open
      title={t("users.bulkPw.title", { count: userIds.length })}
      okText={t("users.resetPassword")}
      cancelText={t("home.cancel")}
      onOk={() => void run()}
      onCancel={onClose}
      confirmLoading={reset.isPending}
      destroyOnHidden
    >
      <Typography.Paragraph>
        {t("users.bulkPw.help", { count: userIds.length })}
      </Typography.Paragraph>
      {names && <Typography.Paragraph strong>{names.join(", ")}</Typography.Paragraph>}
      <Checkbox
        checked={mustChange}
        onChange={(e) => setMustChange(e.target.checked)}
      >
        {t("users.resetPw.mustChange")}
      </Checkbox>
      <Typography.Paragraph type="secondary" className="ba-gap">
        {t("users.resetPw.noMail")}
      </Typography.Paragraph>
    </Modal>
  );
}
