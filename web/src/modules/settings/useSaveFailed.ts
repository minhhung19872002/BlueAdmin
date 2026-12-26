import { App } from 'antd';
import { useTranslation } from 'react-i18next';
import { ApiError, signInUrl } from '../../api/client';
import { errorText } from '../../components/Gated';

/** What to do when a save fails: BlueID's policies need a recent sign-in, so that error leads to it and back; any other is shown. */
export function useSaveFailed() {
  const { t } = useTranslation();
  const { message } = App.useApp();
  return (e: unknown) => {
    if (e instanceof ApiError && e.code === 'reauth_required') window.location.assign(signInUrl(undefined, true));
    else void message.error(errorText(t, e));
  };
}
