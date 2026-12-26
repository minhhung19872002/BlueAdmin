import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

export interface Labeled {
  value: string;
  label: string | null;
}

export interface Principal {
  id: string;
  displayName: string | null;
}

export type AddinMode = 'AVAILABLE' | 'DEPLOYED';
export type AddinScope = 'EVERYONE' | 'SPECIFIC';

/** An add-in of the organisation, owned by BlueOffice (P-OFFICE-15). */
export interface Addin {
  id: string;
  name: string;
  description: string | null;
  publisher: string | null;
  version: string | null;
  apps: Labeled[] | null;
  permissions: Labeled[] | null;
  origins: string[] | null;
  source: string | null;
  manifestUrl: string | null;
  trusted: boolean;
  enabled: boolean;
  assignment: { mode: AddinMode; scope: AddinScope; users: Principal[] | null; groups: Principal[] | null } | null;
  installs: number | null;
  createdAt: string | null;
  updatedAt: string | null;
  etag: string | null;
}

/** A manifest file's content, or the address BlueOffice reads it from. */
export type AddinSource = { manifest: Record<string, unknown> } | { manifestUrl: string };

export interface AssignmentChoice {
  mode: AddinMode;
  scope: AddinScope;
  users: string[];
  groups: string[];
}

export interface AddinChanges {
  enabled?: boolean;
  trusted?: boolean;
  assignment?: AssignmentChoice;
}

interface AddinList {
  addins: Source<Addin[]>;
  nextCursor: string | null;
}

const one = (id: string) => `/api/addins/${encodeURIComponent(id)}`;

export function useAddins(search: string, cursor: string | null) {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ['addins'] });
  const qs = new URLSearchParams({ top: '50' });
  if (search) qs.set('search', search);
  if (cursor) qs.set('cursor', cursor);
  return {
    list: useQuery({ queryKey: ['addins', search, cursor], queryFn: ({ signal }) => http.get<AddinList>(`/api/addins?${qs.toString()}`, signal), placeholderData: keepPreviousData }),
    /** What the manifest asks for; with `of`, as a new version of that add-in. Nothing is kept. */
    check: useMutation({ mutationFn: (v: { source: AddinSource; of?: Addin }) => (v.of ? http.post<Addin>(`${one(v.of.id)}/check`, v.source, v.of.etag ?? '') : http.post<Addin>('/api/addins/check', v.source)) }),
    deploy: useMutation({ mutationFn: (v: { source: AddinSource; trusted: boolean; assignment: AssignmentChoice }) => http.post<Addin>('/api/addins', { ...v.source, trusted: v.trusted, assignment: v.assignment }), onSuccess: refresh }),
    // Also after a refusal: someone else may have changed or removed it.
    update: useMutation({ mutationFn: (v: { addin: Addin; changes: AddinChanges | AddinSource }) => http.patch<Addin>(one(v.addin.id), v.changes, v.addin.etag ?? ''), onSettled: refresh }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(one(id)), onSettled: refresh }),
  };
}
