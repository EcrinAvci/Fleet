// The hub rejects the access token (e.g. the server's signing key changed). With skipNegotiation the
// client only sees failed starts, so after a few of them the realtime client makes one REST call
// through the real HTTP client; its 401 -> refresh path then either repairs the token or ends the
// session. Real authSession + apiClient against a fake server; only the hub is a fake.
import { createApiClient } from '../../api/apiClient';
import { createAuthSession } from '../../auth/authSession';
import { authResponse, fakeServer, memoryStorage } from '../../test/fakes';
import { createRealtimeClient, HubLike } from '../realtimeClient';

// Stopped after each test even when it fails, so a still-retrying client cannot keep Jest alive.
const running: Array<{ stop(): Promise<void> }> = [];
afterEach(async () => {
  await Promise.all(running.splice(0).map(c => c.stop()));
});

const tick = () => new Promise<void>(resolve => setTimeout(resolve, 0));

async function waitFor(condition: () => boolean, timeoutMs = 2_000) {
  const end = Date.now() + timeoutMs;
  while (!condition()) {
    if (Date.now() > end) {
      throw new Error('timed out');
    }
    await tick();
  }
}

// 'handshake': the server answers the WebSocket upgrade with 401 (start() fails).
// 'closeAfterConnect': the token is valid but the user has no access: start() succeeds, then the
// server closes the connection before Subscribed.
function setup(
  refreshAccepted: boolean,
  rejectAs: 'handshake' | 'closeAfterConnect' = 'handshake',
) {
  // The server accepts only access-2: access-1 was signed with the old key.
  const server = fakeServer({
    'POST /api/auth/login': () => ({ status: 200, body: authResponse(1) }),
    'POST /api/auth/refresh': () =>
      refreshAccepted
        ? { status: 200, body: authResponse(2) }
        : { status: 401, body: { title: 'Invalid or expired refresh token.' } },
    'GET /api/me': req =>
      req.headers.Authorization === 'Bearer access-2'
        ? { status: 200, body: { id: 'u1' } }
        : { status: 401 },
  });
  const { storage } = memoryStorage();
  const session = createAuthSession({
    storage,
    getBaseUrl: () => 'http://api',
    fetchFn: server.fetchFn,
  });
  const api = createApiClient({
    session,
    getBaseUrl: () => 'http://api',
    fetchFn: server.fetchFn,
  });

  const hubTokens: string[] = [];
  let subscribed = 0;
  const client = createRealtimeClient({
    // Like SignalR's accessTokenFactory: every start asks the session for the current token.
    createConnection: (): HubLike => {
      const handlers: Record<string, (...a: any[]) => void> = {};
      let close: (() => void) | undefined;
      return {
        on: (method, handler) => {
          handlers[method] = handler;
        },
        onclose: callback => {
          close = callback;
        },
        start: async () => {
          const token = await session.getAccessToken();
          hubTokens.push(token);
          if (token !== 'access-2') {
            if (rejectAs === 'handshake') {
              throw new Error('WebSocket failed to connect'); // what a 401 looks like here
            }
            setTimeout(() => close?.(), 0); // OnConnectedAsync: no access -> Abort()
            return;
          }
          subscribed++;
          handlers.Subscribed?.({ fleets: [], shape: 'full' });
        },
        stop: async () => {},
      };
    },
    fetchSnapshot: async () => [],
    onSnapshot: () => {},
    onVehicleUpdated: () => {},
    onConnectivityChanged: () => {},
    onLive: () => {},
    onNotLive: () => {},
    retryDelaysMs: [1],
    checkSession: () => api.get('/api/me'),
    checkSessionAfterFailures: 3,
  });
  running.push(client);
  return { server, session, client, hubTokens, subscribed: () => subscribed };
}

it('repairs the token through the HTTP client after repeated hub failures', async () => {
  const { server, session, client, hubTokens, subscribed } = setup(true);
  await session.login('operator.ist@demo.local', 'pw');

  client.start();
  await waitFor(() => subscribed() === 1);
  await client.stop();

  // Three rejected attempts, then GET /api/me -> 401 -> one refresh -> the hub accepts the new token.
  expect(hubTokens).toEqual(['access-1', 'access-1', 'access-1', 'access-2']);
  expect(server.count('GET /api/me')).toBe(2); // rejected once, retried once with access-2
  expect(server.count('POST /api/auth/refresh')).toBe(1);
});

it('ends the session when the refresh token is rejected too', async () => {
  const { session, client } = setup(false);
  await session.login('operator.ist@demo.local', 'pw');
  const expired = jest.fn();
  session.onExpired(expired);

  client.start();
  await waitFor(() => expired.mock.calls.length > 0);
  await client.stop(); // in the app, sign-out unmounts the screens, which stops the client

  expect(expired).toHaveBeenCalledTimes(1);
});

it('also ends the session when the hub accepts the token but closes before Subscribed', async () => {
  const { session, client, hubTokens } = setup(false, 'closeAfterConnect');
  await session.login('operator.ist@demo.local', 'pw');
  const expired = jest.fn();
  session.onExpired(expired);

  client.start();
  await waitFor(() => expired.mock.calls.length > 0);

  expect(hubTokens).toEqual(['access-1', 'access-1', 'access-1']);
  expect(expired).toHaveBeenCalledTimes(1);
});
