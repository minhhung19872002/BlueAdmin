import {
  keepPreviousData,
  useMutation,
  useQuery,
  useQueryClient,
} from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** A BlueDrive shared space (P-DRIVE-12). Owners are BlueID people, the primary owner first. */
export const sharingLevels = [
  "ONLY_ORG",
  "EXISTING_GUESTS",
  "NEW_AND_EXISTING_GUESTS",
  "ANYONE",
] as const;
export type Sharing = (typeof sharingLevels)[number];

export interface DriveSite {
  id: string;
  name: string;
  url: string | null;
  owners: string[];
  storageUsedBytes: number;
  storageQuotaBytes: number | null;
  externalSharing: Sharing | null;
  /** The level that applies: the site's own, or the organization's when externalSharing is null. */
  effectiveExternalSharing?: Sharing | null;
  createdAt: string | null;
  lastActivityAt: string | null;
  etag: string | null;
  /** Set for a deleted site only. */
  deletedAt?: string | null;
  /** The last moment it can be restored; null while it is kept on hold. */
  restoreUntil?: string | null;
  /** The collaboration group it belongs to: owners and deletion follow the group. */
  groupId?: string | null;
}

export interface SiteOwner {
  id: string;
  displayName: string | null;
  userPrincipalName: string | null;
}

export interface Site {
  site: DriveSite;
  owners: SiteOwner[];
  /** Deleted sites only; missing from a BlueDrive that does not say. */
  deletedBy?: SiteOwner | null;
}

export interface SiteList {
  sites: Source<Site[]>;
  nextCursor: string | null;
  canEdit: boolean;
  adminCenterUrl: string | null;
}

export interface SiteChanges {
  name?: string;
  storageQuotaBytes?: number;
  externalSharing?: Sharing | null;
  owners?: string[];
}

export function useSites(search: string, cursor: string | null) {
  const qc = useQueryClient();
  const refresh = () => void qc.invalidateQueries({ queryKey: ["sites"] });
  const qs = new URLSearchParams({ top: "50" });
  if (search) qs.set("search", search);
  if (cursor) qs.set("cursor", cursor);
  return {
    list: useQuery({
      queryKey: ["sites", search, cursor],
      queryFn: ({ signal }) =>
        http.get<SiteList>(`/api/sites?${qs.toString()}`, signal),
      placeholderData: keepPreviousData,
    }),
    create: useMutation({
      mutationFn: (v: { name: string; owners: string[] }) =>
        http.post<Site>("/api/sites", v),
      onSuccess: refresh,
    }),
    update: useMutation({
      mutationFn: (v: { id: string; etag: string; changes: SiteChanges }) =>
        http.patch<Site>(
          `/api/sites/${encodeURIComponent(v.id)}`,
          v.changes,
          v.etag,
        ),
      onSuccess: refresh,
    }),
    remove: useMutation({
      mutationFn: (id: string) =>
        http.del<void>(`/api/sites/${encodeURIComponent(id)}`),
      onSuccess: refresh,
    }),
  };
}

/** Deleted sites that can still be restored. Their keys start with "sites", so a delete or a restore refreshes both lists. */
export function useDeletedSites(search: string, cursor: string | null) {
  const qc = useQueryClient();
  const qs = new URLSearchParams({ top: "50" });
  if (search) qs.set("search", search);
  if (cursor) qs.set("cursor", cursor);
  return {
    list: useQuery({
      queryKey: ["sites", "deleted", search, cursor],
      queryFn: ({ signal }) =>
        http.get<SiteList>(`/api/sites/deleted?${qs.toString()}`, signal),
      placeholderData: keepPreviousData,
    }),
    restore: useMutation({
      mutationFn: (id: string) =>
        http.post<Site>(`/api/sites/${encodeURIComponent(id)}/restore`),
      // Also after a refusal: someone else may have restored it already.
      onSettled: () => void qc.invalidateQueries({ queryKey: ["sites"] }),
    }),
    purge: useMutation({
      mutationFn: (id: string) =>
        http.post<void>(`/api/sites/${encodeURIComponent(id)}/purge`),
      // Also after a failure: BlueDrive may have finished although the answer did not come.
      onSettled: () => void qc.invalidateQueries({ queryKey: ["sites"] }),
    }),
  };
}
