import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { http } from "./client";
import type { Source } from "./users";

/** Integrated apps (A-066): BlueID's enterprise apps (contract 4.5). */
export interface SamlIdp {
  entityId: string;
  ssoUrl: string;
  metadataUrl: string;
  sloUrl: string | null;
  certificates:
    { thumbprint: string; notAfter: string; active: boolean }[] | null;
}

/** SCIM push to the app (contract 4.4); the token is write-only and never comes back. */
export interface OutboundProvisioning {
  targetUrl: string | null;
  enabled: boolean;
  lastRunAt: string | null;
}

export interface AppCertificate {
  thumbprint: string;
  subject: string | null;
  notAfter: string;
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
  provisioning: OutboundProvisioning | null;
  signingCertificate: AppCertificate | null;
  encryptionCertificate: AppCertificate | null;
  encryptionMethod: string | null;
}

export interface OidcApp {
  id: string;
  name: string;
  clientId: string;
  assignmentRequired: boolean;
  assignments: number;
  provisioning: OutboundProvisioning | null;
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
  /** Null keeps, "" removes (contract 4.5). */
  sloUrl?: string | null;
  signingCertificate?: string | null;
  encryptionCertificate?: string | null;
  encryptionMethod?: string | null;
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
    setProvisioning: useMutation({
      mutationFn: ({
        appId,
        ...body
      }: {
        appId: string;
        targetUrl: string;
        token?: string;
        enabled: boolean;
        name: string;
      }) => http.put(`/api/apps/${q(appId)}/provisioning`, body),
      onSuccess: done,
    }),
    removeProvisioning: useMutation({
      mutationFn: ({ appId, name }: { appId: string; name: string }) =>
        http.del(`/api/apps/${q(appId)}/provisioning?name=${q(name)}`),
      onSuccess: done,
    }),
    rotateCertificate: useMutation({
      mutationFn: () => http.post("/api/apps/saml-certificate/rotate", {}),
      onSuccess: done,
    }),
    unassign: useMutation({
      mutationFn: ({ id, name }: { id: string; name: string }) =>
        http.del(`/api/apps/assignments/${q(id)}?name=${q(name)}`),
      onSuccess: done,
    }),
  };
}

/** Permissions granted to apps (userId null = for the whole organization) and other publishers' apps added (BlueID 1.18). */
export interface AppConsent {
  id: string;
  applicationId: string;
  application: string;
  userId: string | null;
  userPrincipalName: string | null;
  scopes: string[];
  grantedAt: string;
}

export interface ExternalApp {
  applicationId: string;
  clientId: string;
  name: string;
  publisher: string | null;
  addedAt: string;
}

export interface AppPermissions {
  consents: Source<AppConsent[]>;
  external: Source<ExternalApp[]>;
  canEdit: boolean;
}

const permissionsKey = ["apps", "permissions"] as const;

export function useAppPermissions() {
  return useQuery({ queryKey: permissionsKey, queryFn: ({ signal }) => http.get<AppPermissions>("/api/apps/permissions", signal) });
}

export function useAppPermissionMutations() {
  const qc = useQueryClient();
  const done = () => void qc.invalidateQueries({ queryKey: permissionsKey });
  const q = encodeURIComponent;
  return {
    addExternal: useMutation({ mutationFn: (clientId: string) => http.post<ExternalApp>("/api/apps/external", { clientId }), onSuccess: done }),
    removeExternal: useMutation({ mutationFn: ({ id, name }: { id: string; name: string }) => http.del(`/api/apps/external/${q(id)}?name=${q(name)}`), onSuccess: done }),
    grant: useMutation({
      mutationFn: (b: { applicationId: string; scopes: string[]; name: string }) => http.post<AppConsent>("/api/apps/consents", b),
      onSuccess: done,
    }),
    revoke: useMutation({ mutationFn: ({ id, name }: { id: string; name: string }) => http.del(`/api/apps/consents/${q(id)}?name=${q(name)}`), onSuccess: done }),
  };
}

/** Admin consent requests (A-066 "Requested apps", BlueID 1.33, B-28). */
export type ConsentRequestStatus = "PENDING" | "APPROVED" | "DENIED";

export interface ConsentRequest {
  id: string;
  applicationId: string;
  application: string;
  publisher: string | null;
  scopes: string[];
  requestedBy: { userId: string; userPrincipalName: string | null };
  reason: string | null;
  requestedAt: string;
  status: ConsentRequestStatus;
  decidedAt: string | null;
  decidedBy: string | null;
  decisionReason: string | null;
}

export interface ConsentRequests {
  requests: Source<ConsentRequest[]>;
  canEdit: boolean;
}

const consentRequestsKey = ["apps", "consent-requests"];

export function useConsentRequests(status: ConsentRequestStatus | "ALL") {
  const query = status === "ALL" ? "" : `?status=${status}`;
  return useQuery({
    queryKey: [...consentRequestsKey, status],
    queryFn: ({ signal }) => http.get<ConsentRequests>(`/api/apps/consent-requests${query}`, signal),
  });
}

export function useConsentRequestMutations() {
  const qc = useQueryClient();
  // A decision changes the organization's consents too (approve = organization-wide consent).
  const done = () => {
    void qc.invalidateQueries({ queryKey: consentRequestsKey });
    void qc.invalidateQueries({ queryKey: permissionsKey });
  };
  const q = encodeURIComponent;
  return {
    approve: useMutation({
      mutationFn: (r: ConsentRequest) => http.post<ConsentRequest>(`/api/apps/consent-requests/${q(r.id)}/approve`, { application: r.application }),
      onSuccess: done,
    }),
    deny: useMutation({
      mutationFn: ({ request, reason }: { request: ConsentRequest; reason?: string }) =>
        http.post<ConsentRequest>(`/api/apps/consent-requests/${q(request.id)}/deny`, { reason: reason || null, application: request.application }),
      onSuccess: done,
    }),
  };
}

/** Apps blocked for the whole organization (A-066 "Blocked apps", BlueID 1.34, B-29). */
export interface BlockedApp {
  applicationId: string;
  application: string;
  publisher: string | null;
  blockedAt: string;
  blockedBy: string | null;
  reason: string | null;
}

export interface BlockedApps {
  apps: Source<BlockedApp[]>;
  canEdit: boolean;
}

const blockedKey = ["apps", "blocked"] as const;

export function useBlockedApps() {
  return useQuery({ queryKey: blockedKey, queryFn: ({ signal }) => http.get<BlockedApps>("/api/apps/blocked", signal) });
}

export function useBlockedAppMutations() {
  const qc = useQueryClient();
  const done = () => void qc.invalidateQueries({ queryKey: blockedKey });
  const q = encodeURIComponent;
  return {
    block: useMutation({
      mutationFn: (b: { applicationId: string; name: string; reason?: string }) =>
        http.post<BlockedApp>("/api/apps/blocked", { applicationId: b.applicationId, name: b.name, reason: b.reason || null }),
      onSuccess: done,
    }),
    unblock: useMutation({
      mutationFn: ({ applicationId, name }: { applicationId: string; name: string }) => http.del(`/api/apps/blocked/${q(applicationId)}?name=${q(name)}`),
      onSuccess: done,
    }),
  };
}
