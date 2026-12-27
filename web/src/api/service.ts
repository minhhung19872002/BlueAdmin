import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';
import type { SupportAccessRequest } from './products';
import type { Source } from './users';

export interface Component {
  key: string;
  label: string | null;
  status: string;
  latencyMs: number | null;
  checkedAt: string;
}

export interface ServiceHealth {
  service: string;
  name: string | null;
  status: string;
  openIncidents: number;
  components: Component[];
  checkedAt: string | null;
}

export interface Incident {
  id: string;
  service: string;
  title: string;
  status: string;
  classification: string;
  /** Only on an opened incident, not in the lists; the same for `updates`. */
  impact: string | null;
  startAt: string;
  endAt: string | null;
  autoDetected: boolean;
  isOpen: boolean;
  lastUpdatedAt: string;
  /** Organization = the cause is in the organization's own environment. */
  origin: 'Platform' | 'Organization';
  updates: { at: string; text: string; status: string }[] | null;
  affectedTenants: string[] | null;
}

export interface Health {
  services: ServiceHealth[];
  open: Incident[];
  history: Incident[];
  generatedAt: string;
}

export interface Post {
  id: string;
  title: string;
  body: string;
  category: string;
  services: string[];
  tags: string[];
  actBy: string | null;
  publishedAt: string;
  read: boolean;
  archived: boolean;
  favorite: boolean;
  /** "Was this helpful?" (docs/11 M-285): null = not answered. */
  helpful: boolean | null;
  /** "This change isn't relevant to my organization", with a "no". */
  notRelevant: boolean;
  feedbackComment: string | null;
  updatedAt: string;
  /** "Status for your org": null when the post is not about a rollout. */
  rollout: 'Scheduled' | 'RollingOut' | 'Launched' | null;
  rolloutStartAt: string | null;
  rolloutEndAt: string | null;
  /** Only when asked for and BlueID answered. */
  relevance: 'high' | 'medium' | 'low' | null;
}

export interface DigestPrefs {
  frequency: string;
  services: string[];
  extraEmails: string[];
  incidentEmails: boolean;
  email: string | null;
  emailEnabled: boolean;
  /** Services shown on Service health and in incident emails (docs/11 M-279); empty = all. */
  healthServices: string[];
  /** Kinds of issue in incident emails (Incident, Advisory); empty = both. */
  healthKinds: string[];
  /** Incidents this admin follows (docs/11 M-280). */
  watchedIncidents: string[];
  majorUpdateEmails: boolean;
  dataPrivacyEmails: boolean;
}

export interface SupportContact {
  name: string;
  email: string;
  phone?: string | null;
  preferredLanguage?: string | null;
}

export interface SupportRequest {
  id: string;
  number: string;
  title: string;
  /** Only on an opened request, not in the lists. */
  description: string | null;
  service: string;
  kind: string;
  severity: string;
  status: string;
  contact: SupportContact;
  assignedToName: string | null;
  createdAt: string;
  updatedAt: string | null;
  responseDueAt: string | null;
  firstResponseAt: string | null;
  overdue: boolean;
  sku: string | null;
  seats: number | null;
  attachments: { id: string; fileName: string; contentType: string; size: number }[];
  messages: { id: string; authorSide: string; authorName: string | null; body: string; createdAt: string }[] | null;
  tenantId: string | null;
  tenantName: string | null;
  assignedTo: string | null;
  nudge: SupportNudge | null;
  escalation: SupportEscalation | null;
}

export type NudgeStep = 'Nudged' | 'Acknowledged' | 'Actioned';
export const nudgeReasons = ['NoUpdate', 'MoreUrgent', 'NotSolved', 'Other'] as const;

/** Where a nudge stands and everything that happened to it, oldest first (docs/11 M-188). */
export interface SupportNudge {
  status: NudgeStep;
  count: number;
  lastByName: string | null;
  lastAt: string;
  timeline: { step: NudgeStep; at: string; byName: string | null; reason: string | null; note: string | null; attachmentIds: string[] | null }[];
}

export const escalationSteps = ['Escalated', 'InProgress', 'FixPlanned', 'Completed'] as const;
export type EscalationStep = (typeof escalationSteps)[number];

/** A request that support handed to engineering: where it stands and every step, oldest first (docs/11 M-188). */
export interface SupportEscalation {
  status: EscalationStep;
  reference: string | null;
  escalatedAt: string;
  lastAt: string;
  timeline: { step: EscalationStep; at: string; byName: string | null; note: string | null }[];
}

export interface Overview {
  services: ServiceHealth[];
  openIncidents: number;
  openSupport: number;
  overdueSupport: number;
  openPurchaseRequests: number;
  tenants: Source<PlatformTenant[]>;
  platformAdminUrl: string | null;
}

/** GET /admin/v1/platform/tenants (BlueID contract 1.23, TenantDto). */
export interface PlatformTenant {
  id: string;
  name: string;
  slug?: string;
  status?: string;
  type?: string;
  domains?: string[];
  users?: number;
  dataRegion?: string;
}

export interface OperatorPost {
  id: string;
  title: Record<string, string>;
  body: Record<string, string>;
  category: string;
  services: string[];
  tags: string[];
  actBy: string | null;
  publishedAt: string;
  audience: string[] | null;
  scheduled: boolean;
  helpful: number;
  notHelpful: number;
  notRelevant: number;
  comments: string[] | null;
  rolloutStartAt: string | null;
  rolloutEndAt: string | null;
  updatedAt: string;
}

const enc = encodeURIComponent;

export const useHealth = () => useQuery({ queryKey: ['health'], queryFn: ({ signal }) => http.get<Health>('/api/health', signal), refetchInterval: 60_000 });

export const useIncident = (id: string | undefined) =>
  useQuery({ queryKey: ['incident', id], queryFn: ({ signal }) => http.get<Incident>(`/api/health/incidents/${enc(id!)}`, signal), enabled: !!id });

export function usePosts(f: { view: string; service: string; category: string; tag: string; q: string; skip: number; relevance?: string; timing?: string; sort?: string; descending?: boolean; withRelevance?: boolean; rollout?: string; from?: string; to?: string }) {
  const p = new URLSearchParams({ view: f.view, top: '50', skip: String(f.skip) });
  if (f.service) p.set('service', f.service);
  if (f.category) p.set('category', f.category);
  if (f.tag) p.set('tag', f.tag);
  if (f.q) p.set('q', f.q);
  if (f.relevance) p.set('relevance', f.relevance);
  if (f.timing) p.set('timing', f.timing);
  if (f.rollout) p.set('rollout', f.rollout);
  if (f.from) p.set('from', f.from);
  if (f.to) p.set('to', f.to);
  if (f.sort) p.set('sort', f.sort);
  if (f.descending) p.set('descending', 'true');
  if (f.withRelevance) p.set('withRelevance', 'true');
  return useQuery({
    queryKey: ['posts', f],
    queryFn: ({ signal }) => http.get<{ items: Post[]; total: number; unread: number }>(`/api/messages?${p.toString()}`, signal),
    placeholderData: keepPreviousData,
  });
}

export const usePost = (id: string | undefined) =>
  useQuery({ queryKey: ['post', id], queryFn: ({ signal }) => http.get<Post>(`/api/messages/${enc(id!)}`, signal), enabled: !!id });

export function usePostActions() {
  const qc = useQueryClient();
  return {
    state: useMutation({
      mutationFn: (b: { ids: string[]; read?: boolean; archived?: boolean; favorite?: boolean }) => http.post<void>('/api/messages/state', b),
      onSuccess: () => void qc.invalidateQueries({ queryKey: ['posts'] }),
    }),
    share: useMutation({ mutationFn: (b: { id: string; emails: string[]; note?: string; copyToMe?: boolean }) =>
        http.post<void>(`/api/messages/${enc(b.id)}/share`, { emails: b.emails, note: b.note, copyToMe: b.copyToMe ?? false }) }),
    rate: useMutation({
      mutationFn: (b: { id: string; helpful: boolean | null; notRelevant?: boolean; comment?: string }) =>
        http.put<void>(`/api/messages/${enc(b.id)}/feedback`, { helpful: b.helpful, notRelevant: b.notRelevant ?? false, comment: b.comment }),
      onSuccess: (_d, b) => {
        void qc.invalidateQueries({ queryKey: ['posts'] });
        void qc.invalidateQueries({ queryKey: ['post', b.id] });
      },
    }),
  };
}

export const useDigestPrefs = () => useQuery({ queryKey: ['digest'], queryFn: ({ signal }) => http.get<DigestPrefs>('/api/messages/prefs', signal) });

export function useSaveDigestPrefs() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (b: { frequency: string; services: string[]; extraEmails: string[]; incidentEmails: boolean; healthServices?: string[]; healthKinds?: string[]; majorUpdateEmails?: boolean; dataPrivacyEmails?: boolean }) => http.put<DigestPrefs>('/api/messages/prefs', b),
    onSuccess: (d) => qc.setQueryData(['digest'], d),
  });
}

/** Follow one incident: an email at every update (docs/11 M-280). */
export function useWatchIncident() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (b: { id: string; watch: boolean }) => http.put<DigestPrefs>(`/api/health/incidents/${enc(b.id)}/watch`, { watch: b.watch }),
    onSuccess: (d) => qc.setQueryData(['digest'], d),
  });
}

/** Support requests: the tenant's own (base /api/support/requests) or the operator desk (base /api/operator/support). */
export function supportBase(operator: boolean) {
  return operator ? '/api/operator/support' : '/api/support/requests';
}

export const useSupportList = (operator: boolean, filter: Record<string, string>) =>
  useQuery({
    queryKey: ['support', operator, filter],
    queryFn: ({ signal }) => http.list<SupportRequest>(`${supportBase(operator)}?${new URLSearchParams(filter).toString()}`, signal),
    placeholderData: keepPreviousData,
  });

export const useSupportRequest = (operator: boolean, id: string | undefined) =>
  useQuery({ queryKey: ['support-request', operator, id], queryFn: ({ signal }) => http.get<SupportRequest>(`${supportBase(operator)}/${enc(id!)}`, signal), enabled: !!id });

export function useSupportActions(operator: boolean) {
  const qc = useQueryClient();
  const refresh = (r: SupportRequest) => {
    qc.setQueryData(['support-request', operator, r.id], r);
    void qc.invalidateQueries({ queryKey: ['support', operator] });
  };
  return {
    create: useMutation({
      mutationFn: (b: { title: string; description: string; service: string; severity: string; contact: SupportContact; kind?: string }) => http.once<SupportRequest>('/api/support/requests', b),
      onSuccess: () => void qc.invalidateQueries({ queryKey: ['support', false] }),
    }),
    reply: useMutation({ mutationFn: (b: { id: string; body: string; status?: string }) => http.once<SupportRequest>(`${supportBase(operator)}/${enc(b.id)}/messages`, b), onSuccess: refresh }),
    nudge: useMutation({ mutationFn: (b: { id: string; reason: string; note?: string; attachmentIds?: string[] }) => http.once<SupportRequest>(`/api/support/requests/${enc(b.id)}/nudge`, b), onSuccess: refresh }),
    close: useMutation({ mutationFn: (id: string) => http.post<SupportRequest>(`/api/support/requests/${enc(id)}/close`), onSuccess: refresh }),
    update: useMutation({
      mutationFn: (b: { id: string; assignToMe?: boolean; unassign?: boolean; status?: string; severity?: string; nudge?: string; escalation?: { step: string; reference?: string; note?: string } }) => {
        const shown = qc.getQueryData<SupportRequest>(['support-request', operator, b.id]);
        return http.patch<SupportRequest>(`/api/operator/support/${enc(b.id)}`, b, shown?.updatedAt ?? shown?.createdAt);
      },
      onSuccess: refresh,
      // Another operator or the customer changed it: show how it is now.
      onError: (_, b) => void qc.invalidateQueries({ queryKey: ['support-request', operator, b.id] }),
    }),
    attach: useMutation({
      mutationFn: (b: { id: string; file: File }) => http.upload<{ id: string }>(`${supportBase(operator)}/${enc(b.id)}/attachments`, b.file),
      onSuccess: (_, b) => void qc.invalidateQueries({ queryKey: ['support-request', operator, b.id] }),
    }),
    session: useMutation({
      mutationFn: (b: { id: string; userId: string; reason: string; minutes: number }) => http.post<SupportSessionStart>(`/api/operator/support/${enc(b.id)}/support-session`, b),
      onSuccess: (_, b) => void qc.invalidateQueries({ queryKey: ['session-requests', b.id] }),
    }),
    startSession: useMutation({
      mutationFn: (b: { id: string; sessionRequestId: string }) => http.post<SupportSessionStart>(`/api/operator/support/${enc(b.id)}/session-requests/${enc(b.sessionRequestId)}/start`),
      onSettled: (_d, _e, b) => void qc.invalidateQueries({ queryKey: ['session-requests', b.id] }),
    }),
  };
}

/** `url` opens the session once, in this browser; without it the organization must approve `request` first (BlueID contract 1.47). */
export interface SupportSessionStart {
  url: string | null;
  endsAt: string | null;
  request: SupportAccessRequest | null;
}

export const useSessionRequests = (id: string) =>
  useQuery({ queryKey: ['session-requests', id], queryFn: ({ signal }) => http.get<Source<SupportAccessRequest[]>>(`/api/operator/support/${enc(id)}/session-requests`, signal) });

export const useSuggestions = (q: string) =>
  useQuery({ queryKey: ['suggest', q], queryFn: ({ signal }) => http.get<Post[]>(`/api/support/suggestions?q=${enc(q)}`, signal), enabled: q.trim().length >= 3 });

export const useOverview = () => useQuery({ queryKey: ['overview'], queryFn: ({ signal }) => http.get<Overview>('/api/operator/overview', signal), refetchInterval: 60_000 });

/** Another short name for an organization (BlueID contract 1.80). */
export function useRenameTenant() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (b: { id: string; slug: string }) => http.put<{ slug: string; formerSlugs: string[] | null }>(`/api/operator/tenants/${enc(b.id)}/slug`, { slug: b.slug }),
    onSuccess: () => void qc.invalidateQueries({ queryKey: ['overview'] }),
  });
}

export const useOperatorIncidents = () => useQuery({ queryKey: ['op-incidents'], queryFn: ({ signal }) => http.get<Health>('/api/operator/incidents', signal) });

export const useOperatorIncident = (id: string | null) =>
  useQuery({ queryKey: ['op-incidents', id], queryFn: ({ signal }) => http.get<Incident>(`/api/operator/incidents/${enc(id!)}`, signal), enabled: !!id });

export function useOperatorIncidentActions() {
  const qc = useQueryClient();
  const done = () => void qc.invalidateQueries({ queryKey: ['op-incidents'] });
  return {
    create: useMutation({ mutationFn: (b: unknown) => http.once<Incident>('/api/operator/incidents', b), onSuccess: done }),
    update: useMutation({ mutationFn: (b: { id: string; status: string; text: Record<string, string> }) => http.once<Incident>(`/api/operator/incidents/${enc(b.id)}/updates`, b), onSuccess: done }),
  };
}

export const useOperatorPosts = () => useQuery({ queryKey: ['op-posts'], queryFn: ({ signal }) => http.list<OperatorPost>('/api/operator/posts', signal) });

export function useOperatorPostActions() {
  const qc = useQueryClient();
  const done = () => void qc.invalidateQueries({ queryKey: ['op-posts'] });
  return {
    save: useMutation({ mutationFn: (b: { id?: string; updatedAt?: string; body: unknown }) => (b.id ? http.put<OperatorPost>(`/api/operator/posts/${enc(b.id)}`, b.body, b.updatedAt) : http.once<OperatorPost>('/api/operator/posts', b.body)), onSuccess: done }),
    remove: useMutation({ mutationFn: (id: string) => http.del<void>(`/api/operator/posts/${enc(id)}`), onSuccess: done }),
  };
}

/** The bell of the top bar (A-005): unread posts and this admin's background operations of the last week. */
export interface Notifications {
  unreadPosts: number;
  posts: Post[];
  operations: { id: string; kind: string; state: string; total: number; done: number; failed: number; createdAt: string; finishedAt: string | null }[];
}

export const useNotifications = () =>
  useQuery({ queryKey: ['notifications'], queryFn: ({ signal }) => http.get<Notifications>('/api/notifications', signal), refetchInterval: 60_000 });
