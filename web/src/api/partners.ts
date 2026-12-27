import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { Source } from './users';

/** Partner relationships with delegated roles, kept by BlueID (contract 1.87, B-58). */
export interface PartnerPerson {
  /** Only on the partner's side. */
  userId: string | null;
  displayName: string;
  userPrincipalName: string;
  roles: string[];
  lastSignInAt: string | null;
}

interface Relationship {
  id: string;
  name: string;
  status: 'ACTIVE' | 'ENDED' | 'EXPIRED';
  roles: string[];
  days: number;
  people: PartnerPerson[];
  acceptedAt: string;
  endsAt: string;
  endedAt: string | null;
  endedBy: 'CUSTOMER' | 'PARTNER' | 'EXPIRY' | null;
}

export interface Partner extends Relationship {
  partnerTenantId: string;
  partnerName: string;
  partnerDomain: string | null;
}

export interface Customer extends Relationship {
  customerTenantId: string;
  customerName: string;
  customerDomain: string | null;
}

export interface CustomerInvitation {
  id: string;
  name: string;
  roles: string[];
  days: number;
  status: 'PENDING' | 'EXPIRED' | 'DECLINED' | 'WITHDRAWN';
  createdAt: string;
  expiresAt: string;
}

export interface PartnerInvitation {
  name: string;
  partnerName: string;
  partnerDomain: string | null;
  roles: string[];
  days: number;
  expiresAt: string;
}

export interface Partners {
  partners: Source<Partner[]>;
  customers: Source<Customer[]>;
  invitations: Source<CustomerInvitation[]>;
  delegableRoles: Source<string[]>;
  /** Customers this admin may enter. */
  mine: string[];
  canEdit: boolean;
}

const at = (id: string) => encodeURIComponent(id);

export function usePartners() {
  return useQuery({ queryKey: ['partners'], queryFn: ({ signal }) => http.get<Partners>('/api/partners', signal) });
}

export function usePartnerAdmin() {
  const qc = useQueryClient();
  const onSuccess = () => {
    void qc.invalidateQueries({ queryKey: ['partners'] });
    void qc.invalidateQueries({ queryKey: ['roles'] });
  };
  return {
    look: useMutation({ mutationFn: (code: string) => http.post<PartnerInvitation>('/api/partners/invitations/look', { code }) }),
    accept: useMutation({ mutationFn: (v: { code: string; roles: string[]; partnerName: string }) => http.post<Partner>('/api/partners/invitations/accept', v), onSuccess }),
    decline: useMutation({ mutationFn: (v: { code: string; partnerName: string }) => http.post<void>('/api/partners/invitations/decline', v), onSuccess }),
    removeRole: useMutation({ mutationFn: (v: { id: string; role: string }) => http.del<Partner>(`/api/partners/${at(v.id)}/roles/${at(v.role)}`), onSuccess }),
    end: useMutation({ mutationFn: (id: string) => http.post<Partner>(`/api/partners/${at(id)}/end`), onSuccess }),
    invite: useMutation({ mutationFn: (v: { name: string; roles: string[]; days: number }) => http.post<{ id: string; link: string; expiresAt: string }>('/api/partners/customers/invitations', v), onSuccess }),
    withdraw: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/partners/customers/invitations/${at(id)}`), onSuccess }),
    people: useMutation({ mutationFn: (v: { id: string; people: { userId: string; roles: string[] }[] }) => http.put<Customer>(`/api/partners/customers/${at(v.id)}/people`, { people: v.people }), onSuccess }),
    endCustomer: useMutation({ mutationFn: (id: string) => http.post<Customer>(`/api/partners/customers/${at(id)}/end`), onSuccess }),
  };
}
