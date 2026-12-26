import { useTranslation } from 'react-i18next';
import { useMe } from '../api/me';
import { formatDate, formatDateTime } from '../lib/format';

/** Dates in the language on screen and the admin's own time zone (spec 0.7, 13.7), for pages that are not given `me`. */
export function useWhen() {
  const { i18n } = useTranslation();
  const timeZone = useMe().data?.timeZone ?? 'UTC';
  return {
    timeZone,
    day: (v: string | null | undefined) => formatDate(v, i18n.language, timeZone),
    moment: (v: string | null | undefined) => formatDateTime(v, i18n.language, timeZone),
  };
}
