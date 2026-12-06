import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Capability, DirectoryUser, Source } from './users';

export interface Group {
  id: string;
  displayName: string;
  description: string | null;
  mail: string | null;
  type: string;
  membership: string;
  visibility: string | null;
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
  capabilities: GroupCapabilities;
}

export interface Role {
  code: string;
  privileged: boolean;
  permissions: string[];
  holders: Source<unknown>;
}

export interface Roles {
  roles: Role[];
  myRoles: string[];
  assign: Capability;
  scopeByOrgUnit: Capability;
  productRoles: Source<unknown>;
  globalAdmins: Source<unknown>;
}

export function useGroups(type: string, search: string, cursor: string | null) {
  const q = new URLSearchParams({ top: '50' });
  if (type) q.set('type', type);
  if (search) q.set('search', search);
  if (cursor) q.set('cursor', cursor);
  return useQuery({ queryKey: ['groups', type, search, cursor], queryFn: ({ signal }) => http.get<GroupList>(`/api/groups?${q.toString()}`, signal), placeholderData: keepPreviousData });
}

export function useGroup(id: string | null) {
  return useQuery({ queryKey: ['group', id], queryFn: ({ signal }) => http.get<GroupDetail>(`/api/groups/${encodeURIComponent(id!)}`, signal), enabled: !!id });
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

export function useCreateResource() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (body: { kind: string; userNameLocalPart: string; domain: string; displayName: string; capacity?: number; location?: string }) =>
      http.post<DirectoryUser>('/api/resources', body),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['users'] }),
  });
}

export function useRoles() {
  return useQuery({ queryKey: ['roles'], queryFn: ({ signal }) => http.get<Roles>('/api/roles', signal), staleTime: 300_000 });
}
