import type { ServicePlan } from './billing';
import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Capability, DirectoryUser, Operation, Source } from './users';

export interface Group {
  id: string;
  displayName: string;
  description: string | null;
  mail: string | null;
  /** The primary address, then the others; missing from a BlueID before contract 1.44. */
  addresses?: { address: string; type: string }[] | null;
  type: string;
  membership: string;
  visibility: string | null;
  /** The unit whose admins manage the group (BlueID contract 1.48). */
  orgUnitId?: string | null;
  /** Collaboration groups only: guests may be added (BlueID contract 1.84). */
  allowGuests?: boolean | null;
  /** The organization lets guests reach what is in collaboration groups (contract 1.89), whatever allowGuests says; missing means yes. */
  guestAccess?: boolean | null;
  /** Made to hold admin roles (BlueID contract 1.86). */
  isAssignableToRole?: boolean;
  dynamicRule?: string | null;
  createdAt: string | null;
}

export interface GroupMember {
  type: string;
  id: string;
  displayName: string | null;
  mail: string | null;
}

export interface GroupCapabilities {
  create: Capability;
  edit: Capability;
  delete: Capability;
  restore: Capability;
  members: Capability;
  owners: Capability;
  licenses: Capability;
}

export interface GroupList {
  groups: Source<Group[]>;
  nextCursor: string | null;
  capabilities: GroupCapabilities;
}

export interface GroupDetail {
  group: Group;
  members: Source<GroupMember[]>;
  membersNextCursor: string | null;
  owners: Source<GroupMember[]>;
  licenses: Source<string[]>;
  capabilities: GroupCapabilities;
  orgUnitName: string | null;
  /** Apps inside the group's licenses (contract 1.54). */
  licensePlans?: { sku: string; plans: ServicePlan[] | null; disabledPlans: string[] | null }[] | null;
}

export interface RoleHolder {
  assignmentId: string;
  type: string;
  id: string;
  name: string | null;
  scope: string;
  /** The group that gives this person the role. */
  via?: string | null;
}

export interface Role {
  code: string;
  displayName: string | null;
  description: string | null;
  privileged: boolean;
  permissions: string[];
  holders: Source<RoleHolder[]>;
}

export interface ProductRole {
  product: string | null;
  resource: string | null;
  resourceId: string;
  code: string;
  displayName: string | null;
  description: string | null;
  assignableTo: string[];
  holders: Source<RoleHolder[]>;
}

export interface Roles {
  roles: Role[];
  myRoles: string[];
  assign: Capability;
  scopeByOrgUnit: Capability;
  assignToGroups?: Capability;
  productRoles: Source<ProductRole[]>;
  globalAdmins: Source<RoleHolder[]>;
}

/** Admin roles and product roles through BlueID /admin/v1 (contract 1.23, B-10). */
export function useRoleAdmin() {
  const qc = useQueryClient();
  const done = () => {
    void qc.invalidateQueries({ queryKey: ['roles'] });
    void qc.invalidateQueries({ queryKey: ['user'] });
  };
  return {
    assign: useMutation({ mutationFn: (v: { role: string; userId?: string; groupId?: string }) => http.post<void>('/api/roles/assignments', v), onSuccess: done }),
    remove: useMutation({ mutationFn: (assignmentId: string) => http.del<void>(`/api/roles/assignments/${encodeURIComponent(assignmentId)}`), onSuccess: done }),
    product: useMutation({
      mutationFn: (v: { resourceId: string; role: string; userId?: string; groupId?: string; assign: boolean }) =>
        http.post<void>(v.assign ? '/api/roles/product-assignments' : '/api/roles/product-assignments/remove', { resourceId: v.resourceId, role: v.role, userId: v.userId, groupId: v.groupId }),
      onSuccess: done,
    }),
  };
}

export function useGroups(type: string, search: string, cursor: string | null, ownerless = false, roleAssignable = false) {
  const q = new URLSearchParams({ top: '50' });
  if (type) q.set('type', type);
  if (search) q.set('search', search);
  if (cursor) q.set('cursor', cursor);
  if (ownerless) q.set('ownerless', 'true');
  if (roleAssignable) q.set('roleAssignable', 'true');
  return useQuery({ queryKey: ['groups', type, search, cursor, ownerless, roleAssignable], queryFn: ({ signal }) => http.get<GroupList>(`/api/groups?${q.toString()}`, signal), placeholderData: keepPreviousData });
}

/** One group; `membersCursor` turns the page of its members, the one before stays on screen meanwhile. */
export function useGroup(id: string | null, membersCursor: string | null = null) {
  return useQuery({
    queryKey: membersCursor ? ['group', id, membersCursor] : ['group', id],
    queryFn: ({ signal }) => http.get<GroupDetail>(`/api/groups/${encodeURIComponent(id!)}${membersCursor ? `?membersCursor=${encodeURIComponent(membersCursor)}` : ''}`, signal),
    enabled: !!id,
    placeholderData: (before, query) => (query?.queryKey[1] === id ? before : undefined),
  });
}

/** What a product opened for a collaboration group (admin contract 5.4). */
export interface GroupPart {
  id: string;
  state: string | null;
  url: string | null;
  storageUsed: number | null;
}

export function useGroupParts(id: string) {
  return useQuery({
    queryKey: ['group-parts', id],
    queryFn: ({ signal }) => http.get<{ product: string; name: string; part: Source<GroupPart> }[]>(`/api/groups/${encodeURIComponent(id)}/parts`, signal),
  });
}

export function useGroupMembers() {
  const qc = useQueryClient();
  const done = (groupId: string) => void qc.invalidateQueries({ queryKey: ['group', groupId] });
  return {
    add: useMutation({
      mutationFn: (v: { groupId: string; type: string; id: string }) => http.post<void>(`/api/groups/${encodeURIComponent(v.groupId)}/members`, { type: v.type, id: v.id }),
      onSuccess: (_, v) => done(v.groupId),
    }),
    remove: useMutation({
      mutationFn: (v: { groupId: string; id: string }) => http.del<void>(`/api/groups/${encodeURIComponent(v.groupId)}/members/${encodeURIComponent(v.id)}`),
      onSuccess: (_, v) => done(v.groupId),
    }),
  };
}

export interface NewGroupBody {
  displayName: string;
  type: string;
  membership: string;
  description?: string;
  mailLocalPart?: string;
  domain?: string;
  dynamicRule?: string;
  visibility?: string;
  orgUnitId?: string;
  allowGuests?: boolean;
  isAssignableToRole?: boolean;
}

/** Units an admin of some units may add groups to. */
export function useGroupUnits(enabled: boolean) {
  return useQuery({ queryKey: ['groups', 'units'], queryFn: ({ signal }) => http.get<Source<{ id: string; parentId: string | null; name: string }[]>>('/api/groups/units', signal), enabled });
}

export interface GroupChanges {
  displayName?: string;
  description?: string;
  visibility?: string;
  dynamicRule?: string;
  allowGuests?: boolean;
  /** Both together: the group's new address. */
  mailLocalPart?: string;
  domain?: string;
}

/** Create, edit, delete, owners and group licences through BlueID /admin/v1 (contract 1.23: B-14, B-12). */
export function useGroupAdmin() {
  const qc = useQueryClient();
  const all = () => void qc.invalidateQueries({ queryKey: ['groups'] });
  const one = (id: string) => {
    all();
    void qc.invalidateQueries({ queryKey: ['group', id] });
  };
  const g = (id: string) => `/api/groups/${encodeURIComponent(id)}`;
  return {
    create: useMutation({ mutationFn: (body: NewGroupBody) => http.post<Group>('/api/groups', body), onSuccess: all }),
    update: useMutation({ mutationFn: (v: { id: string; changes: GroupChanges }) => http.patch<Group>(g(v.id), v.changes), onSuccess: (_, v) => one(v.id) }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(g(id)), onSuccess: all }),
    addAlias: useMutation({
      mutationFn: (v: { id: string; mailLocalPart: string; domain: string }) => http.post<Group>(`${g(v.id)}/aliases`, { mailLocalPart: v.mailLocalPart, domain: v.domain }),
      onSuccess: (_, v) => one(v.id),
    }),
    removeAlias: useMutation({
      mutationFn: (v: { id: string; address: string }) => http.del<void>(`${g(v.id)}/aliases/${encodeURIComponent(v.address)}`),
      onSuccess: (_, v) => one(v.id),
    }),
    addOwner: useMutation({ mutationFn: (v: { id: string; userId: string }) => http.post<void>(`${g(v.id)}/owners`, { userId: v.userId }), onSuccess: (_, v) => one(v.id) }),
    removeOwner: useMutation({ mutationFn: (v: { id: string; userId: string }) => http.del<void>(`${g(v.id)}/owners/${encodeURIComponent(v.userId)}`), onSuccess: (_, v) => one(v.id) }),
    license: useMutation({
      mutationFn: (v: { id: string; sku: string; assign: boolean; disabledPlans?: string[] }) =>
        v.assign ? http.post<string[]>(`${g(v.id)}/licenses`, { sku: v.sku, disabledPlans: v.disabledPlans }) : http.del<string[]>(`${g(v.id)}/licenses/${encodeURIComponent(v.sku)}`),
      onSuccess: (_, v) => one(v.id),
    }),
    licensePlans: useMutation({
      mutationFn: (v: { id: string; sku: string; disabledPlans: string[] }) => http.put<unknown>(`${g(v.id)}/licenses/${encodeURIComponent(v.sku)}`, { disabledPlans: v.disabledPlans }),
      onSuccess: (_, v) => one(v.id),
    }),
  };
}

export function useCreateResource() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { kind: string; userNameLocalPart: string; domain: string; displayName: string; capacity?: number; location?: string }) =>
      http.post<DirectoryUser>('/api/resources', body),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['users'] }),
  });
}

export function useRoles(enabled = true) {
  return useQuery({ queryKey: ['roles'], queryFn: ({ signal }) => http.get<Roles>('/api/roles', signal), staleTime: 300_000, enabled });
}

/** A deleted group BlueID keeps for 30 days (contract 1.25, B-19). */
export interface DeletedGroup {
  id: string;
  displayName: string;
  description: string | null;
  mail: string | null;
  type: string | null;
  deletedAt: string | null;
  restoreUntil: string | null;
}

export function useDeletedGroups() {
  const qc = useQueryClient();
  const list = useQuery({ queryKey: ['groups', 'deleted'], queryFn: ({ signal }) => http.get<Source<DeletedGroup[]>>('/api/groups/deleted', signal) });
  const refresh = () => void qc.invalidateQueries({ queryKey: ['groups'] });
  return {
    list,
    restore: useMutation({
      mutationFn: (id: string) => http.post<{ group: Group; skippedNestings: string[] }>(`/api/groups/${encodeURIComponent(id)}/restore`),
      onSuccess: refresh,
    }),
    purge: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/groups/${encodeURIComponent(id)}/permanent`), onSuccess: refresh }),
  };
}

/** Group naming and expiry kept by BlueID (contract 1.28, B-22). */
export interface GroupPolicy {
  naming: { prefix: string | null; suffix: string | null; blockedWords: string[] | null };
  expiration: {
    enabled: boolean;
    days: number;
    appliesTo: "ALL" | "GROUPS";
    groupIds: string[] | null;
    since?: string | null;
  };
}

export interface GroupExpiration {
  groupId: string;
  covered: boolean;
  expiresAt: string | null;
  renewedAt: string | null;
}

export function useGroupPolicy() {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ["group-policy"],
      queryFn: ({ signal }) =>
        http.get<{ policy: Source<GroupPolicy>; eTag: string | null; canEdit: boolean }>("/api/groups/policy", signal),
    }),
    save: useMutation({
      mutationFn: (v: { policy: GroupPolicy; eTag: string }) =>
        http.put<{ policy: Source<GroupPolicy>; eTag: string | null; canEdit: boolean }>("/api/groups/policy", v.policy, v.eTag),
      onSuccess: (d) => qc.setQueryData(["group-policy"], d),
    }),
  };
}

export function useGroupExpiration(id: string) {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ["group-expiration", id],
      queryFn: ({ signal }) => http.get<Source<GroupExpiration>>(`/api/groups/${encodeURIComponent(id)}/expiration`, signal),
    }),
    renew: useMutation({
      mutationFn: (displayName: string) =>
        http.post<GroupExpiration>(`/api/groups/${encodeURIComponent(id)}/renew`, { displayName }),
      onSuccess: () => qc.invalidateQueries({ queryKey: ["group-expiration", id] }),
    }),
  };
}

/** Ownerless group policy (docs/11 M-133): kept by BlueAdmin; "notify" emails members of the groups nobody owns. */
export interface OwnerlessPolicy {
  membersToNotify: number;
  note: string | null;
  weeks: number;
  lastNotifiedAt: string | null;
  lastGroups: number;
  canEdit: boolean;
  emailEnabled: boolean;
}

export function useOwnerlessPolicy() {
  const qc = useQueryClient();
  return {
    get: useQuery({
      queryKey: ['ownerless-policy'],
      queryFn: ({ signal }) => http.get<OwnerlessPolicy>('/api/groups/ownerless-policy', signal),
    }),
    save: useMutation({
      mutationFn: (v: { membersToNotify: number; note: string | null; weeks: number }) => http.put<OwnerlessPolicy>('/api/groups/ownerless-policy', v),
      onSuccess: (d) => qc.setQueryData(['ownerless-policy'], d),
    }),
    notify: useMutation({
      mutationFn: () => http.once<Operation>('/api/groups/ownerless-policy/notify'),
      onSuccess: () => void qc.invalidateQueries({ queryKey: ['ownerless-policy'] }),
    }),
  };
}
