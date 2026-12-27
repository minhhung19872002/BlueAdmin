import { act, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import '../i18n';
import { SourceState, type SourceResult } from '../components/SourceState';

const missing: SourceResult<unknown> = { state: 'NotFound', system: 'MAIL', code: 'user_not_found' };
const ago = (minutes: number) => new Date(Date.now() - minutes * 60_000).toISOString();

describe('a product that does not know someone just made', () => {
  beforeEach(() => void vi.useFakeTimers());
  afterEach(() => void vi.useRealTimers());

  it('says that it is being set up and asks again by itself', () => {
    const again = vi.fn();
    const { rerender } = render(<SourceState result={missing} systemName="BlueMail" createdAt={ago(0)} onRetry={again} />);
    expect(screen.getByRole('status').textContent).toContain('BlueMail is setting this up');
    act(() => void vi.advanceTimersByTime(11_000));
    expect(again).toHaveBeenCalledTimes(2);

    rerender(<SourceState result={{ state: 'Ok', system: 'MAIL' }} systemName="BlueMail" createdAt={ago(0)} onRetry={again} />);
    act(() => void vi.advanceTimersByTime(11_000));
    expect(again).toHaveBeenCalledTimes(2);
  });

  it('says that it is missing when it was made long ago, or nobody knows when', () => {
    const again = vi.fn();
    for (const createdAt of [ago(6), null, undefined]) {
      const { unmount } = render(<SourceState result={missing} systemName="BlueMail" createdAt={createdAt} onRetry={again} />);
      expect(screen.getByRole('status').textContent).toContain('Not found in BlueMail');
      act(() => void vi.advanceTimersByTime(11_000));
      unmount();
    }
    expect(again).not.toHaveBeenCalled();
  });
});
