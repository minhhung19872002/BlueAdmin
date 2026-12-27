import { useMemo } from 'react';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { http } from './client';
import { useReadFailed } from '../components/useReadFailed';
import type { SourceResult } from '../components/SourceState';
import type { Subscription } from './billing';

export interface Source<T> extends SourceResult<T> {
  ok: boolean;
  field?: string | null;
}

export interface UserRow {
  id: string;
  displayName: string;
  userPrincipalName: string;
  mail: string | null;
  accountType: string;
  resourceKind: string | null;
  accountEnabled: boolean;
  status: string;
  licenses: string[];
  jobTitle: string | null;
  department: string | null;
  office: string | null;
  createdAt: string | null;
  lastSignInAt: string | null;
}

export interface UserList {
  users: Source<UserRow[]>;
  nextCursor: string | null;
  count: number | null;
  /** There are more people, and no next page to reach them. */
  more: boolean;
}

export interface Capability {
  available: boolean;
  awaitingRequest: string | null;
}

export type CapabilityKey =
  | 'create' | 'edit' | 'delete' | 'licenses' | 'setPassword' | 'resetPassword' | 'block' | 'unblock' | 'revokeSessions' | 'resetMfa'
  | 'changeUpn' | 'aliases' | 'manager' | 'roles' | 'signIns' | 'seats' | 'deletedUsers' | 'guests' | 'resourceAccounts';

export type Capabilities = Record<CapabilityKey, Capability>;

export interface DirectoryUser {
  id: string;
  userPrincipalName: string;
  displayName: string;
  givenName: string | null;
  familyName: string | null;
  mail: string | null;
  /** The primary address is the user name; the others (aliases) reach the same account. */
  addresses?: { address: string; type: string }[] | null;
  jobTitle: string | null;
  department: string | null;
  /** (BlueID 1.30) Null while the tenant's policy has the field off. */
  pronouns?: string | null;
  namePronunciation?: string | null;
  office: string | null;
  mobilePhone: string | null;
  businessPhone: string | null;
  employeeId: string | null;
  managerId: string | null;
  orgUnitId?: string | null;
  usageLocation: string | null;
  accountType: string;
  /** Contract 8.6: set only on resource accounts (shared mailboxes, rooms, equipment). */
  resource?: { kind: string; capacity: number | null; location: string | null } | null;
  accountEnabled: boolean;
  status: string;
  licenses: string[] | null;
  /** Null when the person has no picture; the etag changes with it. */
  photo?: { etag: string | null } | null;
  createdAt: string | null;
  lastSignInAt: string | null;
}

export interface DirectoryGroup {
  id: string;
  displayName: string;
  mail: string | null;
  type: string;
  membership?: string;
}

export interface LicenseAssignment {
  sku: string;
  resource: string | null;
  assignedVia: string[] | null;
  /** Apps inside the license; on when any of its assignments turns it on (contract 1.54). */
  plans?: { id: string; name: string; enabled: boolean }[] | null;
  /** Turned off by the direct assignment. */
  disabledPlans?: string[] | null;
}

export interface ProductTab {
  key: string;
  name: string;
  adminCenterUrl: string | null;
}

export interface UserDetail {
  user: DirectoryUser;
  eTag: string | null;
  manager: Source<DirectoryUser>;
  directReports: Source<DirectoryUser[]>;
  groups: Source<DirectoryGroup[]>;
  licenses: Source<LicenseAssignment[]>;
  roles: Source<{ id: string; role: string; scope: string; groupId?: string | null; groupName?: string | null }[]>;
  signIns: Source<{ id: number; occurredAt: string; application: string | null; clientId: string | null; result: string; failureCode: string | null; ip: string | null }[]>;
  products: ProductTab[];
}

export interface ProvisioningState {
  state: string;
  since: string | null;
}

export interface ProductProvisioning {
  product: string;
  name: string;
  state: Source<ProvisioningState>;
}

export interface LicenseOption {
  sku: string;
  product: string;
  productName: string | null;
}

export interface Domain {
  name: string;
  unicodeName: string | null;
  isDefault: boolean;
  verified: boolean;
}

export interface StepResult {
  step: string;
  state: string;
  code: string | null;
  request: string | null;
}

export interface CreateUserResult {
  user: DirectoryUser;
  steps: StepResult[];
  provisioningProducts: string[];
  /** BlueID's generated first password: in this answer only, never cached. */
  password?: string | null;
}

export interface OperationItem {
  key: string;
  label: string | null;
  state: string;
  code: string | null;
  request: string | null;
  resultId: string | null;
  field?: string | null;
  message?: string | null;
}

export interface Operation {
  id: string;
  kind: string;
  state: string;
  total: number;
  done: number;
  failed: number;
  items: OperationItem[];
}

export interface ImportRow {
  row: number;
  userPrincipalName: string;
  displayName: string;
  givenName: string | null;
  familyName: string | null;
  jobTitle: string | null;
  department: string | null;
  office: string | null;
  mobilePhone: string | null;
  usageLocation: string | null;
  licenses: string[];
  /** Typed first password from the CSV, set through BlueID with a forced change; never shown back. */
  password?: string | null;
}

export interface ImportIssue {
  row: number;
  field: string;
  code: string;
}

export interface UserQuery {
  view: string;
  search: string;
  orderBy: string;
  top: number;
  cursor: string | null;
  domain?: string;
  location?: string;
  role?: string;
  department?: string;
  jobTitle?: string;
  source?: string;
  office?: string;
  signIn?: string;
  sku?: string;
}

const qs = (o: Record<string, string | number | boolean | null | undefined>) =>
  new URLSearchParams(Object.entries(o).filter(([, v]) => v !== null && v !== undefined && v !== '').map(([k, v]) => [k, String(v)])).toString();

export function useUsers(q: UserQuery) {
  return useQuery({
    queryKey: ['users', q],
    queryFn: ({ signal }) => http.get<UserList>(`/api/users?${qs({ ...q, count: q.cursor === null })}`, signal),
    placeholderData: keepPreviousData,
  });
}

export type DeletedUser = DirectoryUser & { deletedAt: string | null; restoreUntil: string | null };

/** Soft-deleted people (spec 6.2.5): BlueID /admin/v1/users/deleted (contract 1.23). */
export function useDeletedUsers(enabled: boolean) {
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ['users', 'deleted'], queryFn: ({ signal }) => http.get<Source<DeletedUser[]>>('/api/users/deleted', signal), enabled });
  const refresh = () => void qc.invalidateQueries({ queryKey: ['users'] });
  return {
    list,
    restore: useMutation({ mutationFn: (id: string) => http.post<DirectoryUser>(`/api/users/${encodeURIComponent(id)}/restore`), onSuccess: refresh }),
    purge: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/${encodeURIComponent(id)}/permanent`), onSuccess: refresh }),
  };
}

export interface Guest {
  id: string;
  mail: string | null;
  displayName: string;
  invitationState: string | null;
  homeTenantName: string | null;
  expiresAt: string | null;
  lastSignInAt: string | null;
}

/** Guests (spec 6.2.6): BlueID /admin/v1/guests — invite, review (keep for more days), remove = delete the user. */
export function useGuests() {
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ['users', 'guests'], queryFn: ({ signal }) => http.get<Source<Guest[]>>('/api/users/guests', signal) });
  const refresh = () => void qc.invalidateQueries({ queryKey: ['users'] });
  return {
    list,
    invite: useMutation({ mutationFn: (v: { email: string; displayName?: string; expiresInDays: number }) => http.post<Guest>('/api/users/guests/invitations', v), onSuccess: refresh }),
    review: useMutation({
      mutationFn: (v: { id: string; expiresInDays: number }) => http.post<Guest>(`/api/users/guests/${encodeURIComponent(v.id)}/review`, { expiresInDays: v.expiresInDays }),
      onSuccess: refresh,
    }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/${encodeURIComponent(id)}`), onSuccess: refresh }),
  };
}

export function useCapabilities() {
  return useQuery({ queryKey: ['users', 'capabilities'], queryFn: ({ signal }) => http.get<Capabilities>('/api/users/capabilities', signal), staleTime: 300_000 });
}

export function useLicenseOptions(enabled = true) {
  return useQuery({
    enabled,
    queryKey: ['users', 'license-options'],
    queryFn: ({ signal }) => http.get<{ options: LicenseOption[]; seats: Source<Subscription[]> }>('/api/users/license-options', signal),
    staleTime: 300_000,
  });
}

/** Units the admin may add people to (docs/11 M-146). */
export function useUserUnits(enabled: boolean) {
  return useQuery({ queryKey: ['users', 'units'], queryFn: ({ signal }) => http.get<Source<{ id: string; parentId: string | null; name: string }[]>>('/api/users/units', signal), enabled });
}

export function useDomains() {
  return useQuery({ queryKey: ['users', 'domains'], queryFn: ({ signal }) => http.get<Source<Domain[]>>('/api/users/domains', signal), staleTime: (q) => (q.state.data?.ok === false ? 0 : 60_000) });
}

export function useUser(id: string | null) {
  return useQuery({
    queryKey: ['user', id],
    queryFn: ({ signal }) => http.get<UserDetail>(`/api/users/${encodeURIComponent(id!)}`, signal),
    enabled: !!id,
  });
}

/** Polls every 2 s while a product is still setting up, or, for <c>expected</c> products (a licence just assigned), still
 * answers NOT_LICENSED: the product learns the licence from BlueID's event a moment later (lesson 4). At most 30 polls. */
export const PROVISIONING_POLLS = 30;

export function waitingOn(data: ProductProvisioning[] | undefined, expected: readonly string[]) {
  return (data ?? []).filter(
    (p) => p.state.ok && (p.state.value?.state === 'PENDING' || (expected.includes(p.product) && p.state.value?.state === 'NOT_LICENSED')),
  );
}

export function useProvisioning(id: string | null, poll: boolean, expected: readonly string[] = []) {
  const qc = useQueryClient();
  const query = useQuery({
    queryKey: ['user', id, 'provisioning'],
    queryFn: ({ signal }) => http.get<ProductProvisioning[]>(`/api/users/${encodeURIComponent(id!)}/provisioning`, signal),
    enabled: !!id,
    refetchInterval: (q) =>
      poll && q.state.dataUpdateCount < PROVISIONING_POLLS && waitingOn(q.state.data, expected).length > 0 ? 2000 : false,
  });
  const polls = qc.getQueryState(['user', id, 'provisioning'])?.dataUpdateCount ?? 0;
  /** Products still waited on once polling has given up. */
  const notYet = poll && polls >= PROVISIONING_POLLS ? waitingOn(query.data, expected) : [];
  return { ...query, notYet };
}

export function useOperation(id: string | null) {
  return useQuery({
    queryKey: ['operation', id],
    queryFn: ({ signal }) => http.get<Operation>(`/api/operations/${id}`, signal),
    enabled: !!id,
    refetchInterval: (q) => (q.state.data && !['Queued', 'Running'].includes(q.state.data.state) ? false : 1000),
  });
}

export interface UserTemplateInput {
  name: string;
  description?: string | null;
  domain?: string | null;
  licenses: string[];
  usageLocation?: string | null;
  jobTitle?: string | null;
  department?: string | null;
  office?: string | null;
}

export interface UserTemplate extends UserTemplateInput {
  id: string;
  updatedAt: string | null;
}

export interface UserFilterInput {
  name: string;
  view: string;
  search: string | null;
  domain: string | null;
  location: string | null;
  department: string | null;
  jobTitle: string | null;
  source: string | null;
  role: string | null;
  office: string | null;
  signIn: string | null;
  sku: string | null;
}

export interface UserFilter extends UserFilterInput {
  id: string;
  updatedAt: string | null;
}

/** Saved filters of Active users, shared by the organization's admins (docs/11 M-055, M-057). */
export interface PriorityAccounts {
  userIds: Source<string[]>;
  max: number;
  canEdit: boolean;
}

/** Priority accounts (docs/11 M-074): the members of one private group at BlueID. */
export function usePriorityAccounts(enabled = true) {
  const qc = useQueryClient();
  const queryKey = ['users', 'priority'];
  const list = useQuery({ queryKey, queryFn: ({ signal }) => http.get<PriorityAccounts>('/api/users/priority', signal), enabled, staleTime: 60_000 });
  const value = list.data?.userIds.value;
  const ids = useMemo(() => new Set(value ?? []), [value]);
  return {
    ids,
    canEdit: list.data?.canEdit ?? false,
    change: useMutation({
      mutationFn: (v: { userIds: string[]; add: boolean }) => http.post<PriorityAccounts>('/api/users/priority', v),
      onSettled: () => void qc.invalidateQueries({ queryKey: ['users'] }),
    }),
  };
}

export function useUserFilters(enabled = true) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ['userFilters'] });
  const list = useQuery({ queryKey: ['userFilters'], queryFn: ({ signal }) => http.get<UserFilter[]>('/api/users/filters', signal), enabled });
  // They are entries of a menu: without a notice the admin takes a failed read for "no filters".
  useReadFailed(list, t('users.filters.loadFailed'));
  return {
    list,
    create: useMutation({ mutationFn: (v: UserFilterInput) => http.post<UserFilter>('/api/users/filters', v), onSuccess: refresh }),
    update: useMutation({ mutationFn: ({ id, updatedAt, ...v }: UserFilterInput & Pick<UserFilter, 'id' | 'updatedAt'>) => http.put<UserFilter>(`/api/users/filters/${encodeURIComponent(id)}`, v, updatedAt ?? undefined), onSettled: refresh }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/filters/${encodeURIComponent(id)}`), onSuccess: refresh }),
  };
}

/** User templates (admin center "User templates"): BlueAdmin's own saved defaults for adding people. */
export function useUserTemplates(enabled = true) {
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ['userTemplates'] });
  return {
    list: useQuery({ queryKey: ['userTemplates'], queryFn: ({ signal }) => http.get<UserTemplate[]>('/api/users/templates', signal), enabled }),
    create: useMutation({ mutationFn: (v: UserTemplateInput) => http.post<UserTemplate>('/api/users/templates', v), onSuccess: refresh }),
    update: useMutation({
      mutationFn: ({ id, updatedAt, ...v }: UserTemplateInput & Pick<UserTemplate, 'id' | 'updatedAt'>) => http.put<UserTemplate>(`/api/users/templates/${encodeURIComponent(id)}`, v, updatedAt ?? undefined),
      onSettled: refresh,
    }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/templates/${encodeURIComponent(id)}`), onSuccess: refresh }),
  };
}

export function useUserMutations() {
  const qc = useQueryClient();
  const refresh = (id?: string) => {
    void qc.invalidateQueries({ queryKey: ['users'] });
    if (id) void qc.invalidateQueries({ queryKey: ['user', id] });
  };
  return {
    create: useMutation({ mutationFn: (body: unknown) => http.post<CreateUserResult>('/api/users', body), onSuccess: () => refresh() }),
    sendSignInInfo: useMutation({ mutationFn: (v: { id: string; emails: string[] }) => http.post<void>(`/api/users/${encodeURIComponent(v.id)}/sign-in-info`, { emails: v.emails }) }),
    update: useMutation({
      mutationFn: (v: { id: string; etag: string; changes: Record<string, string | number | null> }) => http.patch<UserDetail>(`/api/users/${encodeURIComponent(v.id)}`, v.changes, v.etag),
      onSuccess: (d) => {
        qc.setQueryData(['user', d.user.id], d);
        refresh();
      },
    }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/${encodeURIComponent(id)}`), onSuccess: () => refresh() }),
    setPhoto: useMutation({
      mutationFn: (v: { id: string; sizes: Record<string, string> }) => http.put<void>(`/api/users/${encodeURIComponent(v.id)}/photo`, { sizes: v.sizes }),
      onSuccess: (_, v) => refresh(v.id),
    }),
    removePhoto: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/users/${encodeURIComponent(id)}/photo`), onSuccess: (_, id) => refresh(id) }),
    block: useMutation({ mutationFn: (id: string) => http.post<void>(`/api/users/${encodeURIComponent(id)}/block`), onSuccess: (_, id) => refresh(id) }),
    unblock: useMutation({ mutationFn: (id: string) => http.post<void>(`/api/users/${encodeURIComponent(id)}/unblock`), onSuccess: (_, id) => refresh(id) }),
    revokeSessions: useMutation({ mutationFn: (id: string) => http.post<{ sessions: number }>(`/api/users/${encodeURIComponent(id)}/revoke-sessions`) }),
    resetMfa: useMutation({ mutationFn: (id: string) => http.post<void>(`/api/users/${encodeURIComponent(id)}/reset-mfa`) }),
    rename: useMutation({
      mutationFn: (v: { id: string; userNameLocalPart: string; domain: string }) =>
        http.post<DirectoryUser>(`/api/users/${encodeURIComponent(v.id)}/rename`, { userNameLocalPart: v.userNameLocalPart, domain: v.domain }),
      onSuccess: (_d, v) => refresh(v.id),
    }),
    addAlias: useMutation({
      mutationFn: (v: { id: string; userNameLocalPart: string; domain: string }) =>
        http.post<void>(`/api/users/${encodeURIComponent(v.id)}/aliases`, { userNameLocalPart: v.userNameLocalPart, domain: v.domain }),
      onSuccess: (_d, v) => refresh(v.id),
    }),
    removeAlias: useMutation({
      mutationFn: (v: { id: string; address: string }) => http.del<void>(`/api/users/${encodeURIComponent(v.id)}/aliases/${encodeURIComponent(v.address)}`),
      onSuccess: (_d, v) => refresh(v.id),
    }),
    /** The generated password is in the answer only; it is never put in the query cache. */
    resetPassword: useMutation({
      mutationFn: (v: { id: string; password?: string; mustChange: boolean }) =>
        http.post<{ password: string | null }>(`/api/users/${encodeURIComponent(v.id)}/reset-password`, { password: v.password, mustChange: v.mustChange }),
    }),
    license: useMutation({
      mutationFn: (v: { id: string; sku: string; assign: boolean }) =>
        v.assign
          ? http.post<LicenseAssignment[]>(`/api/users/${encodeURIComponent(v.id)}/licenses`, { sku: v.sku })
          : http.del<LicenseAssignment[]>(`/api/users/${encodeURIComponent(v.id)}/licenses/${encodeURIComponent(v.sku)}`),
      onSuccess: (_, v) => refresh(v.id),
    }),
    licensePlans: useMutation({
      mutationFn: (v: { id: string; sku: string; disabledPlans: string[] }) =>
        http.put<LicenseAssignment[]>(`/api/users/${encodeURIComponent(v.id)}/licenses/${encodeURIComponent(v.sku)}`, { disabledPlans: v.disabledPlans }),
      onSuccess: (_, v) => refresh(v.id),
    }),
    bulk: useMutation({ mutationFn: (body: { action: string; userIds: string[]; sku?: string; disabledPlans?: string[]; fromSku?: string; domain?: string }) => http.once<Operation>('/api/users/bulk', body) }),
    validateImport: useMutation({
      mutationFn: (body: { csv?: string; rows?: ImportRow[] }) => http.post<{ rows: ImportRow[]; issues: ImportIssue[] }>('/api/users/import/validate', body),
    }),
    runImport: useMutation({ mutationFn: (rows: ImportRow[]) => http.once<Operation>('/api/users/import', { rows }) }),
  };
}
