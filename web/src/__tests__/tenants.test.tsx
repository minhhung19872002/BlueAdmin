import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen } from '@testing-library/react';
import { TenantList } from '../modules/operator/Tenants';
import '../i18n';

it('names organizations, and keeps the id of one it does not know', async () => {
  const body = { tenants: { ok: true, state: 'Ok', system: 'ID', value: [{ id: 't1', name: 'Contoso', slug: 'contoso' }] } };
  vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response(JSON.stringify(body), { status: 200 }));
  render(
    <QueryClientProvider client={new QueryClient()}>
      <TenantList ids={['t1', 't2']} />
    </QueryClientProvider>,
  );
  expect(await screen.findByText('Contoso, t2')).toBeTruthy();
});
