import { describe, expect, it } from "vitest";
import type { Sku, Subscription } from "../api/billing";
import { skuStatus } from "../lib/skuStatus";

const sub = (over: Partial<Subscription> = {}): Subscription => ({
  sku: "mail.standard",
  seats: 10,
  used: 2,
  validFrom: null,
  validTo: null,
  status: "ACTIVE",
  isTrial: false,
  expiresSoon: false,
  ...over,
});
const sku = (value: Subscription | null, state = "Ok"): Sku =>
  ({
    sku: "mail.standard",
    seats: { system: "ID", state, value, ok: state === "Ok" },
  }) as unknown as Sku;

describe("SKU status filter", () => {
  it("reads what BlueID says about the subscription", () => {
    expect(skuStatus(sku(sub()))).toBe("active");
    expect(skuStatus(sku(sub({ isTrial: true })))).toBe("trial");
    expect(skuStatus(sku(null))).toBe("notBought");
  });

  it('puts an ending subscription under "expiring", trial or not', () => {
    expect(skuStatus(sku(sub({ isTrial: true, expiresSoon: true })))).toBe(
      "expiring",
    );
  });

  it('puts a suspended or expired subscription under "ended", whatever its seats', () => {
    expect(skuStatus(sku(sub({ status: "SUSPENDED" })))).toBe("ended");
    expect(skuStatus(sku(sub({ status: "EXPIRED", expiresSoon: true })))).toBe(
      "ended",
    );
  });

  it("does not guess when BlueID did not answer", () => {
    expect(skuStatus(sku(null, "Unavailable"))).toBe("unknown");
  });
});
