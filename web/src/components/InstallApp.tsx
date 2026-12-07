import { useEffect, useState } from "react";
import { Alert, Button } from "antd";
import { MobileOutlined } from "@ant-design/icons";
import { useTranslation } from "react-i18next";

/** The browser's install prompt (Chromium); not standard, so typed here. */
interface InstallPromptEvent extends Event {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: "accepted" | "dismissed" }>;
}

/** Registers the service worker in production builds (A-094). Called once at start. */
export function registerServiceWorker() {
  if (import.meta.env.PROD && "serviceWorker" in navigator) {
    window.addEventListener(
      "load",
      () =>
        void navigator.serviceWorker.register("/sw.js").catch(() => undefined),
    );
  }
}

/**
 * "Install the admin app" (A-094, like the Microsoft 365 Admin app button): shown only while the browser offers installation,
 * so it disappears once installed or where installing is not possible.
 */
export function InstallAppButton() {
  const { t } = useTranslation();
  const [prompt, setPrompt] = useState<InstallPromptEvent | null>(null);
  useEffect(() => {
    const offer = (e: Event) => {
      e.preventDefault();
      setPrompt(e as InstallPromptEvent);
    };
    const installed = () => setPrompt(null);
    window.addEventListener("beforeinstallprompt", offer);
    window.addEventListener("appinstalled", installed);
    return () => {
      window.removeEventListener("beforeinstallprompt", offer);
      window.removeEventListener("appinstalled", installed);
    };
  }, []);
  if (!prompt) return null;
  return (
    <Button
      type="text"
      className="ba-header-text"
      icon={<MobileOutlined className="ba-header-text" />}
      aria-label={t("pwa.install")}
      title={t("pwa.install")}
      onClick={() => {
        void prompt.prompt();
        void prompt.userChoice.then(() => setPrompt(null));
      }}
    />
  );
}

/** Says so when the device is offline: the shell still opens, but every figure comes from the network. */
export function OfflineNotice() {
  const { t } = useTranslation();
  const [online, setOnline] = useState(() => navigator.onLine);
  useEffect(() => {
    const on = () => setOnline(true);
    const off = () => setOnline(false);
    window.addEventListener("online", on);
    window.addEventListener("offline", off);
    return () => {
      window.removeEventListener("online", on);
      window.removeEventListener("offline", off);
    };
  }, []);
  return online ? null : (
    <Alert
      type="warning"
      showIcon
      banner
      role="status"
      title={t("pwa.offline")}
    />
  );
}
