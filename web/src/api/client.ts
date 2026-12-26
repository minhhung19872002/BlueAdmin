// BFF client (D1/D2): cookie session, CSRF header on writes, stable error codes (spec 0.7).
import i18n from '../i18n';
import { attachmentName } from '../lib/download';

export class ApiError extends Error {
  constructor(
    public readonly status: number,
    public readonly code: string,
    public readonly field?: string,
    public readonly details?: unknown,
  ) {
    super(code);
  }
}

function csrfToken(): string | undefined {
  return document.cookie
    .split('; ')
    .find((c) => c.startsWith('__Host-ba-csrf='))
    ?.split('=')[1];
}

export function signInUrl(returnUrl = window.location.pathname + window.location.search, reauth = false): string {
  const q = new URLSearchParams({ returnUrl });
  if (reauth) q.set('reauth', 'true');
  return `/signin?${q.toString()}`;
}

export interface RequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  ifMatch?: string;
  /** Sent twice with the same key, the server does it once. */
  requestKey?: string;
  signal?: AbortSignal;
  onHeaders?: (h: Headers) => void;
}

/** The body as JSON. A proxy in front of the server answers with a page of its own: that is an error with a code, not a broken script. */
function parseJson(text: string, res: Response): unknown {
  if (!text) return undefined;
  try {
    return JSON.parse(text) as unknown;
  } catch {
    throw new ApiError(res.status, res.ok ? 'bad_response' : `http_${res.status}`);
  }
}

/** The server's refusal as an error with its code; an ended session goes to sign in. */
function refusal(res: Response, json: unknown): ApiError {
  const err = (json ?? {}) as { code?: string; field?: string };
  const code = err.code ?? `http_${res.status}`;
  if (res.status === 401 && code === 'unauthenticated') {
    window.location.assign(signInUrl());
  }
  return new ApiError(res.status, code, err.field, json);
}

export async function api<T>(path: string, opts: RequestOptions = {}): Promise<T> {
  const method = opts.method ?? 'GET';
  // The language on screen, so server-resolved text (messages, health) matches it; English by default.
  const headers: Record<string, string> = { Accept: 'application/json', 'X-BA-Locale': i18n.language || 'en' };
  const isForm = typeof FormData !== 'undefined' && opts.body instanceof FormData;
  if (opts.body !== undefined && !isForm) headers['Content-Type'] = 'application/json';
  if (method !== 'GET') {
    const token = csrfToken();
    if (token) headers['X-BA-CSRF'] = token;
  }
  if (opts.ifMatch) headers['If-Match'] = opts.ifMatch;
  if (opts.requestKey) headers['Idempotency-Key'] = opts.requestKey;
  const res = await fetch(path, {
    method,
    headers,
    credentials: 'same-origin',
    body: opts.body === undefined ? undefined : isForm ? (opts.body as FormData) : JSON.stringify(opts.body),
    signal: opts.signal,
  });
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  const json = parseJson(text, res);
  if (!res.ok) throw refusal(res, json);
  opts.onHeaders?.(res.headers);
  return json as T;
}

/** The first entries of a list; `more`: the server has others it did not send. */
export interface Listed<T> {
  items: T[];
  more: boolean;
}

/** A file the server makes (exports). An answer that is not an attachment, such as a proxy's page, is an error and not a file. */
export async function apiFile(path: string): Promise<{ blob: Blob; name: string }> {
  const res = await fetch(path, { headers: { Accept: '*/*', 'X-BA-Locale': i18n.language || 'en' }, credentials: 'same-origin' });
  if (!res.ok) throw refusal(res, parseJson(await res.text(), res));
  const name = attachmentName(res.headers.get('Content-Disposition'));
  if (!name) throw new ApiError(res.status, 'bad_response');
  return { blob: await res.blob(), name };
}

/** Requests of `once` on their way, and the keys of those that got no answer. */
const onTheWay = new Map<string, Promise<unknown>>();
const unanswered = new Map<string, string>();

/**
 * A POST that starts or makes something. Clicked twice, it is one request; sent again after no answer came (the connection broke, a proxy
 * gave up), it carries the same key, so the server gives back what the first one made. Once answered, the same content is a new request.
 */
function once<T>(path: string, body?: unknown): Promise<T> {
  const what = `${path}\n${JSON.stringify(body) ?? ''}`;
  const running = onTheWay.get(what);
  if (running) return running as Promise<T>;
  const requestKey = unanswered.get(what) ?? crypto.randomUUID();
  unanswered.set(what, requestKey);
  const sent = api<T>(path, { method: 'POST', body, requestKey }).then(
    (answer) => {
      unanswered.delete(what);
      return answer;
    },
    (e: unknown) => {
      // Refused: nothing was made. A 5xx or no answer at all: it may have been.
      if (e instanceof ApiError && e.status >= 400 && e.status < 500) unanswered.delete(what);
      throw e;
    },
  ).finally(() => onTheWay.delete(what));
  onTheWay.set(what, sent);
  return sent;
}

/** Writes are one place so the CSRF cookie exists: the first GET to /api issues it. */
export const http = {
  get: <T>(path: string, signal?: AbortSignal) => api<T>(path, { signal }),
  list: async <T>(path: string, signal?: AbortSignal): Promise<Listed<T>> => {
    let more = false;
    const items = await api<T[]>(path, { signal, onHeaders: (h) => (more = h.get('X-BA-More') === 'true') });
    return { items, more };
  },
  post: <T>(path: string, body?: unknown) => api<T>(path, { method: 'POST', body }),
  once,
  upload: <T>(path: string, file: File) => {
    const form = new FormData();
    form.append('file', file);
    return api<T>(path, { method: 'POST', body: form });
  },
  put: <T>(path: string, body?: unknown, ifMatch?: string) => api<T>(path, { method: 'PUT', body, ifMatch }),
  patch: <T>(path: string, body: unknown, ifMatch?: string) => api<T>(path, { method: 'PATCH', body, ifMatch }),
  del: <T>(path: string) => api<T>(path, { method: 'DELETE' }),
};
