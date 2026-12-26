import { ApiError, api, http } from '../api/client';

describe('api client', () => {
  afterEach(() => vi.restoreAllMocks());

  it('sends the CSRF cookie back as header on writes', async () => {
    document.cookie = '__Host-ba-csrf=abc123; Secure; Path=/';
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 200 }));
    await api('/api/x', { method: 'POST', body: {} });
    const init = fetchMock.mock.calls[0][1]!;
    expect((init.headers as Record<string, string>)['X-BA-CSRF']).toBe('abc123');
  });

  it('turns error bodies into stable codes', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async () => new Response(JSON.stringify({ code: 'etag_mismatch', field: 'x' }), { status: 412 }));
    await expect(api('/api/x')).rejects.toMatchObject({ status: 412, code: 'etag_mismatch', field: 'x' });
    await expect(api('/api/x')).rejects.toBeInstanceOf(ApiError);
  });
  it('tells the server the language on screen, English by default', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockResolvedValue(new Response('{}', { status: 200 }));
    await api('/api/x');
    expect((fetchMock.mock.calls[0][1]!.headers as Record<string, string>)['X-BA-Locale']).toBe('en');
  });

  it('gives a proxy page instead of JSON a code people can be told about', async () => {
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(new Response('<html>Bad gateway</html>', { status: 502 }));
    await expect(api('/api/x')).rejects.toMatchObject({ status: 502, code: 'http_502' });
    vi.spyOn(globalThis, 'fetch').mockResolvedValueOnce(new Response('<html>Sign in to the Wi-Fi</html>', { status: 200 }));
    await expect(api('/api/x')).rejects.toMatchObject({ status: 200, code: 'bad_response' });
  });

  it('sends a double click once, and what got no answer again with the same key', async () => {
    const keys: string[] = [];
    const answers = [() => Promise.reject(new TypeError('network')), () => new Response('', { status: 504 }), () => new Response('{"id":"1"}'), () => new Response('{"id":"2"}'), () => new Response('{"code":"x"}', { status: 409 }), () => new Response('{"id":"3"}')];
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (_, init) => {
      keys.push((init!.headers as Record<string, string>)['Idempotency-Key']!);
      return answers[keys.length - 1]!();
    });
    const start = () => http.once<{ id: string }>('/api/users/bulk', { action: 'block', userIds: ['a'] });
    const clicks = await Promise.allSettled([start(), start()]);
    expect(clicks.map((c) => c.status)).toEqual(['rejected', 'rejected']);
    expect(keys).toHaveLength(1);
    await expect(start()).rejects.toMatchObject({ status: 504 });
    expect((await start()).id).toBe('1');
    expect(new Set(keys).size).toBe(1);
    // Answered: asked again, it is a new one; also after a refusal.
    expect((await start()).id).toBe('2');
    await expect(start()).rejects.toMatchObject({ status: 409 });
    expect((await start()).id).toBe('3');
    expect(new Set(keys).size).toBe(4);
  });
});
