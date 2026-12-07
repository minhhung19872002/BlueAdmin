import { useState } from "react";
import { Button, Modal, Space } from "antd";
import {
  CreditCardOutlined,
  KeyOutlined,
  TeamOutlined,
  UserAddOutlined,
} from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import { can, type Me } from "../../api/me";
import { UserPicker } from "../../components/UserPicker";
import { BulkResetPasswordDialog } from "../users/BulkResetPasswordDialog";

/** Quick actions above the home cards (admin center home, inventory A-008), each shown only to who may do it. */
export function QuickActions({ me }: { me: Me }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [picking, setPicking] = useState(false);
  const [chosen, setChosen] = useState<string[]>([]);
  const [resetting, setResetting] = useState<string[] | null>(null);

  return (
    <nav aria-label={t("home.quick.label")} className="ba-quick-actions">
      <Space wrap>
        {can(me, "UsersWrite") && (
          <Button
            icon={<UserAddOutlined />}
            onClick={() => navigate("/users?add=1")}
          >
            {t("home.quick.addUser")}
          </Button>
        )}
        {can(me, "UsersResetPassword") && (
          <Button icon={<KeyOutlined />} onClick={() => setPicking(true)}>
            {t("home.quick.resetPassword")}
          </Button>
        )}
        {can(me, "GroupsWrite") && (
          <Button
            icon={<TeamOutlined />}
            onClick={() => navigate("/groups?add=1")}
          >
            {t("home.quick.addGroup")}
          </Button>
        )}
        {can(me, "BillingRead") && (
          <Button
            icon={<CreditCardOutlined />}
            onClick={() => navigate("/billing")}
          >
            {t("home.quick.bill")}
          </Button>
        )}
      </Space>
      {picking && (
        <Modal
          open
          title={t("home.quick.resetPassword")}
          okText={t("home.quick.next")}
          okButtonProps={{
            disabled: chosen.length === 0 || chosen.length > 20,
          }}
          cancelText={t("home.cancel")}
          onCancel={() => setPicking(false)}
          onOk={() => {
            setPicking(false);
            setResetting(chosen);
          }}
          destroyOnHidden
        >
          <UserPicker
            multiple
            value={chosen}
            onChange={() => undefined}
            onChangeMany={setChosen}
            label={t("home.quick.people")}
          />
        </Modal>
      )}
      {resetting && (
        <BulkResetPasswordDialog
          userIds={resetting}
          onClose={() => {
            setResetting(null);
            setChosen([]);
          }}
        />
      )}
    </nav>
  );
}
