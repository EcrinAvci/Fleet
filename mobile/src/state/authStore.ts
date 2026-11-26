import { create } from 'zustand';
import { ApiError, NetworkError, SessionExpiredError } from '../api/errors';
import type { Me } from '../api/types';
import { api, serverUrl, session } from '../services';

type Status = 'starting' | 'unreachable' | 'signedOut' | 'signedIn';

interface AuthState {
  status: Status;
  me: Me | null;
  serverUrl: string;
  message: string | null; // shown on the login / startup screen
  start(): Promise<void>;
  signIn(url: string, email: string, password: string): Promise<void>;
  signOut(): Promise<void>;
}

export function describeError(error: unknown): string {
  if (error instanceof ApiError) {
    if (error.status === 429 && error.retryAfterSeconds) {
      return `Too many attempts. Try again in ${error.retryAfterSeconds} s.`;
    }
    return error.problem.title ?? error.message;
  }
  if (error instanceof NetworkError || error instanceof SessionExpiredError) {
    return error.message;
  }
  return 'Something went wrong.';
}

export const useAuthStore = create<AuthState>((set, get) => ({
  status: 'starting',
  me: null,
  serverUrl: '',
  message: null,

  // App start: restore the session from the Keychain if there is one.
  async start() {
    set({
      status: 'starting',
      message: null,
      serverUrl: await serverUrl.load(),
    });
    try {
      if (!get().serverUrl || !(await session.restore())) {
        set({ status: 'signedOut' });
        return;
      }
      set({ status: 'signedIn', me: await api.get<Me>('/api/me') });
    } catch (error) {
      if (error instanceof NetworkError) {
        set({ status: 'unreachable', message: error.message }); // keep the tokens; offer retry
      } else {
        set({ status: 'signedOut', message: describeError(error) });
      }
    }
  },

  // `url` is already normalised (normalizeServerUrl) by the login screen.
  async signIn(url, email, password) {
    await serverUrl.save(url);
    set({ serverUrl: url, message: null });
    await session.login(email.trim(), password);
    set({ status: 'signedIn', me: await api.get<Me>('/api/me') });
  },

  async signOut() {
    await session.logout();
    set({ status: 'signedOut', me: null, message: null });
  },
}));

// The refresh token was rejected (revoked, expired, reused): back to the login screen.
session.onExpired(() => {
  useAuthStore.setState({
    status: 'signedOut',
    me: null,
    message: new SessionExpiredError().message,
  });
});
