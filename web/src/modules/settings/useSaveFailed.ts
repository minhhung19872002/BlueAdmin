import { App, type FormInstance } from 'antd';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import { errorText } from '../../components/Gated';
import { showRefused } from '../../lib/refusedField';

/** What to do when a save fails: BlueID's policies need a recent sign-in, so that error leads to it and back; any other is shown,
 * under its field when `form` has the one the server names.
 * `keep` puts aside what was typed before leaving (useKeptForm). */
export function useSaveFailed() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  return (e: unknown, keep?: () => void, form?: FormInstance) => {
    if (e instanceof ApiError && e.code === 'reauth_required') {
      keep?.();
      window.location.assign(signInUrl(undefined, true));
    } else if (!form || !showRefused(form, t, e)) void message.error(errorText(t, e));
  };
}
