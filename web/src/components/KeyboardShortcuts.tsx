import { useEffect, useRef, useState } from "react";
import { Modal, Table, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import type { Me, NavItem } from "../api/me";

/** "g" then a letter goes to a page; only pages in the admin's navigation (their roles) are offered. */
const GO: { key: string; path: string }[] = [
  { key: "h", path: "/" },
  { key: "u", path: "/users" },
  { key: "g", path: "/groups" },
  { key: "l", path: "/billing/licenses" },
  { key: "s", path: "/settings/security" },
  { key: "r", path: "/reports" },
  { key: "a", path: "/reports/audit" },
];

const typing = (target: EventTarget | null) =>
  target instanceof HTMLElement &&
  (target.isContentEditable ||
    ["INPUT", "TEXTAREA", "SELECT"].includes(target.tagName) ||
    target.getAttribute("role") === "combobox");

const paths = (items: NavItem[]): string[] =>
  items.flatMap((n) => [n.path, ...paths(n.children)]);

/**
 * Keyboard shortcuts of the admin center (A-068): "?" lists them, "/" goes to the search box, "g" then a letter opens a page.
 * Ignored while typing in a field.
 */
export function KeyboardShortcuts({
  me,
  open,
  onOpenChange,
}: {
  me: Me;
  open: boolean;
  onOpenChange: (open: boolean) => void;
}) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const pending = useRef<number | null>(null);
  const [allowed] = useState(() => new Set(paths(me.navigation)));
  const go = GO.filter((g) => allowed.has(g.path));

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.ctrlKey || e.metaKey || e.altKey || typing(e.target)) return;
      if (pending.current !== null) {
        window.clearTimeout(pending.current);
        pending.current = null;
        const target = go.find((g) => g.key === e.key.toLowerCase());
        if (target) {
          e.preventDefault();
          navigate(target.path);
        }
        return;
      }
      if (e.key === "?") {
        e.preventDefault();
        onOpenChange(true);
      } else if (e.key === "/") {
        const search = document.querySelector<HTMLInputElement>(
          "input[data-ba-search], [data-ba-search] input",
        );
        if (search) {
          e.preventDefault();
          search.focus();
        }
      } else if (e.key === "g") {
        pending.current = window.setTimeout(
          () => (pending.current = null),
          1500,
        );
      }
    };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [go, navigate, onOpenChange]);

  const rows = [
    { key: "?", keys: "?", action: t("shortcuts.list") },
    { key: "/", keys: "/", action: t("shortcuts.search") },
    ...go.map((g) => ({
      key: g.key,
      keys: `g ${g.key}`,
      action: t("shortcuts.goTo", { page: t(`shortcuts.page.${g.key}`) }),
    })),
  ];
  return (
    <Modal
      open={open}
      title={t("shortcuts.title")}
      footer={null}
      onCancel={() => onOpenChange(false)}
    >
      <Typography.Paragraph>{t("shortcuts.help")}</Typography.Paragraph>
      <div className="ba-table-scroll" tabIndex={0} role="region" aria-label={t('common.table')}>
      <Table
        rowKey="key"
        size="small"
        pagination={false}
        dataSource={rows}
        columns={[
          {
            title: t("shortcuts.keys"),
            key: "keys",
            render: (_, r) => (
              <Typography.Text keyboard>{r.keys}</Typography.Text>
            ),
          },
          { title: t("shortcuts.action"), dataIndex: "action" },
        ]}
      />
      </div>
    </Modal>
  );
}
