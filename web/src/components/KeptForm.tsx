import { useEffect, useState, type ReactNode } from 'react';
import { Alert } from 'antd';
import { useQueryClient } from '@tanstack/react-query';
import { useTranslation } from 'react-i18next';
import { meKey, type Me } from '../api/me';
import { dropKeptForm, keepForm, readKeptForm } from '../lib/keptForm';

/**
 * Keeps what is typed in a form across the fresh sign-in its save asks for. `kept` is what comes back (used once), `notice` tells the
 * admin so above the form until `done`; `keep` is called just before leaving, without passwords, keys and tokens.
 */
export function useKeptForm<T extends object>(name: string): { kept: T | undefined; keep: (values: T, retype?: boolean) => void; done: () => void; notice: ReactNode } {
  const { t } = useTranslation();
  const client = useQueryClient();
  const owner = () => client.getQueryData<Me>(meKey)?.sub ?? '';
  const [back] = useState(() => readKeptForm<T>(name, owner()));
  const [told, setTold] = useState(false);
  useEffect(() => dropKeptForm(name), [name]);
  return {
    kept: back?.values,
    keep: (values, retype) => keepForm(name, owner(), values, retype),
    done: () => setTold(true),
    notice:
      back && !told ? (
        <Alert role="status" type="info" showIcon className="ba-gap" title={t('keptForm.back')} description={back.retype ? t('keptForm.retype') : undefined} />
      ) : null,
  };
}
