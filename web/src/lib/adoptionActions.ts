import type { AdoptionCategory } from "../api/insights";

/** Below this share of enabled members a category gets a recommended action (A-082, like the Actions tab of Adoption Score). */
export const ACTION_THRESHOLD = 60;

export interface AdoptionAction {
  category: string;
  percent: number;
  /** Enabled members without activity in the category, when the member count is known. */
  inactive: number | null;
  priority: "high" | "medium";
}

/** Measured categories under the threshold, the weakest first; under half of the threshold is high priority. */
export function adoptionActions(
  categories: AdoptionCategory[],
  members: number | null | undefined,
): AdoptionAction[] {
  return categories
    .filter(
      (c): c is AdoptionCategory & { percent: number } =>
        c.measured && c.percent !== null && c.percent < ACTION_THRESHOLD,
    )
    .sort((a, b) => a.percent - b.percent || a.key.localeCompare(b.key))
    .map((c) => ({
      category: c.key,
      percent: c.percent,
      inactive: members == null ? null : Math.max(0, members - c.activeUsers),
      priority: c.percent < ACTION_THRESHOLD / 2 ? "high" : "medium",
    }));
}
