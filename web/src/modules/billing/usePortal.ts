import { useState } from "react";
import { App } from "antd";
import { useTranslation } from "react-i18next";
import { openBillingPortal } from "../../api/billing";
import { errorText } from "../../components/Gated";

/** Sends the admin to the provider's page (D17): BlueAdmin keeps no card or account data of its own. */
export function usePortal() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  const [busy, setBusy] = useState(false);
  const open = (flow: "PAYMENT_METHODS" | "ACCOUNT") => {
    setBusy(true);
    openBillingPortal(flow)
      .then((r) => window.location.assign(r.url))
      .catch((e: unknown) => void message.error(errorText(t, e)))
      // Also after success: coming back with the browser's Back button may show this page as it was left.
      .finally(() => setBusy(false));
  };
  return { open, busy };
}
