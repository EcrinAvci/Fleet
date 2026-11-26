// Keeps one SignalR connection to /hubs/vehicles while wanted (app in the foreground, signed in).
//
//   start() ─► connect ─► server joins groups ─► "Subscribed" ─► GET /api/vehicles ─► live
//                 ▲                                                    │ (pushes merged meanwhile by version)
//                 └──── backoff ◄── connection closed / start failed / snapshot failed
//
// The snapshot is fetched when Subscribed arrives, not when start() resolves: the handshake finishes
// before the server has joined the groups, so an update in between would be missed.
// Every (re)connect fetches a new snapshot, which is the resync after any gap.
//
// Our own reconnect loop (not withAutomaticReconnect): one path for every kind of close, including
// the server closing on token expiry or after a fleet change, and it never gives up while wanted.
// Each attempt uses a new connection; events of an older one are ignored (generation check).
//
// A rejected token is invisible here: with skipNegotiation the server's 401 surfaces only as a failed
// WebSocket handshake, which looks like any other outage. So after every few consecutive failed
// starts, checkSession() makes one REST call through the normal HTTP client, whose 401 -> refresh ->
// sign-out path then fixes the token (the next attempt uses the refreshed one) or ends the session.
import type {
  ConnectivityChanged,
  Subscribed,
  Vehicle,
} from '../vehicles/types';

// The part of @microsoft/signalr's HubConnection we use (a fake in the tests).
export interface HubLike {
  on(method: string, handler: (...args: any[]) => void): void;
  onclose(callback: (error?: Error) => void): void;
  start(): Promise<void>;
  stop(): Promise<void>;
}

export interface RealtimeOptions {
  createConnection(): HubLike;
  fetchSnapshot(): Promise<Vehicle[]>;
  onSnapshot(rows: Vehicle[]): void;
  onVehicleUpdated(vehicle: Vehicle): void;
  onConnectivityChanged(change: ConnectivityChanged): void;
  onLive(): void;
  onNotLive(): void;
  retryDelaysMs?: number[];
  // Called after every `checkSessionAfterFailures` consecutive failed starts. Errors are ignored.
  checkSession?: () => Promise<unknown>;
  checkSessionAfterFailures?: number;
}

export const DEFAULT_RETRY_DELAYS_MS = [1_000, 2_000, 5_000, 10_000, 30_000];

export function createRealtimeClient(options: RealtimeOptions) {
  const delays = options.retryDelaysMs ?? DEFAULT_RETRY_DELAYS_MS;
  const checkEvery = options.checkSessionAfterFailures ?? 3;
  let failedStarts = 0; // consecutive; reset once live
  let wanted = false;
  let generation = 0;
  let attempt = 0;
  let connection: HubLike | null = null;
  let timer: ReturnType<typeof setTimeout> | undefined;

  function scheduleReconnect() {
    if (!wanted || timer !== undefined) {
      return;
    }
    const delay = delays[Math.min(attempt, delays.length - 1)];
    attempt++;
    timer = setTimeout(() => {
      timer = undefined;
      if (wanted) {
        connect();
      }
    }, delay);
  }

  async function syncSnapshot(gen: number, conn: HubLike) {
    try {
      const rows = await options.fetchSnapshot();
      if (gen !== generation) {
        return;
      }
      options.onSnapshot(rows);
      attempt = 0;
      failedStarts = 0;
      options.onLive();
    } catch {
      // Without a snapshot the pushes alone could leave stale vehicles: start over.
      if (gen === generation) {
        conn.stop().catch(() => {}); // -> onclose -> reconnect
      }
    }
  }

  async function connect() {
    const gen = ++generation;
    const conn = options.createConnection();
    connection = conn;

    // Handlers have block bodies: SignalR treats a returned value as a client result.
    conn.on('Subscribed', (_: Subscribed) => {
      if (gen === generation) {
        syncSnapshot(gen, conn);
      }
    });
    conn.on('VehicleUpdated', (vehicle: Vehicle) => {
      if (gen === generation) {
        options.onVehicleUpdated(vehicle);
      }
    });
    conn.on('ConnectivityChanged', (change: ConnectivityChanged) => {
      if (gen === generation) {
        options.onConnectivityChanged(change);
      }
    });
    conn.onclose(() => {
      if (gen === generation) {
        options.onNotLive();
        scheduleReconnect();
      }
    });

    try {
      await conn.start();
    } catch {
      if (gen === generation) {
        options.onNotLive();
        failedStarts++;
        if (options.checkSession && failedStarts % checkEvery === 0) {
          options.checkSession().catch(() => {});
        }
        scheduleReconnect();
      }
    }
  }

  return {
    // Idempotent: a second start() while running does nothing.
    start() {
      if (wanted) {
        return;
      }
      wanted = true;
      attempt = 0;
      failedStarts = 0;
      connect();
    },

    // Stops for good (app in background, sign-out). Events of the stopped connection are ignored.
    async stop() {
      wanted = false;
      generation++;
      clearTimeout(timer);
      timer = undefined;
      const conn = connection;
      connection = null;
      options.onNotLive();
      await conn?.stop().catch(() => {});
    },
  };
}

export type RealtimeClient = ReturnType<typeof createRealtimeClient>;
