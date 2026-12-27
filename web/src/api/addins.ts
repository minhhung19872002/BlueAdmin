import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

export interface AddinPerson {
  id: string;
  displayName: string | null;
}

/** An add-in of the organization, owned by BlueOffice (P-OFFICE-15). */
export interface Addin {
  id: string;
  name: string;
  publisher: string | null;
  description: string | null;
  version: string | null;
  hosts: string[] | null;
  permissions: string[] | null;
  allowedOrigins: string[] | null;
  trusted: boolean;
  enabled: boolean;
  assignment: { mode: string; users: AddinPerson[] | null; groups: AddinPerson[] | null } | null;
  updatedAt: string | null;
  etag: string | null;
}

export interface AddinChange {
  manifest?: string;
  enabled?: boolean;
  trusted?: boolean;
  assignment?: { mode: string; users: string[]; groups: string[] };
}

export function useAddins() {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ['addins'] });
  return {
    list: useQuery({ queryKey: ['addins'], queryFn: ({ signal }) => http.get<Source<{ items: Addin[] }>>('/api/addins', signal) }),
    read: useMutation({ mutationFn: (url: string) => http.post<{ manifest: string }>('/api/addins/manifest', { url }) }),
    deploy: useMutation({ mutationFn: (v: AddinChange) => http.post<Addin>('/api/addins', v), onSuccess: refresh }),
    update: useMutation({
      mutationFn: (v: { addin: Addin; change: AddinChange }) =>
        http.patch<Addin>(`/api/addins/${encodeURIComponent(v.addin.id)}?name=${encodeURIComponent(v.addin.name)}`, v.change, v.addin.etag ?? ''),
      // Also after a refusal: someone else may have changed it in between.
      onSettled: refresh,
    }),
    remove: useMutation({
      mutationFn: (a: Addin) => http.del<void>(`/api/addins/${encodeURIComponent(a.id)}?name=${encodeURIComponent(a.name)}`),
      onSuccess: refresh,
    }),
  };
}
