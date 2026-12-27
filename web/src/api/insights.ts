import type { TFunction } from 'i18next';
import { keepPreviousData, useQuery } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

export interface ReportColumn {
  key: string;
  type: string;
  labelKey: string | null;
  label: string | null;
  chart: boolean | null;
}

export interface ReportDefinition {
  name: string;
  titleKey?: string | null;
  title: string | null;
  description: string | null;
  kind: string;
  periods: string[];
  columns: ReportColumn[];
}

export interface ReportCatalog {
  products: { product: string; name: string; reports: Source<ReportDefinition[]>; reportsUrl: string | null }[];
  concealNames: boolean;
}

export interface ReportData {
  name: string;
  period: string | null;
  from: string | null;
  to: string | null;
  generatedAt: string | null;
  columns: ReportColumn[];
  rows: Record<string, unknown>[];
  nextCursor: string | null;
  dataLatencyHours: number | null;
}

export interface ActiveUsers {
  period: string;
  dates: string[];
  series: { product: string; name: string; values: Source<(number | null)[]> }[];
}

export interface Metric {
  labelKey?: string | null;
  key: string;
  label: string | null;
  value: number | null;
  unit: string | null;
  limit: number | null;
}

export interface Recommendation {
  id: string;
  product: string;
  productName: string;
  code: string;
  severity: string;
  title: string | null;
  description: string | null;
  count: number | null;
  path: string | null;
  url: string | null;
  dismissed: boolean;
  titleKey?: string | null;
  descriptionKey?: string | null;
}

/** A recommendation's title and description in the admin's language: the key when BlueAdmin knows it, else the source's text. */
export const recText = (t: TFunction, r: Recommendation) => {
  // BlueID's codes name what they are about after a colon ("seatsFull:mail.standard").
  const values = { count: r.count ?? 0, item: r.code.slice(r.code.indexOf(':') + 1) };
  return {
    title: r.titleKey ? t(r.titleKey, { defaultValue: r.title ?? r.code, ...values }) : (r.title ?? r.code),
    description: r.descriptionKey ? t(r.descriptionKey, { defaultValue: r.description ?? '', ...values }) : r.description,
  };
};

export interface HomeSummary {
  products: { product: string; name: string; metrics: Source<Metric[]>; adminUrl: string | null }[];
  recommendations: Recommendation[];
  blueIdRecommendations: Source<boolean>;
}

export interface SearchHit {
  kind: string;
  id: string;
  title: string;
  subtitle: string | null;
  path: string;
}

export interface SearchResult {
  query: string;
  users: Source<SearchHit[]> | null;
  groups: Source<SearchHit[]> | null;
  domains?: Source<SearchHit[]> | null;
  articles?: SearchHit[] | null;
}

const enc = encodeURIComponent;

export const useReportCatalog = () => useQuery({ queryKey: ['reports'], queryFn: ({ signal }) => http.get<ReportCatalog>('/api/reports', signal) });

export const useActiveUsers = (period: string) =>
  useQuery({ queryKey: ['active-users', period], queryFn: ({ signal }) => http.get<ActiveUsers>(`/api/reports/active-users?period=${period}`, signal), placeholderData: keepPreviousData });

export interface ActiveUserRow {
  id: string;
  displayName: string;
  userPrincipalName: string;
  licenses: string[];
  lastSignInAt: string | null;
  activity: Record<string, { days: number; lastDay: string | null } | undefined>;
}

export interface ActiveUserDetails {
  period: string;
  concealed: boolean;
  activityOff: boolean;
  people: Source<ActiveUserRow[]>;
  truncated: boolean;
  products: { product: string; name: string; data: Source<boolean>; hasLastDay: boolean; partial?: boolean }[];
}

/** Active users by person (docs/11 M-251). */
export const useActiveUserDetails = (period: string) =>
  useQuery({
    queryKey: ['active-user-details', period],
    queryFn: ({ signal }) => http.get<ActiveUserDetails>(`/api/reports/active-users/details?period=${period}`, signal),
    placeholderData: keepPreviousData,
  });

export interface GroupActivityRow {
  id: string;
  displayName: string;
  mail: string | null;
  visibility: string | null;
  lastActivity: string | null;
  /** By column; a missing one: the product has nothing open for the group. */
  values: Record<string, number | undefined>;
}

export interface GroupActivity {
  period: string;
  concealed: boolean;
  groups: Source<GroupActivityRow[]>;
  truncated: boolean;
  products: { product: string; name: string; data: Source<boolean>; columns: string[]; partial: boolean }[];
}

/** Collaboration groups and what happened in them (docs/11 M-260). */
export const useGroupActivity = (period: string) =>
  useQuery({
    queryKey: ['group-activity', period],
    queryFn: ({ signal }) => http.get<GroupActivity>(`/api/reports/group-activity?period=${period}`, signal),
    placeholderData: keepPreviousData,
  });

export const groupActivityCsvUrl = (period: string) => `/api/reports/group-activity.csv?period=${period}`;

export const activeUserDetailsCsvUrl = (period: string) => `/api/reports/active-users/details.csv?period=${period}`;

export const useReport = (product: string | undefined, name: string | undefined, period: string, cursor: string | null) =>
  useQuery({
    queryKey: ['report', product, name, period, cursor],
    queryFn: ({ signal }) =>
      http.get<{ product: string; data: ReportData; concealed: boolean }>(`/api/reports/${enc(product!)}/${enc(name!)}?period=${period}${cursor ? `&cursor=${enc(cursor)}` : ''}`, signal),
    enabled: !!product && !!name,
    // Another period keeps the rows on screen while it loads; another report must not show the previous one's rows under its title.
    placeholderData: (previous, query) => (query?.queryKey[1] === product && query?.queryKey[2] === name ? previous : undefined),
  });

export const reportCsvUrl = (product: string, name: string, period: string) => `/api/reports/${enc(product)}/${enc(name)}.csv?period=${period}`;

export const useHomeSummary = (enabled: boolean) => useQuery({ queryKey: ['home'], queryFn: ({ signal }) => http.get<HomeSummary>('/api/home', signal), enabled });

export const useAdminSearch = (q: string) =>
  useQuery({ queryKey: ['search', q], queryFn: ({ signal }) => http.get<SearchResult>(`/api/search?q=${enc(q)}`, signal), enabled: q.trim().length >= 2, staleTime: 30_000 });

export interface AuditEntry {
  id: string;
  service: string;
  occurredAt: string;
  actorType: string;
  actorId: string | null;
  actorName: string | null;
  action: string;
  actionLabel: string | null;
  targetType: string | null;
  targetId: string | null;
  targetName: string | null;
  result: string;
  ip: string | null;
  details: Record<string, string>;
}

export interface AuditSearch {
  items: AuditEntry[];
  sources: { service: string; name: string; source: Source<number> }[];
  nextCursor: string | null;
  from: string;
  to: string;
}

export interface AuditFilter {
  from: string;
  to: string;
  actor: string;
  action: string;
  services: string[];
  q: string;
}

export function auditQuery(f: AuditFilter) {
  const p = new URLSearchParams({ from: f.from, to: f.to });
  if (f.actor) p.set('actor', f.actor);
  if (f.action) p.set('action', f.action);
  if (f.services.length) p.set('services', f.services.join(','));
  if (f.q) p.set('q', f.q);
  return p.toString();
}

export const useAuditSearch = (f: AuditFilter, cursor: string | null, enabled = true) =>
  useQuery({
    queryKey: ['audit-search', f, cursor],
    enabled,
    queryFn: ({ signal }) => http.get<AuditSearch>(`/api/audit/search?${auditQuery(f)}&top=100${cursor ? `&cursor=${enc(cursor)}` : ''}`, signal),
    placeholderData: keepPreviousData,
  });

export interface AdminCenter {
  system: string;
  name: string;
  links: { key: string; label: string | null; url: string }[];
  source: Source<boolean>;
}

export const useAdminCenters = (enabled = true) =>
  useQuery({ queryKey: ['admin-centers'], queryFn: ({ signal }) => http.get<AdminCenter[]>('/api/admin-centers', signal), enabled });

/** Adoption score (A-082): people active per category over the period, from the products' adoption reports (contract 10.3). */
export interface AdoptionCategory {
  key: string;
  measured: boolean;
  activeUsers: number;
  percent: number | null;
  products: string[];
}

/** Technology experience (A-082): real-time sessions the products measured and how many were poor (contract 10.4). */
export interface AdoptionExperience {
  sessions: number;
  poorSessions: number;
  goodPercent: number | null;
  products: string[];
  sources: Source<boolean>[];
}

export interface Adoption {
  period: string;
  people: Source<number>;
  score: number | null;
  categories: AdoptionCategory[];
  sources: Source<string[]>[];
  experience: AdoptionExperience;
  /** Products with more activity than is read. */
  partial?: string[];
}

/** The organization's score per day (docs/11 M-270), oldest first; days nobody opened the score are missing. */
export const useAdoptionHistory = (period: string, after: number) =>
  useQuery({
    queryKey: ['adoption-history', period, after],
    queryFn: ({ signal }) => http.get<{ day: string; score: number; categories: Record<string, number> }[]>(`/api/reports/adoption/history?period=${period}`, signal),
    enabled: after > 0,
    placeholderData: keepPreviousData,
  });

/** People active in each product in the last 30 days. */
export const useMonthlyActiveUsers = (enabled: boolean) =>
  useQuery({ queryKey: ['monthly-active-users'], queryFn: ({ signal }) => http.get<{ product: string; name: string; users: number }[]>('/api/reports/monthly-active-users', signal), enabled, staleTime: 300_000 });

export const useAdoption = (period: string, groupId?: string) =>
  useQuery({
    queryKey: ['adoption', period, groupId ?? ''],
    queryFn: ({ signal }) => http.get<Adoption>(`/api/reports/adoption?period=${period}${groupId ? `&groupId=${encodeURIComponent(groupId)}` : ''}`, signal),
    placeholderData: keepPreviousData,
  });

export interface AdoptionGroup {
  name: string;
  people: number;
  activeUsers: number;
  percent: number;
}

export interface AdoptionBreakdown {
  attribute: 'department' | 'office' | 'country';
  groups: AdoptionGroup[];
  hidden: number;
}

/** One category of the score (docs/11 M-271): by product, by days active, and by department, office or country. */
export interface AdoptionCategoryDetails {
  period: string;
  category: string;
  people: Source<number>;
  activeUsers: number;
  percent: number | null;
  products: { product: string; name: string; data: Source<boolean>; measured: boolean; activeUsers: number; percent: number | null; partial?: boolean }[];
  frequency: { from: number; to: number; people: number }[];
  groups: Source<AdoptionBreakdown[]>;
  tooManyPeople: boolean;
}

export const useAdoptionCategory = (category: string, period: string) =>
  useQuery({
    queryKey: ['adoption-category', category, period],
    queryFn: ({ signal }) => http.get<AdoptionCategoryDetails>(`/api/reports/adoption/${encodeURIComponent(category)}?period=${period}`, signal),
    placeholderData: keepPreviousData,
  });

/** One person's usage across the products (docs/11 M-268). */
export interface UserUsage {
  period: string;
  concealed: boolean;
  products: {
    product: string;
    name: string;
    reports: Source<{ name: string; titleKey: string | null; title: string | null; columns: ReportColumn[]; row: Record<string, unknown> | null; partial?: boolean }[]>;
  }[];
}

export const useUserUsage = (id: string, period: string) =>
  useQuery({ queryKey: ['user-usage', id, period], queryFn: ({ signal }) => http.get<UserUsage>(`/api/users/${encodeURIComponent(id)}/usage?period=${period}`, signal), placeholderData: keepPreviousData });
