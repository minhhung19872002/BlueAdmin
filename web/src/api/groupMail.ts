import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

export interface GroupMailContact {
  id: string;
  displayName: string;
  email: string;
}

/** What BlueMail keeps about a group with an email address (P-MAIL-22). */
export interface GroupMail {
  id: string;
  name: string | null;
  email: string | null;
  allowExternalSenders: boolean;
  /** Read only: ANYONE, DOMAIN, MEMBERS or MANAGERS. */
  whoCanPost: string | null;
  moderated: boolean;
  contacts: GroupMailContact[] | null;
  otherExternalMembers: string[] | null;
  etag: string | null;
}

export function useGroupMail(id: string) {
  const qc = useQueryClient();
  const path = `/api/groups/${encodeURIComponent(id)}/mail`;
  const queryKey = ['group-mail', id];
  return {
    mail: useQuery({ queryKey, queryFn: ({ signal }) => http.get<Source<GroupMail>>(path, signal) }),
    save: useMutation({
      mutationFn: (v: { etag: string; allowExternalSenders?: boolean; contacts?: string[] }) =>
        http.patch<GroupMail>(path, { allowExternalSenders: v.allowExternalSenders, contacts: v.contacts }, v.etag),
      // Also after a refusal: someone else may have changed it.
      onSettled: () => qc.invalidateQueries({ queryKey }),
    }),
  };
}
