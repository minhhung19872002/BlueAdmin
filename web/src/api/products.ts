import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Capability, Operation, Source } from './users';
import type { DescriptorDoc, FieldDescriptor } from '../components/DescriptorForm';
import { toWire } from '../components/DescriptorForm';

export interface ProductCard {
  product: string;
  name: string;
  adminCenterUrl: string | null;
  card: Source<DescriptorDoc>;
  canEdit: boolean;
}

export interface OffboardingStep {
  id: string;
  title?: string;
  description?: string;
  defaultSelected: boolean;
  destructive: boolean;
  requires?: string[] | null;
  conflicts?: string[] | null;
  parameters?: FieldDescriptor[] | null;
}

export interface OffboardingPlan {
  userId: string;
  displayName: string;
  userPrincipalName: string;
  managerId: string | null;
  managerName: string | null;
  directory: { id: string; defaultSelected: boolean; capability: Capability; count: number | null; conflicts?: string[] | null; destructive?: boolean }[];
  products: { product: string; name: string; adminCenterUrl: string | null; steps: Source<OffboardingStep[]> }[];
}

export interface OffboardingInput {
  directory: string[];
  products: { product: string; steps: { id: string; parameters: Record<string, unknown> }[] }[];
  sharedMailboxOwner?: string;
}

export interface PreviewItem {
  key: string;
  status: string;
  code: string | null;
  request: string | null;
  message: string | null;
  field?: string | null;
}

export interface ServiceEntry {
  key: string;
  name: string;
  adminCenterUrl: string | null;
  canEdit: boolean;
}

export interface ProductSettings {
  product: string;
  name: string;
  adminCenterUrl: string | null;
  settings: Source<DescriptorDoc>;
  canEdit: boolean;
}

export interface SecuritySettings {
  tokenPolicy: Source<Record<string, unknown>>;
  passwordPolicy: Source<Record<string, unknown>>;
  defaultMfa: Source<Record<string, unknown>>;
  selfServiceReset: Source<Record<string, unknown>>;
  guestInvitations: Source<Record<string, unknown>>;
  profileFields: Source<Record<string, unknown>> | null;
  profileCard: Source<ProfileCardPolicy> | null;
  collaborationGroups?: Source<Record<string, unknown>> | null;
  products: ProductSettings[];
  canEdit: boolean;
}

export interface Tile {
  id?: string;
  name: string;
  url: string;
  description?: string | null;
  iconUrl?: string | null;
}

export interface TenantSettings {
  name: string;
  defaultLocale: string | null;
  defaultTimeZone: string | null;
  usersMayConsent: boolean;
  profile: { [key: string]: string | null | TenantHelpdesk | undefined; helpdesk?: TenantHelpdesk | null } | null;
  /** (BlueID 1.30) Read-only. */
  dataRegion?: string | null;
}

/** The organization's own help desk, shown by every Blue app (BlueID 1.30, B-25). */
export interface TenantHelpdesk {
  title: string | null;
  phone: string | null;
  email: string | null;
  url: string | null;
}

export interface Branding {
  displayName: string | null;
  accentColor: string | null;
  signInMessage: string | null;
  termsUrl: string | null;
  privacyUrl: string | null;
  hasLogo: boolean;
  hasBackground: boolean;
  /** Contract 1.51; missing from an older BlueID. */
  hasDarkLogo?: boolean | null;
}

/** What a person's card shows in the Blue apps, in order (BlueID contract 1.52). */
export interface ProfileCardPolicy {
  fields: string[];
  isDefault: boolean;
  available: { name: string; label: string | null; type: string }[];
}

/** The color and logos the people of some groups get (BlueID contract 1.51). */
export interface OrgTheme {
  id: string;
  name: string;
  accentColor: string | null;
  groups: { id: string; displayName: string | null }[];
  hasLogo: boolean;
  hasDarkLogo: boolean;
}

export interface OrgProfile {
  settings: Source<TenantSettings>;
  brandingValue: Source<Branding>;
  tenant: Source<{ id: string; name: string; defaultLocale: string | null; defaultTimeZone: string | null; dataRegion: string | null; status: string | null }>;
  editTenant: Capability;
  branding: Capability;
  tiles: Tile[];
  tilesVersion?: string;
  concealNames: boolean;
  canEdit: boolean;
  adoptionScore: boolean;
  releaseTrack?: Source<ReleaseTrack> | null;
  canEditReleaseTrack?: boolean;
}

/** Who gets new features of the Blue apps early (BlueID contract 1.83). */
export interface ReleaseTrack {
  track: 'STANDARD' | 'TARGETED_ALL' | 'TARGETED_SELECTED';
  groupIds: string[];
}

const enc = encodeURIComponent;

export const useUserCard = (userId: string, product: string) =>
  useQuery({ queryKey: ['card', userId, product], queryFn: ({ signal }) => http.get<ProductCard>(`/api/users/${enc(userId)}/cards/${enc(product)}`, signal) });

export function usePatchCard(userId: string, product: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { values: Record<string, unknown>; etag: string }) => http.patch<DescriptorDoc>(`/api/users/${enc(userId)}/cards/${enc(product)}`, { values: toWire(v.values) }, v.etag),
    onSettled: () => void qc.invalidateQueries({ queryKey: ['card', userId, product] }),
  });
}

export const useOffboardingPlan = (userId: string) =>
  useQuery({ queryKey: ['offboarding', userId], queryFn: ({ signal }) => http.get<OffboardingPlan>(`/api/users/${enc(userId)}/offboarding`, signal) });

export const useOffboardingPreview = (userId: string) =>
  useMutation({ mutationFn: (input: OffboardingInput) => http.post<PreviewItem[]>(`/api/users/${enc(userId)}/offboarding/preview`, input) });

export const useOffboardingRun = (userId: string) =>
  useMutation({ mutationFn: (input: OffboardingInput) => http.once<Operation>(`/api/users/${enc(userId)}/offboarding`, input) });

export const useServices = () => useQuery({ queryKey: ['services'], queryFn: ({ signal }) => http.get<ServiceEntry[]>('/api/settings/services', signal) });

export const useProductSettings = (product: string) =>
  useQuery({ queryKey: ['settings', product], queryFn: ({ signal }) => http.get<ProductSettings>(`/api/settings/services/${enc(product)}`, signal) });

/** PUT one BlueID policy (password, mfa, tokens — contract 1.23); only the fields sent change. */
export function useSetBlueIdPolicy() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { kind: string; values: Record<string, unknown> }) => http.put<Record<string, unknown>>(`/api/settings/security/blueid/${enc(v.kind)}`, { values: v.values }),
    onSuccess: (_, v) => void qc.invalidateQueries({ queryKey: [v.kind === 'release-track' ? 'org-profile' : 'security'] }),
  });
}

export function usePatchSettings(product: string) {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (v: { values: Record<string, unknown>; etag: string }) => http.patch<DescriptorDoc>(`/api/settings/services/${enc(product)}`, { values: toWire(v.values) }, v.etag),
    onSettled: () => {
      void qc.invalidateQueries({ queryKey: ['settings', product] });
      void qc.invalidateQueries({ queryKey: ['security'] });
    },
  });
}

export const useSecuritySettings = () => useQuery({ queryKey: ['security'], queryFn: ({ signal }) => http.get<SecuritySettings>('/api/settings/security', signal) });

export const useOrgProfile = () => useQuery({ queryKey: ['org-profile'], queryFn: ({ signal }) => http.get<OrgProfile>('/api/settings/profile', signal) });

/** BlueID's tenant and branding through /admin/v1 (contract 1.23, B-03). */
export function useOrgAdmin() {
  const qc = useQueryClient();
  const done = (data: OrgProfile) => qc.setQueryData(['org-profile'], data);
  return {
    organization: useMutation({ mutationFn: (v: Partial<TenantSettings>) => http.patch<OrgProfile>('/api/settings/profile/organization', v), onSuccess: done }),
    branding: useMutation({ mutationFn: (v: Partial<Branding>) => http.put<OrgProfile>('/api/settings/profile/branding', v), onSuccess: done }),
    image: useMutation({
      mutationFn: (v: { kind: string; image: string | null }) =>
        v.image === null ? http.del<OrgProfile>(`/api/settings/profile/branding/${v.kind}`) : http.put<OrgProfile>(`/api/settings/profile/branding/${v.kind}`, { image: v.image }),
      onSuccess: done,
    }),
  };
}

/** Custom themes (docs/11 M-237), in order of precedence. */
export function useOrgThemes() {
  const qc = useQueryClient();
  const base = '/api/settings/profile/themes';
  // Waited for: the panel of a new theme opens on what the list then says.
  const onSettled = () => qc.invalidateQueries({ queryKey: ['org-themes'] });
  return {
    list: useQuery({ queryKey: ['org-themes'], queryFn: ({ signal }) => http.get<Source<OrgTheme[]>>(base, signal) }),
    save: useMutation({
      mutationFn: (v: { id?: string; name: string; accentColor: string; groupIds: string[] }) => {
        const body = { name: v.name, accentColor: v.accentColor, groupIds: v.groupIds };
        return v.id ? http.put<OrgTheme>(`${base}/${enc(v.id)}`, body) : http.post<OrgTheme>(base, body);
      },
      onSettled,
    }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`${base}/${enc(id)}`), onSettled }),
    order: useMutation({ mutationFn: (ids: string[]) => http.put<void>(`${base}/order`, { ids }), onSettled }),
    logo: useMutation({
      mutationFn: (v: { id: string; kind: LogoKind; image: string | null }) =>
        v.image === null ? http.del<void>(`${base}/${enc(v.id)}/${v.kind}`) : http.put<void>(`${base}/${enc(v.id)}/${v.kind}`, { image: v.image }),
      onSettled,
    }),
  };
}

export type LogoKind = 'logo' | 'logo-dark';

export function useSaveOrgPrefs() {
  const qc = useQueryClient();
  return useMutation({
    /** `version`: of the tiles the page showed, so another admin's are not replaced unseen. */
    mutationFn: ({ version, ...body }: { tiles?: Tile[]; version?: string; concealNames?: boolean; adoptionScore?: boolean }) => http.put<OrgProfile>('/api/settings/profile/prefs', body, version),
    onSuccess: (data) => qc.setQueryData(['org-profile'], data),
  });
}

/** Idle session timeout of the admin center (A-063). */
export interface IdleTimeout {
  minutes: number | null;
  choices: number[];
  platformMinutes: number;
}

export function useIdleTimeout() {
  const qc = useQueryClient();
  return {
    get: useQuery({ queryKey: ['idle-timeout'], queryFn: ({ signal }) => http.get<IdleTimeout>('/api/settings/idle-timeout', signal) }),
    save: useMutation({
      mutationFn: (minutes: number | null) => http.put<IdleTimeout>('/api/settings/idle-timeout', { minutes }),
      onSuccess: (d) => {
        qc.setQueryData(['idle-timeout'], d);
        void qc.invalidateQueries({ queryKey: ['me'] });
      },
    }),
  };
}

/** A platform operator's request to open a support session in the organization (BlueID contract 1.47); `startedAt`: it was opened. */
export interface SupportAccessRequest {
  id: string;
  userId: string;
  userPrincipalName: string | null;
  operatorName: string | null;
  reason: string | null;
  minutes: number;
  requestedAt: string;
  expiresAt: string;
  status: 'PENDING' | 'APPROVED' | 'DENIED' | 'EXPIRED';
  decidedAt: string | null;
  startedAt: string | null;
}

export interface SupportAccess {
  approvalRequired: Source<boolean | null>;
  requests: Source<SupportAccessRequest[]>;
  canEdit: boolean;
}

/** Support access (docs/11 M-231): sessions of the platform's support wait for a global admin of the organization. */
export function useSupportAccess() {
  const qc = useQueryClient();
  const key = ['support-access'];
  return {
    get: useQuery({ queryKey: key, queryFn: ({ signal }) => http.get<SupportAccess>('/api/settings/support-access', signal) }),
    save: useMutation({
      mutationFn: (approvalRequired: boolean) => http.put<SupportAccess>('/api/settings/support-access', { approvalRequired }),
      onSuccess: (d) => qc.setQueryData(key, d),
    }),
    decide: useMutation({
      mutationFn: (v: { id: string; approve: boolean }) => http.post<SupportAccessRequest>(`/api/settings/support-access/requests/${encodeURIComponent(v.id)}/${v.approve ? 'approve' : 'deny'}`),
      onSettled: () => void qc.invalidateQueries({ queryKey: key }),
    }),
  };
}

/** Cross-tenant access (A-067): BlueID's cross-tenant settings (contract 4.1, 4.6). */
export interface CrossTenantSettings {
  inboundAllowed: boolean;
  inboundTrustMfa: boolean;
  outboundAllowed: boolean;
  externalAccessInbound: boolean | null;
  externalAccessOutbound: boolean | null;
  directConnectInbound: boolean | null;
  directConnectOutbound: boolean | null;
}

export interface CrossTenant {
  policy: Source<{ default: CrossTenantSettings; partners: { tenantId: string; name: string; settings: CrossTenantSettings }[] }>;
  canEdit: boolean;
}

export type CrossTenantChange = CrossTenantSettings & { partnerTenantId?: string | null; partnerDomain?: string | null };

export function useCrossTenant() {
  const qc = useQueryClient();
  const set = (d: CrossTenant) => qc.setQueryData(['cross-tenant'], d);
  return {
    get: useQuery({ queryKey: ['cross-tenant'], queryFn: ({ signal }) => http.get<CrossTenant>('/api/settings/cross-tenant', signal) }),
    save: useMutation({ mutationFn: (c: CrossTenantChange) => http.put<CrossTenant>('/api/settings/cross-tenant', c), onSuccess: set }),
    remove: useMutation({
      mutationFn: ({ id, name }: { id: string; name: string }) =>
        http.del<CrossTenant>(`/api/settings/cross-tenant/partners/${encodeURIComponent(id)}?name=${encodeURIComponent(name)}`),
      onSuccess: set,
    }),
  };
}

/** Email notifications from the organization's domain (A-068, admin contract 9.1): sent by BlueMail, else from the platform's address. */
export interface NotificationSender {
  address: string | null;
  displayName: string | null;
  domains: Source<string[]>;
  mailConfigured: boolean;
  lastAttemptAt: string | null;
  lastOk: boolean | null;
  lastError: string | null;
  canEdit: boolean;
}

export function useNotificationSender() {
  const qc = useQueryClient();
  return {
    get: useQuery({ queryKey: ['notification-sender'], queryFn: ({ signal }) => http.get<NotificationSender>('/api/settings/notification-sender', signal) }),
    save: useMutation({
      mutationFn: (b: { address: string | null; displayName: string | null }) => http.put<NotificationSender>('/api/settings/notification-sender', b),
      onSuccess: (d) => qc.setQueryData(['notification-sender'], d),
    }),
    test: useMutation({
      mutationFn: () => http.post<NotificationSender>('/api/settings/notification-sender/test'),
      onSuccess: (d) => qc.setQueryData(['notification-sender'], d),
    }),
  };
}
