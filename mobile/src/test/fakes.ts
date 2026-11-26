// Test doubles: an in-memory TokenStorage and a scriptable fake API server.
import type { TokenStorage } from '../auth/authSession';

export function memoryStorage(initial: string | null = null) {
  let token = initial;
  const writes: string[] = [];
  const storage: TokenStorage = {
    getRefreshToken: async () => token,
    setRefreshToken: async t => {
      writes.push(t);
      token = t;
    },
    clear: async () => {
      token = null;
    },
  };
  return { storage, writes, current: () => token };
}

export interface FakeRequest {
  url: string;
  method: string;
  headers: Record<string, string>;
  body: any;
}

type Handler = (
  req: FakeRequest,
) =>
  | { status: number; body?: unknown; headers?: Record<string, string> }
  | Promise<never>;

export function fakeResponse(
  status: number,
  body?: unknown,
  headers: Record<string, string> = {},
): Response {
  const lower = Object.fromEntries(
    Object.entries(headers).map(([k, v]) => [k.toLowerCase(), v]),
  );
  return {
    status,
    ok: status >= 200 && status < 300,
    headers: { get: (name: string) => lower[name.toLowerCase()] ?? null },
    json: async () => {
      if (body === undefined) {
        throw new Error('no body');
      }
      return body;
    },
  } as unknown as Response;
}

// Routes by "METHOD /path". Records every request. Responses can be delayed to force concurrency.
export function fakeServer(routes: Record<string, Handler>, delayMs = 0) {
  const requests: FakeRequest[] = [];
  const fetchFn = async (
    url: string,
    init?: RequestInit,
  ): Promise<Response> => {
    const path = url.replace(/^https?:\/\/[^/]+/, '');
    const req: FakeRequest = {
      url: path,
      method: init?.method ?? 'GET',
      headers: (init?.headers ?? {}) as Record<string, string>,
      body: init?.body ? JSON.parse(String(init.body)) : undefined,
    };
    requests.push(req);
    if (delayMs) {
      await new Promise<void>(resolve => setTimeout(resolve, delayMs));
    }
    const handler = routes[`${req.method} ${path}`];
    if (!handler) {
      return fakeResponse(404, { title: 'Not Found' });
    }
    const result = await handler(req);
    return fakeResponse(result.status, result.body, result.headers);
  };
  const count = (key: string) =>
    requests.filter(r => `${r.method} ${r.url}` === key).length;
  return { fetchFn, requests, count };
}

export function authResponse(n: number, expiresIn = 900) {
  return {
    accessToken: `access-${n}`,
    refreshToken: `refresh-${n}`,
    expiresIn,
    user: {
      id: 'u1',
      email: 'operator.ist@demo.local',
      displayName: 'Op',
      role: 'Operator',
    },
  };
}
