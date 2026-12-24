import { ApiError } from '../api/client';

/** A store that did not answer for a moment (503, D26) is asked again three times, one, two and four seconds apart; anything else once. */
export const retryRead = (failures: number, error: unknown): boolean =>
  failures < (error instanceof ApiError && error.status === 503 && error.code === 'temporarily_unavailable' ? 3 : 1);
