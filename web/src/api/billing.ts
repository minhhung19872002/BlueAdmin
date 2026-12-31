import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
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
  /** Planned by the platform operator, by date; missing from a BlueID before contract 1.50. */
  scheduledChanges?: ScheduledChange[] | null;
  /** Apps inside the license (contract 1.54); empty when it has none. */
  servicePlans?: ServicePlan[] | null;
}

export interface ServicePlan {
  id: string;
  name: string;
}

export interface ScheduledChange {
  id: string | null;
  /** SEATS, SKU, END (the subscription's validTo) or a kind added later. */
  kind: string;
  effectiveAt: string;
  seats: number | null;
  toSku: string | null;
  status: 'PENDING' | 'FAILED';
  failureCode: string | null;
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
  /** kind "change" (docs/11 M-159). */
  targetSku?: string;
  /** kind "cancel" (docs/11 M-161): the SKU typed again. */
  confirm?: string;
}

export interface Domain {
  id?: string;
  verificationRecord?: string | null;
  name: string;
  unicodeName: string | null;
  verified: boolean;
  isDefault: boolean;
  isPlatform?: boolean;
  isFallback?: boolean;
  supportedServices: string[] | null;
}

/** Domains the platform gives out (contract 1.55): `{name}.{suffix}`. */
export interface PlatformDomains {
  suffix: string;
  max: number;
  used: number;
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
  /** Where the page lists it. */
  group?: 'start' | 'security' | 'organization';
}

export const useBilling = () => useQuery({ queryKey: ['billing'], queryFn: ({ signal }) => http.get<Billing>('/api/billing', signal) });

/** An assignment that gives the person nothing now (BlueID contract 1.45); no group: assigned directly. */
export interface LicenseError {
  userId: string;
  userPrincipalName: string | null;
  displayName: string | null;
  sku: string;
  groupId: string | null;
  groupName: string | null;
  code: string;
  since: string | null;
}

/** What a person asked for in BlueID's "My account" (contract 1.46). */
export interface LicenseRequest {
  id: string;
  userId: string;
  userPrincipalName: string | null;
  displayName: string | null;
  sku: string;
  reason: string | null;
  requestedAt: string;
  status: 'PENDING' | 'APPROVED' | 'DENIED';
  decidedAt: string | null;
  decisionMessage: string | null;
}

export const useLicenseErrors = (cursor: string | null) =>
  useQuery({
    queryKey: ['billing', 'license-errors', cursor],
    queryFn: ({ signal }) =>
      http.get<Source<{ items: LicenseError[]; nextCursor: string | null; count: number | null }>>(`/api/billing/license-errors${cursor ? `?cursor=${encodeURIComponent(cursor)}` : ''}`, signal),
    placeholderData: keepPreviousData,
  });

export const useLicenseRequests = (status: string, enabled = true) =>
  useQuery({
    queryKey: ['billing', 'license-requests', status],
    queryFn: ({ signal }) => http.get<Source<LicenseRequest[]>>(`/api/billing/license-requests${status ? `?status=${status}` : ''}`, signal),
    enabled,
  });

export function useDecideLicenseRequest() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { id: string; approve: boolean; message: string; disabledPlans?: string[] }) =>
      http.post<{ request: LicenseRequest; appsError: string | null }>(`/api/billing/license-requests/${encodeURIComponent(v.id)}/${v.approve ? 'approve' : 'deny'}`, {
        message: v.message || null,
        ...(v.approve ? { disabledPlans: v.disabledPlans ?? [] } : {}),
      }),
    // Also after a refusal: someone else may have answered it already.
    onSettled: () => {
      void qc.invalidateQueries({ queryKey: ['billing'] });
      void qc.invalidateQueries({ queryKey: ['users'] });
    },
  });
}

/** Emails a waiting request to colleagues (docs/11 M-170). */
export const useShareLicenseRequest = () =>
  useMutation({ mutationFn: (v: { id: string; emails: string[]; note?: string }) => http.once<void>(`/api/billing/license-requests/${encodeURIComponent(v.id)}/share`, { emails: v.emails, note: v.note }) });

export const usePurchaseRequest = () =>
  useMutation({ mutationFn: (body: PurchaseRequestBody) => http.once<{ id: string; number: string; responseDueAt: string }>('/api/billing/purchase-requests', body) });

export const useDomainList = () =>
  useQuery({ queryKey: ['domain-list'], queryFn: ({ signal }) => http.get<{ domains: Source<Domain[]>; capabilities: DomainCapabilities; platform: PlatformDomains | null }>('/api/domains', signal) });

/** Add, verify, services, default, remove through BlueID /admin/v1/domains (contract 1.23, B-03). */
export function useDomainAdmin() {
  const qc = useQueryClient();
  const done = () => {
    void qc.invalidateQueries({ queryKey: ['domain-list'] });
    void qc.invalidateQueries({ queryKey: ['dns'] });
    void qc.invalidateQueries({ queryKey: ['users', 'domains'] });
  };
  const d = (name: string) => `/api/domains/${encodeURIComponent(name)}`;
  return {
    add: useMutation({ mutationFn: (v: { domain: string; supportedServices: string[]; confirmMixedScript?: boolean }) => http.post<Domain>('/api/domains', v), onSuccess: done }),
    verify: useMutation({ mutationFn: (name: string) => http.post<Domain>(`${d(name)}/verify`), onSuccess: done }),
    services: useMutation({ mutationFn: (v: { name: string; services: string[] }) => http.patch<Domain>(d(v.name), { supportedServices: v.services }), onSuccess: done }),
    setDefault: useMutation({ mutationFn: (name: string) => http.post<Domain>(`${d(name)}/default`), onSuccess: done }),
    addPlatform: useMutation({ mutationFn: (name: string) => http.post<Domain>('/api/domains/platform', { name }), onSuccess: done }),
    setFallback: useMutation({ mutationFn: (name: string) => http.post<Domain>(`${d(name)}/fallback`), onSuccess: done }),
    remove: useMutation({
      mutationFn: (v: { name: string; useFallback: boolean }) => http.del<void>(`${d(v.name)}${v.useFallback ? '?useFallback=true' : ''}`),
      onSuccess: done,
    }),
  };
}

export const useDnsRecords = (domain: string, check: boolean) =>
  useQuery({
    queryKey: ['dns', domain, check],
    queryFn: ({ signal }) => http.get<DnsRecords>(`/api/domains/${encodeURIComponent(domain)}/records?check=${check}`, signal),
  });

export const useSetupGuide = () =>
  useQuery({ queryKey: ['setup'], queryFn: ({ signal }) => http.get<{ steps: SetupStep[]; done: number; total: number }>('/api/setup', signal) });

/** Billing account at the external payment provider (D17, docs/07): a summary only, never card numbers. */
export interface BillingAccount {
  name: string | null;
  email: string | null;
  address: {
    line1: string | null;
    line2: string | null;
    city: string | null;
    postalCode: string | null;
    country: string | null;
  } | null;
  taxId: string | null;
  currency: string;
  paymentMethod: {
    type: string;
    brand: string | null;
    last4: string | null;
    expMonth: number | null;
    expYear: number | null;
  } | null;
  balance: number;
  nextInvoiceAt: string | null;
}

export interface Invoice {
  id: string;
  number: string;
  issuedAt: string;
  dueAt: string | null;
  periodStart: string | null;
  periodEnd: string | null;
  status: string;
  currency: string;
  subtotal: number;
  tax: number;
  total: number;
  amountDue: number;
}

export const invoiceStatuses = ["DRAFT", "OPEN", "PAID", "VOID", "UNCOLLECTIBLE"] as const;

export interface InvoiceFilter {
  from: string | null;
  to: string | null;
  status: string;
}

const invoiceQuery = (f: InvoiceFilter, cursor?: string | null) =>
  new URLSearchParams(
    Object.entries({ from: f.from, to: f.to, status: f.status, cursor }).filter(
      (e): e is [string, string] => !!e[1],
    ),
  ).toString();

export const invoiceExportUrl = (f: InvoiceFilter) =>
  `/api/billing/invoices/export?${invoiceQuery(f)}`;

export const useBillingAccount = () =>
  useQuery({
    queryKey: ["billing-account"],
    queryFn: ({ signal }) =>
      http.get<{
        account: Source<BillingAccount>;
        portalName: string | null;
        manage: Capability;
      }>("/api/billing/account", signal),
  });

export const useInvoices = (f: InvoiceFilter, cursor: string | null) =>
  useQuery({
    queryKey: ["invoices", f, cursor],
    queryFn: ({ signal }) =>
      http.get<{ invoices: Source<Invoice[]>; nextCursor: string | null }>(
        `/api/billing/invoices?${invoiceQuery(f, cursor)}`,
        signal,
      ),
    placeholderData: keepPreviousData,
  });

/** Opens the provider's own page; the link is short-lived, so it is asked for on click. */
export const openBillingPortal = (flow: "PAYMENT_METHODS" | "ACCOUNT") =>
  http.post<{ url: string }>("/api/billing/portal", { flow });

export const invoiceDocument = (id: string) =>
  http.get<{ url: string }>(`/api/billing/invoices/${encodeURIComponent(id)}/document`);

/** The provider's page for one invoice; no amount: all that is due. */
export const payInvoice = (id: string, amount?: number) =>
  http.post<{ url: string }>(`/api/billing/invoices/${encodeURIComponent(id)}/pay`, { amount });

/** A saved way to pay (docs/07 1.1): the provider's id and summary, never a card number. */
export interface PaymentMethod {
  id: string;
  type: string;
  brand: string | null;
  last4: string | null;
  expMonth: number | null;
  expYear: number | null;
  isDefault: boolean;
}

export function usePaymentMethods() {
  const qc = useQueryClient();
  const done = () => {
    void qc.invalidateQueries({ queryKey: ["payment-methods"] });
    void qc.invalidateQueries({ queryKey: ["billing-account"] });
  };
  const m = (id: string) => `/api/billing/payment-methods/${encodeURIComponent(id)}`;
  return {
    list: useQuery({
      queryKey: ["payment-methods"],
      queryFn: ({ signal }) =>
        http.get<{ methods: Source<PaymentMethod[]>; portalName: string | null; manage: Capability }>("/api/billing/payment-methods", signal),
    }),
    setDefault: useMutation({ mutationFn: (id: string) => http.post<void>(`${m(id)}/default`), onSettled: done }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(m(id)), onSettled: done }),
  };
}

/** How the provider charges for a subscription (docs/07 1.1). */
export interface RecurringBilling {
  sku: string;
  autoRenew: boolean;
  billingFrequency: string;
  frequencies: string[] | null;
  nextChargeAt: string | null;
  nextAmount: number | null;
  currency: string;
}

export function useRecurringBilling() {
  const qc = useQueryClient();
  return {
    list: useQuery({
      queryKey: ["recurring-billing"],
      queryFn: ({ signal }) => http.get<{ subscriptions: Source<RecurringBilling[]>; manage: Capability }>("/api/billing/recurring", signal),
    }),
    update: useMutation({
      mutationFn: ({ sku, ...body }: { sku: string; autoRenew?: boolean; billingFrequency?: string }) =>
        http.patch<RecurringBilling>(`/api/billing/recurring/${encodeURIComponent(sku)}`, body),
      onSettled: () => void qc.invalidateQueries({ queryKey: ["recurring-billing"] }),
    }),
  };
}

/** What one seat costs per billing period; only what can be bought online (docs/07 1.1). */
export interface Price {
  sku: string;
  billingFrequency: string;
  unitAmount: number;
  currency: string;
}

export const usePrices = (enabled: boolean) =>
  useQuery({
    queryKey: ["billing-prices"],
    queryFn: ({ signal }) => http.get<{ prices: Source<Price[]>; portalName: string | null }>("/api/billing/prices", signal),
    enabled,
  });

export const openCheckout = (body: { sku: string; seats: number; billingFrequency: string }) =>
  http.post<{ url: string }>("/api/billing/checkout", body);

/** New invoices by email, sent by the provider (docs/11 M-181). */
export interface InvoiceDelivery {
  enabled: boolean;
  recipients: string[];
  attachPdf: boolean;
}

export function useInvoiceDelivery() {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ["invoice-delivery"],
      queryFn: ({ signal }) => http.get<{ delivery: Source<InvoiceDelivery>; manage: Capability }>("/api/billing/invoice-delivery", signal),
    }),
    save: useMutation({
      mutationFn: (v: InvoiceDelivery) => http.put<InvoiceDelivery>("/api/billing/invoice-delivery", v),
      onSuccess: () => void qc.invalidateQueries({ queryKey: ["invoice-delivery"] }),
    }),
  };
}

/** Who gets billing emails (A-047): BlueAdmin's own setting; reminders go out before a subscription ends. */
export interface BillingNotifications {
  recipients: string[];
  expiryReminders: boolean;
  daysBefore: number;
  locale: string | null;
  emailEnabled: boolean;
}

export function useBillingNotifications() {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ["billing-notifications"],
      queryFn: ({ signal }) => http.get<BillingNotifications>("/api/billing/notifications", signal),
    }),
    save: useMutation({
      mutationFn: (v: Omit<BillingNotifications, "emailEnabled">) =>
        http.put<BillingNotifications>("/api/billing/notifications", v),
      onSuccess: (d) => qc.setQueryData(["billing-notifications"], d),
    }),
  };
}

/** The organization's own way to ask for a license (docs/11 M-170, BlueID 1.57). */
export interface LicenseRequestProcess {
  ownProcess: boolean;
  message: string | null;
  url: string | null;
}

export function useLicenseRequestProcess() {
  const qc = useQueryClient();
  type Dto = { process: Source<LicenseRequestProcess>; canEdit: boolean };
  return {
    get: useQuery({ queryKey: ['license-request-process'], queryFn: ({ signal }) => http.get<Dto>('/api/billing/license-request-process', signal) }),
    save: useMutation({
      mutationFn: (body: LicenseRequestProcess) => http.put<Dto>('/api/billing/license-request-process', body),
      onSuccess: (d) => qc.setQueryData(['license-request-process'], d),
    }),
  };
}

/** License auto-claim (A-048, BlueID 1.29): BlueID assigns the SKU when a member first opens the product. */
export interface AutoClaimPolicy {
  enabled: boolean;
  rules: { resource: string | null; sku: string }[];
}

export function useAutoClaim() {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ['auto-claim'],
      queryFn: ({ signal }) => http.get<{ policy: Source<AutoClaimPolicy>; canEdit: boolean }>('/api/billing/auto-claim', signal),
    }),
    save: useMutation({
      mutationFn: (body: { enabled: boolean; rules: { sku: string }[] }) =>
        http.put<{ policy: Source<AutoClaimPolicy>; canEdit: boolean }>('/api/billing/auto-claim', body),
      onSuccess: (d) => qc.setQueryData(['auto-claim'], d),
    }),
  };
}
