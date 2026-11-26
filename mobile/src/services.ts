// Wiring of the app's singletons: the real Keychain, AsyncStorage and fetch.
// Everything below is a plain module with injected dependencies, so it can be unit-tested without these.
import AsyncStorage from '@react-native-async-storage/async-storage';
import {
  HttpTransportType,
  HubConnectionBuilder,
  LogLevel,
} from '@microsoft/signalr';
import * as Keychain from 'react-native-keychain';
import { createApiClient } from './api/apiClient';
import { createAuthSession, TokenStorage } from './auth/authSession';

const REFRESH_TOKEN_SERVICE = 'fleetmonitor.refreshToken';
const SERVER_URL_KEY = 'fleetmonitor.serverUrl';

// Refresh token in the Android Keystore-backed Keychain (AES-GCM, no biometric prompt).
const keychainStorage: TokenStorage = {
  async getRefreshToken() {
    const credentials = await Keychain.getGenericPassword({
      service: REFRESH_TOKEN_SERVICE,
    });
    return credentials ? credentials.password : null;
  },
  async setRefreshToken(token) {
    await Keychain.setGenericPassword('refreshToken', token, {
      service: REFRESH_TOKEN_SERVICE,
      storage: Keychain.STORAGE_TYPE.AES_GCM_NO_AUTH,
    });
  },
  async clear() {
    await Keychain.resetGenericPassword({ service: REFRESH_TOKEN_SERVICE });
  },
};

// The server URL is not a secret: AsyncStorage. Kept in memory once loaded.
let baseUrl = '';
export const serverUrl = {
  get: () => baseUrl,
  async load(): Promise<string> {
    baseUrl = (await AsyncStorage.getItem(SERVER_URL_KEY)) ?? '';
    return baseUrl;
  },
  async save(url: string): Promise<void> {
    baseUrl = url;
    await AsyncStorage.setItem(SERVER_URL_KEY, url);
  },
};

const fetchFn = (url: string, init?: RequestInit) => fetch(url, init);

export const session = createAuthSession({
  storage: keychainStorage,
  getBaseUrl: serverUrl.get,
  fetchFn,
});
export const api = createApiClient({
  session,
  getBaseUrl: serverUrl.get,
  fetchFn,
});

// A new SignalR connection to the vehicle hub. The access token comes from the same session as the
// HTTP client (proactive refresh, one shared in-flight refresh); SignalR puts it in the access_token
// query string. Logging is off: the client's messages can contain that URL, and the connection state
// is shown to the user by the banner anyway.
// skipNegotiation (WebSockets only): the negotiate step builds its URL by assigning URL.pathname,
// which React Native's URL implementation does not support ("Cannot assign to property 'pathname'
// which has only a getter"). Going straight to the WebSocket avoids it without a URL polyfill.
export function createHubConnection() {
  return new HubConnectionBuilder()
    .withUrl(`${serverUrl.get()}/hubs/vehicles`, {
      accessTokenFactory: () => session.getAccessToken(),
      transport: HttpTransportType.WebSockets,
      skipNegotiation: true,
    })
    .configureLogging(LogLevel.None)
    .build();
}
