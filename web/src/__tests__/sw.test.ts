import { describe, expect, it, vi } from 'vitest';
import source from '../../public/sw.js?raw';

type Handler = (event: unknown) => void;

/** Runs the real service worker file with a stand-in for its global scope. */
function load(windows: { focus: () => Promise<void>; navigate: (url: string) => Promise<void> }[] = []) {
  const handlers: Record<string, Handler> = {};
  const self = {
    addEventListener: (name: string, h: Handler) => (handlers[name] = h),
    location: { origin: 'https://admin.example' },
    registration: { showNotification: vi.fn(async () => undefined) },
    clients: { matchAll: async () => windows, openWindow: vi.fn(async () => undefined) },
  };
  // eslint-disable-next-line @typescript-eslint/no-implied-eval -- the file under test is a classic script, not a module
  new Function('self', 'caches', source)(self, {});
  const fire = async (name: string, event: object) => {
    let work: Promise<unknown> | undefined;
    handlers[name]!({ ...event, waitUntil: (p: Promise<unknown>) => (work = p) });
    await work;
  };
  return { self, fire };
}

const click = (url: string) => ({ notification: { close: vi.fn(), data: { url } } });

describe('service worker notifications', () => {
  it('shows what the server sent', async () => {
    const { self, fire } = load();
    await fire('push', { data: { json: () => ({ title: 'Message center', body: 'A new post', url: '/messages/1', tag: 'post-1' }) } });
    expect(self.registration.showNotification).toHaveBeenCalledWith(
      'Message center',
      expect.objectContaining({ body: 'A new post', tag: 'post-1', data: { url: '/messages/1' } }),
    );
  });

  it('opens the page of the notification, in the open window when there is one', async () => {
    const closed = load();
    await closed.fire('notificationclick', click('/messages/1'));
    expect(closed.self.clients.openWindow).toHaveBeenCalledWith('https://admin.example/messages/1');

    const page = { focus: vi.fn(async () => undefined), navigate: vi.fn(async () => undefined) };
    const open = load([page]);
    await open.fire('notificationclick', click('/messages/1'));
    expect(page.navigate).toHaveBeenCalledWith('https://admin.example/messages/1');
    expect(open.self.clients.openWindow).not.toHaveBeenCalled();
  });

  it('never leaves the admin center', async () => {
    const { self, fire } = load();
    await fire('notificationclick', click('https://elsewhere.example/'));
    expect(self.clients.openWindow).not.toHaveBeenCalled();
  });
});
