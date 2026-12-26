import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { App } from 'antd';
import { ExportButton } from '../components/ExportButton';
import { attachmentName } from '../lib/download';
import i18n from '../i18n';

const href = '/api/users/export?view=all';
let answer: () => Promise<Response>;
let saved: { name: string; href: string }[];
let blobs: Blob[];

beforeAll(() => {
  window.matchMedia = ((media: string) => ({ media, matches: false, addListener() {}, removeListener() {}, addEventListener() {}, removeEventListener() {} })) as unknown as typeof window.matchMedia;
});
beforeEach(async () => {
  await i18n.changeLanguage('en');
  saved = [];
  blobs = [];
  URL.createObjectURL = (b) => {
    blobs.push(b as Blob);
    return 'blob:test';
  };
  URL.revokeObjectURL = () => {};
  vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
    saved.push({ name: this.download, href: this.href });
  });
  vi.spyOn(globalThis, 'fetch').mockImplementation(() => answer());
});
afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
});

const show = () => {
  render(<App><ExportButton href={href}>Export users</ExportButton></App>);
  return screen.getByRole('link', { name: /Export users/ });
};
const refuse = (status: number, body: string) => () => Promise.resolve(new Response(body, { status }));

describe('ExportButton', () => {
  it('saves the file under the name the server gave, once, and shows that it is busy', async () => {
    let finish!: (r: Response) => void;
    answer = () => new Promise((r) => { finish = r; });
    const link = show();
    expect(link.getAttribute('href')).toBe(href);
    expect(fireEvent.click(link)).toBe(false); // the browser does not follow the link
    await waitFor(() => expect(link.getAttribute('aria-busy')).toBe('true'));
    fireEvent.click(link);
    expect(fetch).toHaveBeenCalledTimes(1);
    expect(vi.mocked(fetch).mock.calls[0][0]).toBe(href);
    finish(new Response('a,b', { headers: { 'Content-Disposition': "attachment; filename=x.csv; filename*=UTF-8''ng%C6%B0%E1%BB%9Di.csv" } }));
    await waitFor(() => expect(saved).toEqual([{ name: 'người.csv', href: 'blob:test' }]));
    expect(blobs[0].size).toBe(3);
    await waitFor(() => expect(link.getAttribute('aria-busy')).toBe('false'));
  });

  it.each([
    [400, '{"code":"export_too_many_rows"}', /There are too many rows for one file/],
    [403, '{"code":"forbidden"}', /You don't have permission/],
    [502, '<html>Bad gateway</html>', /BlueAdmin does not answer right now/],
    [200, '<html>A page</html>', /cannot read/],
  ])('says why when the server answers %i with %s, and saves nothing', async (status, body, text) => {
    answer = refuse(status, body);
    const link = show();
    fireEvent.click(link);
    expect(await screen.findByText(text)).toBeTruthy();
    expect(saved).toEqual([]);
    await waitFor(() => expect(link.getAttribute('aria-busy')).toBe('false'));
  });

  it('says so when the network is gone', async () => {
    answer = () => Promise.reject(new TypeError('Failed to fetch'));
    fireEvent.click(show());
    expect(await screen.findByText('The network is not available.')).toBeTruthy();
  });

  it('goes to sign in when the session ended', async () => {
    const assign = vi.fn();
    vi.stubGlobal('location', { pathname: '/users', search: '?view=all', assign });
    answer = refuse(401, '{"code":"unauthenticated"}');
    fireEvent.click(show());
    await waitFor(() => expect(assign).toHaveBeenCalledWith('/signin?returnUrl=%2Fusers%3Fview%3Dall'));
  });

  it('leaves a click with a modifier key to the browser', () => {
    expect(fireEvent.click(show(), { ctrlKey: true })).toBe(true);
    expect(fetch).not.toHaveBeenCalled();
  });
});

describe('attachmentName', () => {
  it.each([
    ['attachment; filename=users-all-20260102.csv', 'users-all-20260102.csv'],
    ['attachment; filename="a; \\"b\\".csv"', 'a; "b".csv'],
    ["attachment; filename=\"_.csv\"; filename*=UTF-8''nh%C3%B3m.csv", 'nhóm.csv'],
    ["attachment; filename=ok.csv; filename*=UTF-8''%E0%A4%A", 'ok.csv'],
    ['attachment', undefined],
    [null, undefined],
  ])('%s', (header, name) => expect(attachmentName(header)).toBe(name));
});
