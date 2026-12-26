import { useEffect, useState } from "react";
import {
  Button,
  Drawer,
  Input,
  List,
  Segmented,
  Space,
  Typography,
} from "antd";
import { QuestionCircleOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";
import { useNavigate } from "react-router-dom";
import { can, type Me } from "../api/me";
import { useSuggestions } from "../api/service";
import { useDiscardGuard } from "../lib/useDiscardGuard";
import { Loaded } from "./Loaded";
import { NewRequestForm } from "../modules/support/NewRequestForm";

/**
 * Help & support on every page (admin center, A-006): find articles from the message center while typing, or send a support
 * request without leaving the page. The same suggestions and form as the Support page. `asked` counts how often the foot of the
 * page asked for it: each time it opens.
 */
export function HelpPanel({ me, asked: askedTimes = 0 }: { me: Me; asked?: number }) {
  const { t } = useTranslation();
  const navigate = useNavigate();
  const [open, setOpen] = useState(false);
  useEffect(() => {
    if (askedTimes > 0) setOpen(true);
  }, [askedTimes]);
  // The search is part of support requests on the server (SupportRead): without it only what the admin may do is offered.
  const canFind = can(me, "SupportRead");
  const [picked, setView] = useState<"find" | "request">("find");
  const view = canFind ? picked : "request";
  // Once opened the form stays while the admin looks for an article: what was typed is not lost.
  const [asked, setAsked] = useState(false);
  const [q, setQ] = useState("");
  const show = (v: "find" | "request") => {
    setView(v);
    if (v === "request") setAsked(true);
  };
  const guard = useDiscardGuard(() => {
    setOpen(false);
    setAsked(false);
    setQ("");
    setView("find");
  });
  const found = useSuggestions(q);
  const canRequest = can(me, "SupportWrite");
  if (!canFind && !canRequest) return null;

  return (
    <>
      <Button
        type="text"
        className="ba-header-text"
        icon={<QuestionCircleOutlined />}
        onClick={() => setOpen(true)}
        aria-label={t("help.open")}
      />
      <Drawer
        open={open}
        onClose={guard.close}
        title={t("help.open")}
        size={520}
        destroyOnHidden
      >
        <Space orientation="vertical" className="ba-full" size="middle">
          {canFind && canRequest && (
            <Segmented
              value={view}
              onChange={(v) => show(v as "find" | "request")}
              options={[
                { value: "find", label: t("help.find") },
                { value: "request", label: t("help.request") },
              ]}
            />
          )}
          {view === "find" && (
            <>
              <Input.Search
                allowClear
                aria-label={t("help.search")}
                placeholder={t("help.search")}
                maxLength={200}
                value={q}
                onSearch={(v) => setQ(v.trim())}
                onChange={(e) => setQ(e.target.value)}
              />
              {q.trim().length < 3 ? (
                <Typography.Text type="secondary">
                  {t("help.typeToSearch")}
                </Typography.Text>
              ) : (
                <Loaded query={found}>
                <List
                  size="small"
                  loading={found.isFetching}
                  locale={{ emptyText: t("help.none") }}
                  dataSource={found.data ?? []}
                  renderItem={(p) => (
                    <List.Item>
                      <Typography.Link
                        href={`/messages/${p.id}`}
                        target="_blank"
                        rel="noopener noreferrer"
                      >
                        {p.title}
                      </Typography.Link>
                    </List.Item>
                  )}
                />
                </Loaded>
              )}
              {canRequest && (
                <Typography.Text>
                  {t("help.stillNeed")}{" "}
                  <Button
                    type="link"
                    className="ba-inline-link"
                    onClick={() => show("request")}
                  >
                    {t("help.request")}
                  </Button>
                </Typography.Text>
              )}
            </>
          )}
          {(asked || !canFind) && canRequest && (
            // The key: Space numbers its children, and the other view has more of them.
            <div key="request" hidden={view !== "request"}>
              <NewRequestForm
                me={me}
                onChanged={guard.changed}
                onCreated={(r) => {
                  guard.done();
                  navigate(`/support/${r.id}`);
                }}
              />
            </div>
          )}
        </Space>
      </Drawer>
    </>
  );
}
