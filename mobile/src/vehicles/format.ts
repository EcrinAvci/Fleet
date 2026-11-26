// Pure display helpers (unit-tested): relative times and the connection banner.

// "just now", "12 s ago", "3 min ago", "2 h ago", "4 d ago". A time slightly in the future (clock skew
// between phone and server) counts as "just now".
export function relativeTime(iso: string | number | null, now: number): string {
  if (iso === null) {
    return 'never';
  }
  const then = typeof iso === 'number' ? iso : Date.parse(iso);
  if (Number.isNaN(then)) {
    return 'unknown';
  }
  const seconds = Math.floor((now - then) / 1000);
  if (seconds < 5) {
    return 'just now';
  }
  if (seconds < 60) {
    return `${seconds} s ago`;
  }
  const minutes = Math.floor(seconds / 60);
  if (minutes < 60) {
    return `${minutes} min ago`;
  }
  const hours = Math.floor(minutes / 60);
  if (hours < 24) {
    return `${hours} h ago`;
  }
  return `${Math.floor(hours / 24)} d ago`;
}

// The live connection as the store sees it.
export interface ConnectionInfo {
  live: boolean; // connected, subscribed and the snapshot applied
  notLiveSince: number; // when the current attempt to (re)connect began
  lastLiveAt: number | null; // when the last live period ended; null = never live since sign-in
}

// "Reconnecting…" covers short interruptions; after this the data is called out as stale.
export const RECONNECTING_GRACE_MS = 30_000;

export type BannerKind = 'live' | 'reconnecting' | 'offline';

export function banner(
  connection: ConnectionInfo,
  now: number,
): { kind: BannerKind; text: string } {
  if (connection.live) {
    return { kind: 'live', text: 'Live' };
  }
  if (now - connection.notLiveSince < RECONNECTING_GRACE_MS) {
    return {
      kind: 'reconnecting',
      text: connection.lastLiveAt === null ? 'Connecting…' : 'Reconnecting…',
    };
  }
  return {
    kind: 'offline',
    text:
      connection.lastLiveAt === null
        ? 'Offline – cannot reach the server'
        : `Offline – data from ${relativeTime(connection.lastLiveAt, now)}`,
  };
}
