import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { http } from './client';

export interface NavItem {
  key: string;
  module: string;
  path: string;
  inSimplifiedView: boolean;
  children: NavItem[];
}

export interface HomeCard {
  key: string;
  visible: boolean;
}

export interface Prefs {
  homeLayout: HomeCard[];
  pinnedNav: string[];
  simplifiedView: boolean;
  locale: string | null;
  timeZone: string | null;
  dismissedActions: string[];
  navPinnedOnly: boolean;
  favoriteSetupSteps: string[];
}

export interface Me {
  sub: string;
  tenantId: string;
  displayName: string | null;
  email: string | null;
  userPrincipalName: string | null;
  roles: string[];
  permissions: string[];
  navigation: NavItem[];
  prefs: Prefs;
  locale: string;
  timeZone: string;
  isSupportSession: boolean;
  isTenantAdmin: boolean;
  /** Idle session timeout of the organization (A-063); null = the platform limit. */
  idleTimeoutMinutes?: number | null;
}

export const meKey = ['me'] as const;

export function useMe() {
  return useQuery({ queryKey: meKey, queryFn: ({ signal }) => http.get<Me>('/api/me', signal), staleTime: 60_000 });
}

export function useSavePrefs() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (p: Prefs) => http.put<Prefs>('/api/me/prefs', p),
    onSuccess: (prefs) => qc.setQueryData<Me>(meKey, (me) => (me ? { ...me, prefs, locale: prefs.locale ?? me.locale, timeZone: prefs.timeZone ?? me.timeZone } : me)),
  });
}

export function can(me: Me | undefined, permission: string): boolean {
  return !!me?.permissions.includes(permission);
}
