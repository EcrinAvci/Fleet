import { createRealtimeClient, HubLike } from '../realtimeClient';
import type { Vehicle } from '../../vehicles/types';

// A scriptable stand-in for @microsoft/signalr's HubConnection.
class FakeHub implements HubLike {
  handlers: Record<string, (...args: any[]) => void> = {};
  closeCallback?: (error?: Error) => void;
  started = false;
  stopped = false;
  constructor(private readonly startResult: () => Promise<void>) {}
  on(method: string, handler: (...args: any[]) => void) {
    this.handlers[method] = handler;
  }
  onclose(callback: (error?: Error) => void) {
    this.closeCallback = callback;
  }
  async start() {
    await this.startResult();
    this.started = true;
  }
  async stop() {
    this.stopped = true;
    this.closeCallback?.();
  }
  emit(method: string, payload: unknown) {
    this.handlers[method]?.(payload);
  }
  serverClose() {
    this.closeCallback?.(new Error('connection lost'));
  }
}

const flush = async () => {
  for (let i = 0; i < 5; i++) {
    await Promise.resolve();
  }
};

function setup(startResults: Array<() => Promise<void>> = []) {
  const hubs: FakeHub[] = [];
  const events: string[] = [];
  let snapshot: () => Promise<Vehicle[]> = async () => [];
  const client = createRealtimeClient({
    createConnection: () => {
      const hub = new FakeHub(startResults[hubs.length] ?? (async () => {}));
      hubs.push(hub);
      return hub;
    },
    fetchSnapshot: () => {
      events.push('fetch');
      return snapshot();
    },
    onSnapshot: rows => events.push(`snapshot:${rows.length}`),
    onVehicleUpdated: v => events.push(`vehicle:${v.id}`),
    onConnectivityChanged: c => events.push(`connectivity:${c.vehicleId}`),
    onLive: () => events.push('live'),
    onNotLive: () => events.push('notLive'),
    retryDelaysMs: [1_000, 2_000, 5_000],
  });
  return {
    client,
    hubs,
    events,
    setSnapshot: (fn: () => Promise<Vehicle[]>) => {
      snapshot = fn;
    },
  };
}

const vehicleRow = { id: 'a' } as Vehicle;

beforeEach(() => jest.useFakeTimers());
afterEach(() => jest.useRealTimers());

it('fetches the snapshot when Subscribed arrives, not when start() resolves', async () => {
  const { client, hubs, events, setSnapshot } = setup();
  setSnapshot(async () => [vehicleRow]);

  client.start();
  await flush();
  expect(hubs[0].started).toBe(true);
  expect(events).toEqual([]); // connected, but no snapshot yet

  hubs[0].emit('Subscribed', { fleets: [], shape: 'full' });
  await flush();
  expect(events).toEqual(['fetch', 'snapshot:1', 'live']);
});

it('forwards pushes that arrive while the snapshot is in flight', async () => {
  const { client, hubs, events, setSnapshot } = setup();
  let release!: (rows: Vehicle[]) => void;
  setSnapshot(() => new Promise(resolve => (release = resolve)));

  client.start();
  await flush();
  hubs[0].emit('Subscribed', { fleets: [], shape: 'full' });
  hubs[0].emit('VehicleUpdated', vehicleRow);
  hubs[0].emit('ConnectivityChanged', { vehicleId: 'a' });
  release([vehicleRow]);
  await flush();

  // The store merges both by version, so the order does not matter for correctness.
  expect(events).toEqual([
    'fetch',
    'vehicle:a',
    'connectivity:a',
    'snapshot:1',
    'live',
  ]);
});

it('reconnects with a new connection after a close and resyncs from a new snapshot', async () => {
  const { client, hubs, events } = setup();
  client.start();
  await flush();
  hubs[0].emit('Subscribed', {});
  await flush();

  hubs[0].serverClose();
  expect(events.at(-1)).toBe('notLive');
  expect(hubs).toHaveLength(1);

  jest.advanceTimersByTime(1_000);
  await flush();
  expect(hubs).toHaveLength(2);
  hubs[1].emit('Subscribed', {});
  await flush();
  expect(events.filter(e => e === 'fetch')).toHaveLength(2);
  expect(events.at(-1)).toBe('live');
});

it('backs off between failed starts and resets the backoff once live', async () => {
  const fail = async () => {
    throw new Error('unreachable');
  };
  const { client, hubs } = setup([fail, fail, fail]);
  client.start();
  await flush();
  expect(hubs).toHaveLength(1);

  jest.advanceTimersByTime(999);
  await flush();
  expect(hubs).toHaveLength(1);
  jest.advanceTimersByTime(1);
  await flush();
  expect(hubs).toHaveLength(2); // after 1 s

  jest.advanceTimersByTime(2_000);
  await flush();
  expect(hubs).toHaveLength(3); // after 2 s more

  jest.advanceTimersByTime(5_000);
  await flush();
  expect(hubs).toHaveLength(4); // after 5 s more; this one succeeds
  hubs[3].emit('Subscribed', {});
  await flush();

  hubs[3].serverClose();
  jest.advanceTimersByTime(1_000); // back to the first delay
  await flush();
  expect(hubs).toHaveLength(5);
});

it('restarts the connection when the snapshot request fails', async () => {
  const { client, hubs, events, setSnapshot } = setup();
  setSnapshot(async () => {
    throw new Error('network');
  });
  client.start();
  await flush();
  hubs[0].emit('Subscribed', {});
  await flush();

  expect(hubs[0].stopped).toBe(true);
  expect(events).not.toContain('live');
  jest.advanceTimersByTime(1_000);
  await flush();
  expect(hubs).toHaveLength(2);
});

it('after stop(): no reconnect, and late events of the old connection are ignored', async () => {
  const { client, hubs, events, setSnapshot } = setup();
  let release!: (rows: Vehicle[]) => void;
  setSnapshot(() => new Promise(resolve => (release = resolve)));
  client.start();
  await flush();
  hubs[0].emit('Subscribed', {});
  await flush();

  await client.stop();
  release([vehicleRow]); // snapshot answer arrives after stop
  hubs[0].emit('VehicleUpdated', vehicleRow);
  jest.advanceTimersByTime(60_000);
  await flush();

  expect(hubs).toHaveLength(1);
  expect(events).toEqual(['fetch', 'notLive']);
});

it('start() is idempotent and works again after stop()', async () => {
  const { client, hubs } = setup();
  client.start();
  client.start();
  await flush();
  expect(hubs).toHaveLength(1);

  await client.stop();
  client.start();
  await flush();
  expect(hubs).toHaveLength(2);
});

describe('checkSession after repeated failed starts', () => {
  function setupWithCheck(results: boolean[]) {
    const hubs: FakeHub[] = [];
    const checkSession = jest.fn(async () => {});
    const client = createRealtimeClient({
      createConnection: () => {
        const ok = results[hubs.length] ?? false;
        const hub = new FakeHub(async () => {
          if (!ok) {
            throw new Error('rejected');
          }
        });
        hubs.push(hub);
        return hub;
      },
      fetchSnapshot: async () => [],
      onSnapshot: () => {},
      onVehicleUpdated: () => {},
      onConnectivityChanged: () => {},
      onLive: () => {},
      onNotLive: () => {},
      retryDelaysMs: [1_000],
      checkSession,
      checkSessionAfterFailures: 3,
    });
    const runAttempts = async (n: number) => {
      for (let i = 0; i < n; i++) {
        await flush();
        jest.advanceTimersByTime(1_000);
      }
      await flush();
    };
    return { client, hubs, checkSession, runAttempts };
  }

  it('checks the session after every third consecutive failure', async () => {
    const { client, checkSession, runAttempts } = setupWithCheck([]);
    client.start();
    await runAttempts(1); // 2 failures
    expect(checkSession).not.toHaveBeenCalled();
    await runAttempts(1); // 3
    expect(checkSession).toHaveBeenCalledTimes(1);
    await runAttempts(3); // 6
    expect(checkSession).toHaveBeenCalledTimes(2);
    await client.stop();
  });

  it('counts a connection closed before Subscribed as a failed attempt', async () => {
    // start() succeeds, but the server closes the connection at once (user without access).
    const { client, hubs, checkSession, runAttempts } = setupWithCheck([
      true,
      true,
      true,
    ]);
    client.start();
    for (let i = 0; i < 3; i++) {
      await flush();
      hubs[i].serverClose();
      await runAttempts(0);
      jest.advanceTimersByTime(1_000);
    }
    await flush();
    expect(checkSession).toHaveBeenCalledTimes(1);
    await client.stop();
  });

  it('does not count a normal interruption after going live', async () => {
    const { client, hubs, checkSession } = setupWithCheck([
      true,
      true,
      true,
      true,
    ]);
    client.start();
    for (let i = 0; i < 4; i++) {
      await flush();
      hubs[i].emit('Subscribed', {});
      await flush();
      hubs[i].serverClose();
      jest.advanceTimersByTime(1_000);
    }
    await flush();
    expect(hubs.length).toBeGreaterThanOrEqual(4);
    expect(checkSession).not.toHaveBeenCalled();
    await client.stop();
  });

  it('counts from zero again after a live period', async () => {
    // fail, fail, ok (live), then fail, fail: never 3 in a row
    const { client, hubs, checkSession, runAttempts } = setupWithCheck([
      false,
      false,
      true,
      false,
      false,
    ]);
    client.start();
    await runAttempts(2);
    hubs[2].emit('Subscribed', {});
    await flush();
    hubs[2].serverClose();
    await runAttempts(2);
    expect(hubs.length).toBeGreaterThanOrEqual(5);
    expect(checkSession).not.toHaveBeenCalled();
    await client.stop();
  });
});
