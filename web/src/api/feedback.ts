import { useQuery } from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** Product feedback (A-103, contract 11.1): what people sent from inside the products; `user` only when they allowed contact. */
export interface FeedbackItem {
  id: string;
  submittedAt: string;
  kind: "PRAISE" | "PROBLEM" | "SUGGESTION";
  rating: number | null;
  text: string;
  area: string | null;
  areaLabel: string | null;
  platform: string | null;
  appVersion: string | null;
  contactAllowed: boolean;
  user: {
    id: string;
    displayName: string | null;
    userPrincipalName: string | null;
  } | null;
}

export interface FeedbackRow {
  service: string;
  serviceName: string;
  item: FeedbackItem;
}

export interface ProductFeedback {
  items: FeedbackRow[];
  sources: Source<number>[];
  cursors: Record<string, string>;
  from: string;
  to: string;
}

export const feedbackKinds = ["PROBLEM", "SUGGESTION", "PRAISE"] as const;

function url(
  days: number,
  kind: string | null,
  service?: string | null,
  cursor?: string,
  to?: string,
) {
  const end = to ? new Date(to) : new Date();
  const qs = new URLSearchParams({
    from: new Date(end.getTime() - days * 86_400_000).toISOString(),
    to: end.toISOString(),
  });
  if (kind) qs.set("kind", kind);
  if (service) qs.set("service", service);
  if (cursor) qs.set("cursor", cursor);
  return "/api/health/feedback?" + qs.toString();
}

/** The whole period as CSV, with the filters of the page. */
export const feedbackExportUrl = (days: number, kind: string | null, service: string | null) =>
  url(days, kind, service).replace("/feedback?", "/feedback/export?");

export function useProductFeedback(days: number, kind: string | null, service: string | null = null) {
  return useQuery({
    queryKey: ["feedback", days, kind, service],
    queryFn: ({ signal }) => http.get<ProductFeedback>(url(days, kind, service), signal),
  });
}

/** With too few answers only `responses` is told. */
export interface NpsResult {
  responses: number;
  promoters: number | null;
  passives: number | null;
  detractors: number | null;
  score: number | null;
}

/** The survey "How likely are you to recommend …?" (contract 10.5). */
export interface Nps {
  total: NpsResult;
  products: { product: string; name: string; data: Source<boolean>; result: NpsResult | null }[];
  weeks: { from: string; to: string; result: NpsResult }[];
  topics: { topic: string; name: string; result: NpsResult }[];
  minResponses: number;
}

export const useNps = (days: number, service: string | null) =>
  useQuery({
    queryKey: ["nps", days, service],
    queryFn: ({ signal }) => http.get<Nps>(`/api/health/feedback/nps?period=D${days}${service ? `&service=${service}` : ""}`, signal),
  });

/** The next page of one product, over the same period as the first answer. */
export const moreFeedback = (
  days: number,
  kind: string | null,
  service: string,
  cursor: string,
  to: string,
) => http.get<ProductFeedback>(url(days, kind, service, cursor, to));
