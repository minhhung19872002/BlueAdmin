import { fireEvent, render, screen } from '@testing-library/react';
import { ApiError } from '../api/client';
import { Loaded } from '../components/Loaded';
import '../i18n';

const failed = { isError: true, error: new ApiError(500, 'http_500'), refetch: vi.fn() };

describe('Loaded', () => {
  it('never shows an empty list when the answer did not come', async () => {
    render(<Loaded query={{ ...failed, data: undefined }}>No guests yet</Loaded>);
    expect(await screen.findByRole('alert')).toBeTruthy();
    expect(screen.queryByText('No guests yet')).toBeNull();
    fireEvent.click(screen.getByRole('button'));
    expect(failed.refetch).toHaveBeenCalledOnce();
  });

  it('keeps the earlier answer under the error, and shows nothing extra when all is well', () => {
    const { rerender } = render(<Loaded query={{ ...failed, data: [] }}>rows</Loaded>);
    expect(screen.getByText('rows')).toBeTruthy();
    rerender(<Loaded query={{ ...failed, isError: false, data: [] }}>rows</Loaded>);
    expect(screen.queryByRole('alert')).toBeNull();
  });
});
