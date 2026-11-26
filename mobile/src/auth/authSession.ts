import { ApiError, NetworkError, SessionExpiredError } from '../api/errors';
import { FetchFn, fetchWithTimeout, jsonInit } from '../api/http';
import type { AuthResponse } from '../api/types';

// Where the refresh token lives between app starts (Keychain in the app, in memory in tests).
export interface TokenStorage {
  getRefreshToken(): Promise<string | null>;
  setRefreshToken(token: string): Promise<void>;
  clear(): Promise<void>;
}

export interface AuthSessionOptions {
  storage: TokenStorage;
  getBaseUrl: () => string;
  fetchFn: FetchFn;
  now?: () => number;
  // Refresh this long before the access token expires, so a request never leaves with a token
  // that expires on the way.
  expiryMarginMs?: number;
}

// Owns the tokens. The access token is kept in memory only; the refresh token in TokenStorage.
//
// Refreshing is DE-DUPLICATED: all callers that need a new access token at the same time (parallel
// requests that got 401, SignalR's accessTokenFactory) share ONE in-flight refresh. This is not an
// optimisation: the backend treats a second use of the same refresh token as theft and revokes all
// of the user's sessions, so two parallel refreshes would log the user out everywhere.
export function createAuthSession({
  storage,
  getBaseUrl,
  fetchFn,
  now = Date.now,
  expiryMarginMs = 30_000,
}: AuthSessionOptions) {
  let accessToken: string | null = null;
  let accessTokenExpiresAt = 0;
  let inflightRefresh: Promise<string> | null = null;
  const expiredListeners = new Set<() => void>();

  const url = (path: string) => `${getBaseUrl()}${path}`;

  async function accept(response: AuthResponse): Promise<string> {
    // Persist the rotated refresh token BEFORE anyone uses the new access token: the old refresh
    // token is already revoked on the server.
    await storage.setRefreshToken(response.refreshToken);
    accessToken = response.accessToken;
    accessTokenExpiresAt = now() + response.expiresIn * 1000;
    return accessToken;
  }

  async function clearLocal(): Promise<void> {
    accessToken = null;
    accessTokenExpiresAt = 0;
    await storage.clear();
  }

  async function expire(): Promise<never> {
    await clearLocal();
    expiredListeners.forEach(listener => listener());
    throw new SessionExpiredError();
  }

  async function doRefresh(): Promise<string> {
    const refreshToken = await storage.getRefreshToken();
    if (!refreshToken) {
      return expire();
    }
    const response = await fetchWithTimeout(
      fetchFn,
      url('/api/auth/refresh'),
      jsonInit('POST', { refreshToken }),
    );
    if (response.status === 401) {
      return expire(); // revoked, expired or reused: sign in again
    }
    if (!response.ok) {
      throw await ApiError.fromResponse(response); // e.g. 5xx: keep the tokens, try again later
    }
    return accept((await response.json()) as AuthResponse);
  }

  // The single entry point for refreshing. Network errors keep the tokens (offline is not "logged out").
  function refresh(): Promise<string> {
    if (!inflightRefresh) {
      inflightRefresh = doRefresh().finally(() => {
        inflightRefresh = null;
      });
    }
    return inflightRefresh;
  }

  return {
    async login(email: string, password: string): Promise<AuthResponse> {
      const response = await fetchWithTimeout(
        fetchFn,
        url('/api/auth/login'),
        jsonInit('POST', { email, password }),
      );
      if (!response.ok) {
        throw await ApiError.fromResponse(response); // 401 bad credentials, 429 rate limited
      }
      const body = (await response.json()) as AuthResponse;
      await accept(body);
      return body;
    },

    // App start: true if a stored refresh token could be exchanged for an access token.
    async restore(): Promise<boolean> {
      if (!(await storage.getRefreshToken())) {
        return false;
      }
      try {
        await refresh();
        return true;
      } catch (error) {
        if (error instanceof SessionExpiredError) {
          return false;
        }
        throw error; // NetworkError: let the caller offer "retry"
      }
    },

    // A valid access token, refreshed (de-duplicated) if missing or about to expire.
    // Also used by SignalR's accessTokenFactory.
    getAccessToken(): Promise<string> {
      if (accessToken && now() < accessTokenExpiresAt - expiryMarginMs) {
        return Promise.resolve(accessToken);
      }
      return refresh();
    },

    // A request was rejected with 401 although it carried `rejectedToken`.
    // If another caller has refreshed in the meantime, reuse that token instead of refreshing again.
    refreshAfterUnauthorized(rejectedToken: string): Promise<string> {
      if (inflightRefresh) {
        return inflightRefresh;
      }
      if (accessToken && accessToken !== rejectedToken) {
        return Promise.resolve(accessToken);
      }
      accessToken = null;
      return refresh();
    },

    // The API still says 401 with a freshly refreshed token (e.g. the account lost its role).
    endSession(): Promise<never> {
      return expire();
    },

    async logout(): Promise<void> {
      const refreshToken = await storage.getRefreshToken();
      const token = accessToken;
      await clearLocal();
      if (refreshToken && token) {
        try {
          // Best effort: revoke on the server. Locally the user is signed out either way.
          await fetchWithTimeout(
            fetchFn,
            url('/api/auth/logout'),
            jsonInit('POST', { refreshToken }, token),
            5_000,
          );
        } catch (error) {
          if (!(error instanceof NetworkError)) {
            throw error;
          }
        }
      }
    },

    onExpired(listener: () => void): () => void {
      expiredListeners.add(listener);
      return () => expiredListeners.delete(listener);
    },
  };
}

export type AuthSession = ReturnType<typeof createAuthSession>;
