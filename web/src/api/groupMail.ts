import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

/** The mail side of a group, kept by BlueMail (P-MAIL-22). */
export interface GroupMail {
  id: string;
  allowExternalSenders: boolean;
  whoCanPost: string | null;
  contacts: { id: string; displayName: string | null; email: string | null }[] | null;
  otherExternalMembers: string[] | null;
  /** Null for groups that are not collaboration groups. */
  copyToMembers?: boolean | null;
  etag: string | null;
}

export function useGroupMail(id: string) {
  const qc = useQueryClient();
  const url = `/api/groups/${encodeURIComponent(id)}/mail`;
  return {
    mail: useQuery({ queryKey: ['group-mail', id], queryFn: ({ signal }) => http.get<Source<GroupMail>>(url, signal) }),
    update: useMutation({
      mutationFn: (v: { etag: string; name: string; allowExternalSenders?: boolean; copyToMembers?: boolean; contacts?: string[] }) => {
        const { etag, ...body } = v;
        return http.patch<GroupMail>(url, body, etag);
      },
      // Also after a refusal: someone else may have changed it in between.
      onSettled: () => void qc.invalidateQueries({ queryKey: ['group-mail', id] }),
    }),
  };
}
