import { useMutation, useQuery } from '@tanstack/react-query';
import { http } from './client';
import type { Capability, Source } from './users';

/** BlueID's subscription to one SKU (contract 1.23, B-11): seats bought and used, counted by BlueID. */
export interface Subscription {
  sku: string;
  seats: number;
  used: number;
  validFrom: string | null;
  validTo: string | null;
  status: string | null;
  isTrial: boolean;
  expiresSoon: boolean;
}

export interface Sku {
  sku: string;
  /** No value: the tenant has not bought this SKU. */
  seats: Source<Subscription | null>;
}

export interface BilledProduct {
  key: string;
  name: string;
  adminCenterUrl: string | null;
  skus: Sku[];
}

export interface Billing {
  products: BilledProduct[];
  subscriptions: Source<Subscription[]>;
  groupLicensing: Capability;
  purchaseRequest: Capability;
}

export interface PurchaseRequestBody {
  sku: string;
  seats: number;
  kind: string;
  note?: string;
  contactName: string;
  contactEmail: string;
  contactPhone?: string;
}

export interface Domain {
  name: string;
  unicodeName: string | null;
  verified: boolean;
  isDefault: boolean;
  supportedServices: string[] | null;
}

export interface DomainCapabilities {
  add: Capability;
  verify: Capability;
  chooseServices: Capability;
  setDefault: Capability;
  remove: Capability;
}

export interface DnsRecord {
  id: string;
  type: string;
  name: string;
  value: string;
  priority: number | null;
  weight: number | null;
  port: number | null;
  ttl: number | null;
  required: boolean;
  purposeKey: string | null;
  purpose: string | null;
  check: { status: string; found: string[] | null; checkedAt: string | null } | null;
}

export interface DnsRecords {
  domain: string;
  services: string[];
  records: { product: string; productName: string; record: DnsRecord }[];
  sources: { product: string; name: string; records: Source<number> }[];
  ok: number;
  missing: number;
  mismatch: number;
  unknown: number;
}

export interface SetupStep {
  key: string;
  state: string;
  request: string | null;
  url: string | null;
  detail: string | null;
}

export const useBilling = () => useQuery({ queryKey: ['billing'], queryFn: ({ signal }) => http.get<Billing>('/api/billing', signal) });

export const usePurchaseRequest = () =>
  useMutation({ mutationFn: (body: PurchaseRequestBody) => http.post<{ id: string; number: string; responseDueAt: string }>('/api/billing/purchase-requests', body) });

export const useDomainList = () =>
  useQuery({ queryKey: ['domain-list'], queryFn: ({ signal }) => http.get<{ domains: Source<Domain[]>; capabilities: DomainCapabilities }>('/api/domains', signal) });

export const useDnsRecords = (domain: string, check: boolean) =>
  useQuery({
    queryKey: ['dns', domain, check],
    queryFn: ({ signal }) => http.get<DnsRecords>(`/api/domains/${encodeURIComponent(domain)}/records?check=${check}`, signal),
  });

export const useSetupGuide = () =>
  useQuery({ queryKey: ['setup'], queryFn: ({ signal }) => http.get<{ steps: SetupStep[]; done: number; total: number }>('/api/setup', signal) });
