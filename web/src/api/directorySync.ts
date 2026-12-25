import { useQuery } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

/** Directory sync status (A-069): BlueID's provisioning clients and federated identity providers (contract 4.3, 4.4). */
export interface ProvisioningClient {
  id: string;
  name: string;
  kind: string;
  enabled: boolean;
  online: boolean;
  lastUsedAt: string | null;
  createdAt: string;
  lastSyncReport: Record<string, unknown> | null;
}

export interface IdentityProvider {
  id: string;
  name: string;
  type: string;
  enabled: boolean;
  jitProvisioning: boolean;
  trustMfa: boolean;
  domains: string[] | null;
  certificates: { thumbprint: string; subject: string | null; notAfter: string }[] | null;
}

export interface ConnectionProblem {
  kind: string;
  id: string;
  name: string | null;
  problem: string;
  since: string | null;
}

export interface DirectorySync {
  problems: Source<ConnectionProblem[]>;
  provisioning: Source<{ clients: ProvisioningClient[]; scimBaseUrl: string | null }>;
  federation: Source<{ providers: IdentityProvider[] }>;
}

export function useDirectorySync() {
  return useQuery({ queryKey: ['directory-sync'], queryFn: ({ signal }) => http.get<DirectorySync>('/api/health/directory-sync', signal) });
}
