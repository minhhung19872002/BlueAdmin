import { useEffect, useRef, useState } from "react";
import { Button, Modal, Typography } from "antd";
import { useTranslation } from "react-i18next";
import { http } from "../api/client";

const WARN_SECONDS = 60;
const EVENTS = ["pointerdown", "keydown", "wheel", "touchstart"] as const;

/**
 * Idle session timeout (A-063): after the organization's limit without keyboard or pointer activity, the admin is signed out.
 * Background refreshes keep the server session alive while a tab is open, so the browser enforces the limit here; a minute before,
 * a dialog offers to stay signed in.
 */
export function IdleGuard({
  minutes,
  onSignOut,
}: {
  minutes: number | null | undefined;
  onSignOut: () => Promise<void>;
}) {
  const { t } = useTranslation();
  const last = useRef(Date.now());
  const [left, setLeft] = useState<number | null>(null);

  useEffect(() => {
    if (!minutes) return;
    const limit = minutes * 60_000;
    const touch = () => {
      if (left === null) last.current = Date.now();
    };
    EVENTS.forEach((e) => window.addEventListener(e, touch, { passive: true }));
    const timer = window.setInterval(() => {
      const remaining = Math.ceil((last.current + limit - Date.now()) / 1000);
      if (remaining <= 0) {
        window.clearInterval(timer);
        void onSignOut();
      } else if (remaining <= WARN_SECONDS) {
        setLeft(remaining);
      }
    }, 1000);
    return () => {
      EVENTS.forEach((e) => window.removeEventListener(e, touch));
      window.clearInterval(timer);
    };
  }, [minutes, onSignOut, left]);

  const stay = () => {
    last.current = Date.now();
    setLeft(null);
    // Tell the server too: the session's idle clock is the one that counts.
    void http.get("/api/me").catch(() => undefined);
  };

  return (
    <Modal
      open={left !== null}
      title={t("idle.title")}
      closable={false}
      maskClosable={false}
      footer={[
        <Button key="out" onClick={() => void onSignOut()}>
          {t("top.signOut")}
        </Button>,
        <Button key="stay" type="primary" onClick={stay}>
          {t("idle.stay")}
        </Button>,
      ]}
    >
      <Typography.Paragraph role="timer" aria-live="polite">
        {t("idle.body", { count: left ?? 0 })}
      </Typography.Paragraph>
    </Modal>
  );
}
