import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** Integrated apps (A-066): BlueID's enterprise apps (contract 4.5). */
export interface SamlIdp {
  entityId: string;
  ssoUrl: string;
  metadataUrl: string;
  sloUrl: string | null;
}

export interface SamlApp {
  id: string;
  name: string;
  entityId: string;
  acsUrl: string;
  assignmentRequired: boolean;
  enabled: boolean;
  assignments: number;
  launchUrl: string | null;
  sloUrl: string | null;
}

export interface OidcApp {
  id: string;
  name: string;
  clientId: string;
  assignmentRequired: boolean;
  assignments: number;
}

export interface IntegratedApps {
  apps: Source<{ idp: SamlIdp; saml: SamlApp[]; oidc: OidcApp[] }>;
  canEdit: boolean;
}

export interface AppAssignment {
  id: string;
  userId: string | null;
  userPrincipalName: string | null;
  groupId: string | null;
  groupName: string | null;
}

export interface SamlAppChange {
  name: string;
  entityId?: string | null;
  acsUrl?: string | null;
  metadataXml?: string | null;
  assignmentRequired: boolean;
  enabled: boolean;
}

const appsKey = ["apps"] as const;

export function useIntegratedApps() {
  return useQuery({
    queryKey: appsKey,
    queryFn: ({ signal }) => http.get<IntegratedApps>("/api/apps", signal),
  });
}

export function useAppAssignments(appId: string | null) {
  return useQuery({
    queryKey: ["apps", appId, "assignments"],
    queryFn: ({ signal }) =>
      http.get<Source<AppAssignment[]>>(
        `/api/apps/${encodeURIComponent(appId!)}/assignments`,
        signal,
      ),
    enabled: appId !== null,
  });
}

export function useAppMutations() {
  const qc = useQueryClient();
  const done = () => void qc.invalidateQueries({ queryKey: appsKey });
  const q = encodeURIComponent;
  return {
    saveSaml: useMutation({
      mutationFn: ({ id, app }: { id: string | null; app: SamlAppChange }) =>
        id === null
          ? http.post<SamlApp>("/api/apps/saml", app)
          : http.put<SamlApp>(`/api/apps/saml/${q(id)}`, app),
      onSuccess: done,
    }),
    deleteSaml: useMutation({
      mutationFn: ({ id, name }: { id: string; name: string }) =>
        http.del(`/api/apps/saml/${q(id)}?name=${q(name)}`),
      onSuccess: done,
    }),
    setRequired: useMutation({
      mutationFn: ({
        id,
        required,
        name,
      }: {
        id: string;
        required: boolean;
        name: string;
      }) =>
        http.put(`/api/apps/oidc/${q(id)}/assignment-required`, {
          required,
          name,
        }),
      onSuccess: done,
    }),
    assign: useMutation({
      mutationFn: ({
        appId,
        userId,
        groupId,
        name,
      }: {
        appId: string;
        userId?: string;
        groupId?: string;
        name: string;
      }) =>
        http.post<AppAssignment>(`/api/apps/${q(appId)}/assignments`, {
          userId,
          groupId,
          name,
        }),
      onSuccess: done,
    }),
    unassign: useMutation({
      mutationFn: ({ id, name }: { id: string; name: string }) =>
        http.del(`/api/apps/assignments/${q(id)}?name=${q(name)}`),
      onSuccess: done,
    }),
  };
}
