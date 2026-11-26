import { createApiClient } from '../../api/apiClient';
import { NetworkError, SessionExpiredError } from '../../api/errors';
import {
  authResponse,
  FakeRequest,
  fakeServer,
  memoryStorage,
} from '../../test/fakes';
import { createAuthSession } from '../authSession';

const BASE = 'http://192.168.1.20:8080';

// Behaves like the real backend: every refresh token works ONCE (rotation), and only the newest
// access token is accepted. Presenting a used refresh token is "reuse".
function backend({ delayMs = 20 } = {}) {
  const state = {
    generation: 1,
    acceptedAccess: null as string | null,
    reuseAttempts: 0,
    rejectAll: false,
  };
  const server = fakeServer(
    {
      'POST /api/auth/refresh': (req: FakeRequest) => {
        if (req.body.refreshToken !== `refresh-${state.generation}`) {
          state.reuseAttempts += 1;
          return {
            status: 401,
            body: { title: 'Invalid or expired refresh token.' },
          };
        }
        state.generation += 1;
        state.acceptedAccess = `access-${state.generation}`;
        return { status: 200, body: authResponse(state.generation) };
      },
      'GET /api/me': (req: FakeRequest) =>
        !state.rejectAll &&
        req.headers.Authorization === `Bearer ${state.acceptedAccess}`
          ? { status: 200, body: { id: 'u1' } }
          : { status: 401 },
    },
    delayMs,
  );
  return { ...server, state };
}

function setup(
  server: ReturnType<typeof backend>,
  storedRefreshToken: string | null = 'refresh-1',
  now = () => Date.now(),
) {
  const store = memoryStorage(storedRefreshToken);
  const session = createAuthSession({
    storage: store.storage,
    getBaseUrl: () => BASE,
    fetchFn: server.fetchFn,
    now,
  });
  const api = createApiClient({
    session,
    getBaseUrl: () => BASE,
    fetchFn: server.fetchFn,
  });
  return { store, session, api };
}

describe('refresh de-duplication', () => {
  it('shares one refresh between concurrent callers that need a token', async () => {
    const server = backend();
    const { session } = setup(server);

    const tokens = await Promise.all(
      [1, 2, 3, 4, 5].map(() => session.getAccessToken()),
    );

    expect(server.count('POST /api/auth/refresh')).toBe(1);
    expect(new Set(tokens)).toEqual(new Set(['access-2']));
    expect(server.state.reuseAttempts).toBe(0);
  });

  it('refreshes once when five parallel requests all get 401, then retries each with the new token', async () => {
    const server = backend();
    const { session, api } = setup(server);
    await session.getAccessToken(); // access-2
    server.state.acceptedAccess = null; // the server stops accepting access-2 (e.g. it expired)

    const results = await Promise.all(
      [1, 2, 3, 4, 5].map(() => api.get<{ id: string }>('/api/me')),
    );

    expect(results.map(r => r.id)).toEqual(['u1', 'u1', 'u1', 'u1', 'u1']);
    expect(server.count('POST /api/auth/refresh')).toBe(2); // the initial one + exactly one for the 401s
    expect(server.state.reuseAttempts).toBe(0); // the session would have been revoked otherwise
    const retries = server.requests.filter(
      r => r.url === '/api/me' && r.headers.Authorization === 'Bearer access-3',
    );
    expect(retries).toHaveLength(5);
  });

  it('does not refresh again for a 401 that arrives after someone else already refreshed', async () => {
    const server = backend();
    const { session } = setup(server);
    await session.getAccessToken(); // access-2
    server.state.acceptedAccess = null;
    await session.refreshAfterUnauthorized('access-2'); // access-3

    // A slow request that left with access-2 now comes back with 401.
    const token = await session.refreshAfterUnauthorized('access-2');

    expect(token).toBe('access-3');
    expect(server.count('POST /api/auth/refresh')).toBe(2);
  });

  it('stores the rotated refresh token before the new access token is handed out', async () => {
    const server = backend();
    const { session, store } = setup(server);

    const token = await session.getAccessToken();

    expect(token).toBe('access-2');
    expect(store.current()).toBe('refresh-2'); // already persisted when the caller gets the token
    expect(store.writes).toEqual(['refresh-2']);
  });
});

describe('session end and failures', () => {
  it('rejects every waiting caller, clears the token and notifies once when the refresh token is rejected', async () => {
    const server = backend();
    const { session, store } = setup(server, 'refresh-stolen-and-used');
    const expired = jest.fn();
    session.onExpired(expired);

    const results = await Promise.allSettled(
      [1, 2, 3].map(() => session.getAccessToken()),
    );

    expect(
      results.every(
        r => r.status === 'rejected' && r.reason instanceof SessionExpiredError,
      ),
    ).toBe(true);
    expect(server.count('POST /api/auth/refresh')).toBe(1);
    expect(store.current()).toBeNull();
    expect(expired).toHaveBeenCalledTimes(1);
  });

  it('keeps the refresh token when the server is unreachable (offline is not signed out)', async () => {
    const store = memoryStorage('refresh-1');
    const session = createAuthSession({
      storage: store.storage,
      getBaseUrl: () => BASE,
      fetchFn: async () => {
        throw new TypeError('Network request failed');
      },
    });

    await expect(session.getAccessToken()).rejects.toBeInstanceOf(NetworkError);
    expect(store.current()).toBe('refresh-1');
  });

  it('ends the session when the API still answers 401 with a freshly refreshed token', async () => {
    const server = backend();
    const { session, api, store } = setup(server);
    await session.getAccessToken();
    server.state.rejectAll = true; // every token is refused, even a fresh one (e.g. the user lost its role)

    await expect(api.get('/api/me')).rejects.toBeInstanceOf(
      SessionExpiredError,
    );
    expect(store.current()).toBeNull();
  });

  it('refreshes ahead of expiry, not on every call', async () => {
    let clock = 1_000_000;
    const server = backend();
    const { session } = setup(server, 'refresh-1', () => clock);
    await session.getAccessToken(); // expiresIn 900 s

    clock += 860_000; // 40 s left: still outside the 30 s margin
    await session.getAccessToken();
    expect(server.count('POST /api/auth/refresh')).toBe(1);

    clock += 20_000; // 20 s left: inside the margin
    await expect(session.getAccessToken()).resolves.toBe('access-3');
    expect(server.count('POST /api/auth/refresh')).toBe(2);
  });

  it('restore() reports whether a stored session could be resumed', async () => {
    expect(await setup(backend(), null).session.restore()).toBe(false);
    expect(await setup(backend(), 'refresh-1').session.restore()).toBe(true);
    expect(await setup(backend(), 'refresh-revoked').session.restore()).toBe(
      false,
    );
  });

  it('logout clears the local session even if the server cannot be reached', async () => {
    const server = backend();
    const { session, store } = setup(server);
    await session.getAccessToken();
    const offline = createAuthSession({
      storage: store.storage,
      getBaseUrl: () => BASE,
      fetchFn: async () => {
        throw new TypeError('Network request failed');
      },
    });

    await offline.logout();

    expect(store.current()).toBeNull();
  });
});
