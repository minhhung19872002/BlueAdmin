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
  title: string | null;
  description: string | null;
  kind: string;
  periods: string[];
  columns: ReportColumn[];
}

export interface ReportCatalog {
  products: { product: string; name: string; reports: Source<ReportDefinition[]>; reportsUrl: string | null }[];
  signIns: Source<boolean>;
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
}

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
}

const enc = encodeURIComponent;

export const useReportCatalog = () => useQuery({ queryKey: ['reports'], queryFn: ({ signal }) => http.get<ReportCatalog>('/api/reports', signal) });

export const useActiveUsers = (period: string) =>
  useQuery({ queryKey: ['active-users', period], queryFn: ({ signal }) => http.get<ActiveUsers>(`/api/reports/active-users?period=${period}`, signal), placeholderData: keepPreviousData });

export const useReport = (product: string | undefined, name: string | undefined, period: string, cursor: string | null) =>
  useQuery({
    queryKey: ['report', product, name, period, cursor],
    queryFn: ({ signal }) =>
      http.get<{ product: string; data: ReportData; concealed: boolean }>(`/api/reports/${enc(product!)}/${enc(name!)}?period=${period}${cursor ? `&cursor=${enc(cursor)}` : ''}`, signal),
    enabled: !!product && !!name,
    placeholderData: keepPreviousData,
  });

export const reportCsvUrl = (product: string, name: string, period: string) => `/api/reports/${enc(product)}/${enc(name)}.csv?period=${period}`;

export const useHomeSummary = (enabled: boolean) => useQuery({ queryKey: ['home'], queryFn: ({ signal }) => http.get<HomeSummary>('/api/home', signal), enabled });

export const useAdminSearch = (q: string) =>
  useQuery({ queryKey: ['search', q], queryFn: ({ signal }) => http.get<SearchResult>(`/api/search?q=${enc(q)}`, signal), enabled: q.trim().length >= 2, staleTime: 30_000 });
