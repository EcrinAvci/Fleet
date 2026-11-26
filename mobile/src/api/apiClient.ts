import type { AuthSession } from '../auth/authSession';
import { ApiError } from './errors';
import { FetchFn, fetchWithTimeout, jsonInit } from './http';

export interface ApiClientOptions {
  session: Pick<
    AuthSession,
    'getAccessToken' | 'refreshAfterUnauthorized' | 'endSession'
  >;
  getBaseUrl: () => string;
  fetchFn: FetchFn;
}

// The one HTTP wrapper for authenticated calls: adds the access token, and on 401 refreshes once
// (through the session, so parallel 401s share one refresh) and retries once.
export function createApiClient({
  session,
  getBaseUrl,
  fetchFn,
}: ApiClientOptions) {
  async function request<T>(
    method: string,
    path: string,
    body?: unknown,
  ): Promise<T> {
    const send = (token: string) =>
      fetchWithTimeout(
        fetchFn,
        `${getBaseUrl()}${path}`,
        jsonInit(method, body, token),
      );

    const token = await session.getAccessToken();
    let response = await send(token);

    if (response.status === 401) {
      response = await send(await session.refreshAfterUnauthorized(token));
      if (response.status === 401) {
        return session.endSession(); // a brand-new token is rejected too: this session is over
      }
    }
    if (!response.ok) {
      throw await ApiError.fromResponse(response);
    }
    return response.status === 204
      ? (undefined as T)
      : ((await response.json()) as T);
  }

  return {
    get: <T>(path: string) => request<T>('GET', path),
    post: <T>(path: string, body?: unknown) => request<T>('POST', path, body),
    put: <T>(path: string, body?: unknown) => request<T>('PUT', path, body),
  };
}

export type ApiClient = ReturnType<typeof createApiClient>;
