import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { applyLocale } from '../i18n';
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
  /** Roles over some organizational units only (docs/11 M-146): what they allow on the people of those units. */
  units?: { name: string; unitIds: string[]; permissions: string[] }[] | null;
  /** Works in this organization for a partner (BlueID contract 1.87). */
  partner?: { name: string } | null;
}

export const meKey = ['me'] as const;

/** The language is set before anything of the page is there: its first requests already ask for texts in it. */
async function readMe(signal: AbortSignal): Promise<Me> {
  const me = await http.get<Me>('/api/me', signal);
  await applyLocale(me.locale);
  return me;
}

export function useMe() {
  return useQuery({ queryKey: meKey, queryFn: ({ signal }) => readMe(signal), staleTime: 60_000 });
}

export function useSavePrefs() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (p: Prefs) => http.put<Prefs>('/api/me/prefs', p),
    onSuccess: async (prefs) => {
      qc.setQueryData<Me>(meKey, (me) => (me ? { ...me, prefs, locale: prefs.locale ?? 'en', timeZone: prefs.timeZone ?? me.timeZone } : me));
      await applyLocale(prefs.locale ?? 'en');
    },
  });
}

/** Tenant-wide. */
export function can(me: Me | undefined, permission: string): boolean {
  return !!me?.permissions.includes(permission);
}

/** Tenant-wide, or on the people of at least one of the admin's units. */
export function canInUnits(me: Me | undefined, permission: string): boolean {
  return can(me, permission) || !!me?.units?.some((u) => u.permissions.includes(permission));
}

/** Tenant-wide, or because this person is in one of the admin's units. The server and BlueID check it again. */
export function canOnUser(me: Me | undefined, permission: string, user: { orgUnitId?: string | null }): boolean {
  return can(me, permission) || !!me?.units?.some((u) => u.permissions.includes(permission) && !!user.orgUnitId && u.unitIds.includes(user.orgUnitId));
}
