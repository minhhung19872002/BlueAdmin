import { useEffect, useState } from 'react';
import { Alert, Space, Switch, Typography } from 'antd';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { http } from '../api/client';
import { currentSubscription, pushSupported, subscribe, toBase64Url } from '../lib/push';

interface PushState {
  publicKey: string;
  endpoints: string[];
}

const key = ['notifications', 'push'] as const;

/** Read once per visit even with the drawer closed: the visit keeps this device's subscription alive. */
export function usePushState(enabled: boolean) {
  return useQuery({
    queryKey: key,
    queryFn: async ({ signal }) => {
      const state = await http.get<PushState>('/api/notifications/push', signal);
      const sub = await currentSubscription().catch(() => null);
      // Left by somebody else who used this browser, or no longer known to the server: end it.
      if (sub && !state.endpoints.includes(sub.endpoint)) await sub.unsubscribe().catch(() => false);
      return state;
    },
    enabled: enabled && pushSupported(),
    staleTime: Infinity,
  });
}

/** Signing out of a device also stops its notifications. Never holds the sign-out up. */
export async function stopPushOnSignOut() {
  if (!pushSupported()) return;
  const stop = async () => {
    const sub = await currentSubscription();
    if (!sub) return;
    await http.post('/api/notifications/push/remove', { endpoint: sub.endpoint });
    await sub.unsubscribe();
  };
  await Promise.race([stop().catch(() => undefined), new Promise((done) => setTimeout(done, 3000))]);
}

/** "Notifications on this device" in the bell (docs/11 M-021). Not shown where the browser cannot do it. */
export function PushToggle({ allowed }: { allowed: boolean }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const state = usePushState(allowed);
  const [endpoint, setEndpoint] = useState<string | null>(null);
  const [denied, setDenied] = useState(false);
  const known = state.data?.endpoints;

  useEffect(() => {
    if (!known) return;
    let gone = false;
    void currentSubscription()
      .then((sub) => {
        if (!gone) setEndpoint(sub && known.includes(sub.endpoint) ? sub.endpoint : null);
      })
      .catch(() => undefined);
    return () => {
      gone = true;
    };
  }, [known]);

  const toggle = useMutation({
    mutationFn: async (on: boolean) => {
      setDenied(false);
      if (!on) {
        const sub = await currentSubscription();
        if (sub) {
          await http.post('/api/notifications/push/remove', { endpoint: sub.endpoint });
          await sub.unsubscribe();
        }
        setEndpoint(null);
        qc.setQueryData<PushState>(key, (s) => s && { ...s, endpoints: s.endpoints.filter((e) => e !== sub?.endpoint) });
        return;
      }
      if ((await Notification.requestPermission()) !== 'granted') {
        setDenied(true);
        return;
      }
      const sub = await subscribe(state.data!.publicKey);
      const saved = await http.post<PushState>('/api/notifications/push', {
        endpoint: sub.endpoint,
        p256dh: toBase64Url(sub.getKey('p256dh')),
        auth: toBase64Url(sub.getKey('auth')),
      });
      qc.setQueryData(key, saved);
      setEndpoint(sub.endpoint);
    },
  });

  if (!allowed || !state.data) return null;
  const problem = denied ? t('notifications.push.denied') : toggle.isError ? t('notifications.push.failed') : null;
  return (
    <Space orientation="vertical" size={4} className="ba-full">
      <Space>
        <Switch
          checked={endpoint !== null}
          loading={toggle.isPending}
          onChange={(on) => toggle.mutate(on)}
          aria-labelledby="ba-push-label"
          aria-describedby="ba-push-help"
        />
        <Typography.Text strong id="ba-push-label">
          {t('notifications.push.label')}
        </Typography.Text>
      </Space>
      <Typography.Text type="secondary" id="ba-push-help">
        {t('notifications.push.help')}
      </Typography.Text>
      {problem && <Alert type="warning" showIcon role="alert" title={problem} />}
    </Space>
  );
}
