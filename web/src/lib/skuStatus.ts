import type { Sku } from "../api/billing";

/** What the status filter on Your products and Licenses sees for one SKU (A-040). */
export type SkuStatus =
  "active" | "trial" | "expiring" | "ended" | "notBought" | "unknown";

/** BlueID could not answer → unknown; not bought; SUSPENDED or EXPIRED → ended; about to end; trial; otherwise active. */
export function skuStatus(sku: Sku): SkuStatus {
  if (sku.seats.state !== "Ok") return "unknown";
  const s = sku.seats.value;
  if (!s) return "notBought";
  if (s.status && s.status !== "ACTIVE") return "ended";
  if (s.expiresSoon) return "expiring";
  if (s.isTrial) return "trial";
  return "active";
}
