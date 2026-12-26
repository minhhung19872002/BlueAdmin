import type { Dayjs } from 'dayjs';

/** A date filter covers whole days: from the first moment of the first day to the last moment of the last one. */
export const dayRange = (from: Dayjs | null, to: Dayjs | null): { from: string | null; to: string | null } => ({
  from: from?.startOf('day').toISOString() ?? null,
  to: to?.endOf('day').toISOString() ?? null,
});
