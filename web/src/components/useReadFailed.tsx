import { useEffect, useRef } from 'react';
import { App, Button } from 'antd';
import { useTranslation } from 'react-i18next';
import { errorText } from './Gated';

/** For a read whose place on the page has no room for an error, such as the entries of a menu: a notice that stays until it works. */
export function useReadFailed(query: { isError: boolean; error: unknown; refetch: () => unknown }, title: string): void {
  const { t } = useTranslation();
  const { notification } = App.useApp();
  const refetch = useRef(query.refetch);
  refetch.current = query.refetch;
  const reason = query.isError ? errorText(t, query.error) : null;
  useEffect(() => {
    if (reason === null) return;
    const key = `read-failed:${title}`;
    notification.warning({
      key,
      title,
      description: reason,
      duration: 0,
      actions: (
        <Button size="small" onClick={() => void refetch.current()}>
          {t('app.retry')}
        </Button>
      ),
    });
    return () => notification.destroy(key);
  }, [reason, title, notification, t]);
}
