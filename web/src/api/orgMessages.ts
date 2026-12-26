import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';

export type Texts = Partial<Record<'en' | 'vi', string>>;
export type OrgMessageStatus = 'DRAFT' | 'PENDING' | 'REJECTED' | 'SCHEDULED' | 'ACTIVE' | 'COMPLETED' | 'CANCELLED';
export const orgMessageObjectives = ['ADOPTION', 'ONBOARDING', 'SECURITY', 'SUSTAINABILITY', 'TECH_UPDATES', 'OTHER'];
export const orgMessageRepeats = [0, 1, 7, 30];
export const orgMessageStatuses: OrgMessageStatus[] = ['DRAFT', 'PENDING', 'REJECTED', 'SCHEDULED', 'ACTIVE', 'COMPLETED', 'CANCELLED'];

export interface OrgMessageInput {
  title: Texts;
  body: Texts;
  buttonText: Texts;
  buttonUrl: string | null;
  products: string[];
  groups: { id: string; name: string }[];
  startAt: string;
  endAt: string;
  urgent: boolean;
  objective: string;
  repeatDays: number;
}

export interface OrgMessage extends OrgMessageInput {
  id: string;
  status: OrgMessageStatus;
  authorName: string | null;
  createdAt: string;
  updatedAt: string;
  decidedByName: string | null;
  decidedAt: string | null;
  decisionNote: string | null;
  shown: number;
  clicked: number;
  dismissed: number;
}

export interface OrgMessages {
  messages: OrgMessage[];
  products: { product: string; showsMessages: boolean; lastReadAt: string | null }[];
  canWrite: boolean;
  canApprove: boolean;
}

export interface OrgMessageDay {
  date: string;
  product: string;
  shown: number;
  clicked: number;
  dismissed: number;
}

export type OrgMessageStep = 'submit' | 'approve' | 'reject' | 'cancel' | 'delete';

const url = '/api/reports/messages';
export const orgMessagesExportUrl = `${url}/export`;

export function useOrgMessages() {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ['org-messages'] });
  return {
    get: useQuery({ queryKey: ['org-messages'], queryFn: ({ signal }) => http.get<OrgMessages>(url, signal) }),
    save: useMutation({
      mutationFn: ({ id, value, updatedAt }: { id?: string; value: OrgMessageInput; updatedAt?: string }) => (id ? http.put<{ id: string }>(`${url}/${id}`, value, updatedAt) : http.once<{ id: string }>(url, value)),
      onSuccess: refresh,
    }),
    move: useMutation({
      mutationFn: ({ id, step, note }: { id: string; step: OrgMessageStep; note?: string }) =>
        step === 'delete' ? http.del<void>(`${url}/${id}`) : http.post<void>(`${url}/${id}/${step}`, { note: note ?? null }),
      onSettled: refresh,
    }),
  };
}

/** All messages together, one row per day of the period. */
export const useOrgMessagesActivity = (days: number) =>
  useQuery({ queryKey: ['org-messages', 'activity', days], queryFn: ({ signal }) => http.get<Omit<OrgMessageDay, 'product'>[]>(`${url}/activity?days=${days}`, signal), placeholderData: keepPreviousData });

export const useOrgMessageActivity = (id: string) =>
  useQuery({ queryKey: ['org-messages', id, 'activity'], queryFn: ({ signal }) => http.get<OrgMessageDay[]>(`${url}/${id}/activity`, signal) });
