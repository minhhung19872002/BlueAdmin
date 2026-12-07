import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** An organisation mail contact, owned by BlueMail (P-MAIL-12). */
export interface MailContact {
  id: string;
  displayName: string;
  email: string;
  givenName: string | null;
  familyName: string | null;
  company: string | null;
  jobTitle: string | null;
  phone: string | null;
  hiddenFromDirectory: boolean;
  createdAt: string | null;
  etag: string | null;
}

export type ContactValues = Partial<
  Omit<MailContact, "id" | "createdAt" | "etag">
>;

export interface ContactList {
  contacts: Source<MailContact[]>;
  nextCursor: string | null;
  canEdit: boolean;
  adminCenterUrl: string | null;
}

export function useContacts(search: string, cursor: string | null) {
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ["contacts"] });
  const qs = new URLSearchParams({ top: "100" });
  if (search) qs.set("search", search);
  if (cursor) qs.set("cursor", cursor);
  return {
    list: useQuery({
      queryKey: ["contacts", search, cursor],
      queryFn: ({ signal }) =>
        http.get<ContactList>(`/api/contacts?${qs.toString()}`, signal),
      placeholderData: keepPreviousData,
    }),
    create: useMutation({
      mutationFn: (v: ContactValues) =>
        http.post<MailContact>("/api/contacts", v),
      onSuccess: refresh,
    }),
    update: useMutation({
      mutationFn: (v: { id: string; etag: string; changes: ContactValues }) =>
        http.patch<MailContact>(
          `/api/contacts/${encodeURIComponent(v.id)}`,
          v.changes,
          v.etag,
        ),
      onSuccess: refresh,
    }),
    remove: useMutation({
      mutationFn: (id: string) =>
        http.del<void>(`/api/contacts/${encodeURIComponent(id)}`),
      onSuccess: refresh,
    }),
  };
}
