import { useState } from "react";
import { Button, Checkbox, List, Modal, Radio, Space, Typography } from "antd";
import { ArrowDownOutlined, ArrowUpOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import type { NavItem } from "../api/me";

const maxPins = 20;

/**
 * "Customize navigation" (admin center, A-007): choose which entries are pinned, in which order, and whether the rail shows
 * only the pinned ones or everything. Entries come from the server, already limited to what the admin may see.
 */
export function CustomizeNav(props: {
  navigation: NavItem[];
  pinned: string[];
  pinnedOnly: boolean;
  onSave: (pinned: string[], pinnedOnly: boolean) => void;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const [pins, setPins] = useState(props.pinned);
  const [pinnedOnly, setPinnedOnly] = useState(props.pinnedOnly);
  const toggle = (key: string, on: boolean) =>
    setPins(on ? [...pins, key] : pins.filter((k) => k !== key));
  const move = (i: number, by: number) => {
    const next = [...pins];
    [next[i], next[i + by]] = [next[i + by], next[i]];
    setPins(next);
  };
  const leaves = (items: NavItem[]): NavItem[] =>
    items.flatMap((i) => (i.children.length > 0 ? leaves(i.children) : [i]));

  return (
    <Modal
      open
      title={t("nav.customize")}
      okText={t("common.save")}
      cancelText={t("home.cancel")}
      onOk={() => props.onSave(pins, pinnedOnly && pins.length > 0)}
      onCancel={props.onClose}
      width={560}
    >
      <Space orientation="vertical" className="ba-full" size="middle">
        <Radio.Group
          value={pinnedOnly ? "pinned" : "all"}
          onChange={(e) => setPinnedOnly(e.target.value === "pinned")}
          options={[
            { value: "all", label: t("nav.showAll") },
            {
              value: "pinned",
              label: t("nav.showPinned"),
              disabled: pins.length === 0,
            },
          ]}
        />
        <Typography.Text type="secondary">
          {t("nav.customizeHelp", { max: maxPins })}
        </Typography.Text>
        {props.navigation.map((group) => (
          <fieldset key={group.key} className="ba-fieldset">
            <legend>{t(`nav.${group.key}`)}</legend>
            {leaves([group]).map((leaf) => (
              <div key={leaf.key}>
                <Checkbox
                  checked={pins.includes(leaf.key)}
                  disabled={!pins.includes(leaf.key) && pins.length >= maxPins}
                  onChange={(e) => toggle(leaf.key, e.target.checked)}
                >
                  {t(`nav.${leaf.key}`)}
                </Checkbox>
              </div>
            ))}
          </fieldset>
        ))}
        {pins.length > 1 && (
          <>
            <Typography.Text strong>{t("nav.pinOrder")}</Typography.Text>
            <List
              size="small"
              bordered
              dataSource={pins}
              renderItem={(key, i) => (
                <List.Item
                  actions={[
                    <Button
                      key="up"
                      size="small"
                      icon={<ArrowUpOutlined />}
                      disabled={i === 0}
                      aria-label={`${t("nav.moveUp")}: ${t(`nav.${key}`)}`}
                      onClick={() => move(i, -1)}
                    />,
                    <Button
                      key="down"
                      size="small"
                      icon={<ArrowDownOutlined />}
                      disabled={i === pins.length - 1}
                      aria-label={`${t("nav.moveDown")}: ${t(`nav.${key}`)}`}
                      onClick={() => move(i, 1)}
                    />,
                  ]}
                >
                  {t(`nav.${key}`)}
                </List.Item>
              )}
            />
          </>
        )}
      </Space>
    </Modal>
  );
}
