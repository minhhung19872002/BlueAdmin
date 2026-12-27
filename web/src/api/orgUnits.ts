import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** BlueID organisational unit, with its full path (admin center "Administrative units", A-032). */
export interface OrgUnitRow {
  id: string;
  parentId: string | null;
  name: string;
  path: string;
}

export interface OrgUnitDetail {
  unit: OrgUnitRow;
  members: Source<
    { id: string; displayName: string; userPrincipalName: string }[]
  >;
  membersNextCursor: string | null;
  admins: Source<
    {
      assignmentId: string;
      role: string;
      userId: string;
      userPrincipalName: string | null;
      isGroup?: boolean;
    }[]
  >;
  scopableRoles: string[];
  canEdit: boolean;
  groups: Source<{ id: string; displayName: string; mail: string | null }[]>;
  moreGroups: boolean;
  /** People go in and out with the right to change people, not the one to change units. */
  canEditMembers: boolean;
  canEditGroups: boolean;
}

export function useOrgUnits() {
  return useQuery({
    queryKey: ["orgUnits"],
    queryFn: ({ signal }) =>
      http.get<{ units: Source<OrgUnitRow[]>; canEdit: boolean }>(
        "/api/org-units",
        signal,
      ),
  });
}

export function useOrgUnit(id: string | null, membersCursor: string | null = null) {
  return useQuery({
    queryKey: ["orgUnit", id, membersCursor],
    queryFn: ({ signal }) =>
      http.get<OrgUnitDetail>(
        `/api/org-units/${encodeURIComponent(id!)}${membersCursor ? `?membersCursor=${encodeURIComponent(membersCursor)}` : ""}`,
        signal,
      ),
    enabled: !!id,
    placeholderData: (before, query) => (query?.queryKey[1] === id ? before : undefined),
  });
}

export function useOrgUnitMutations() {
  const qc = useQueryClient();
  const done = () => {
    void qc.invalidateQueries({ queryKey: ["orgUnits"] });
    void qc.invalidateQueries({ queryKey: ["orgUnit"] });
  };
  const unit = (id: string) => `/api/org-units/${encodeURIComponent(id)}`;
  return {
    create: useMutation({
      mutationFn: (v: { name: string; parentId?: string | null }) =>
        http.post<OrgUnitRow>("/api/org-units", v),
      onSuccess: done,
    }),
    update: useMutation({
      mutationFn: (v: {
        id: string;
        name?: string;
        parentId?: string | null;
        moveToRoot?: boolean;
      }) =>
        http.patch<OrgUnitRow>(unit(v.id), {
          name: v.name,
          parentId: v.parentId,
          moveToRoot: v.moveToRoot,
        }),
      onSuccess: done,
    }),
    remove: useMutation({
      mutationFn: (id: string) => http.del<void>(unit(id)),
      onSuccess: done,
    }),
    members: useMutation({
      mutationFn: (v: { id: string; add?: string[]; remove?: string[] }) =>
        http.post<void>(`${unit(v.id)}/members`, {
          add: v.add,
          remove: v.remove,
        }),
      onSuccess: done,
    }),
    groups: useMutation({
      mutationFn: (v: { id: string; add?: string[]; remove?: string[] }) =>
        http.post<void>(`${unit(v.id)}/groups`, {
          add: v.add,
          remove: v.remove,
        }),
      onSettled: done,
    }),
    assignAdmin: useMutation({
      mutationFn: (v: { id: string; role: string; userId: string }) =>
        http.post<void>(`${unit(v.id)}/admins`, {
          role: v.role,
          userId: v.userId,
        }),
      onSuccess: done,
    }),
    removeAdmin: useMutation({
      mutationFn: (assignmentId: string) =>
        http.del<void>(
          `/api/roles/assignments/${encodeURIComponent(assignmentId)}`,
        ),
      onSuccess: done,
    }),
  };
}
