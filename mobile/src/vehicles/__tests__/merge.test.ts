import {
  applyConnectivityChanged,
  applySnapshot,
  applyVehicleUpdated,
  VehicleMap,
} from '../merge';
import type { Vehicle, VehicleFull } from '../types';

const vehicle = (
  id: string,
  version: number,
  overrides: Partial<VehicleFull> = {},
): VehicleFull => ({
  id,
  code: `DRN-${id}`,
  name: `Drone ${id}`,
  type: 'Drone',
  fleetId: 'f1',
  fleetName: 'Istanbul',
  status: 'Active',
  connectivity: 'Online',
  lat: 41,
  lon: 29,
  batteryPct: 80,
  lastSeenAt: '2026-11-26T10:00:00Z',
  lastTelemetryAt: '2026-11-26T10:00:00Z',
  version,
  altitudeM: 100,
  speedMps: 10,
  headingDeg: 90,
  extra: null,
  ...overrides,
});

const map = (...vehicles: Vehicle[]): VehicleMap =>
  Object.fromEntries(vehicles.map(v => [v.id, v]));

describe('applySnapshot', () => {
  it('loads every row into an empty store', () => {
    const next = applySnapshot({}, [vehicle('a', 1), vehicle('b', 1)]);
    expect(Object.keys(next).sort()).toEqual(['a', 'b']);
  });

  it('keeps a newer push when an older snapshot row arrives after it', () => {
    // The push (version 6) was applied while the snapshot (read at version 5) was in flight.
    const current = map(vehicle('a', 6, { batteryPct: 50 }));
    const next = applySnapshot(current, [vehicle('a', 5, { batteryPct: 60 })]);
    expect(next.a.version).toBe(6);
    expect(next.a.batteryPct).toBe(50);
  });

  it('keeps an Offline push against an older Online snapshot row', () => {
    // lastTelemetryAt is the same in both: only `version` can order them.
    const current = map(vehicle('a', 8, { connectivity: 'Offline' }));
    const next = applySnapshot(current, [
      vehicle('a', 7, { connectivity: 'Online' }),
    ]);
    expect(next.a.connectivity).toBe('Offline');
  });

  it('takes a newer snapshot row', () => {
    const next = applySnapshot(map(vehicle('a', 3)), [
      vehicle('a', 4, { lat: 1 }),
    ]);
    expect(next.a.lat).toBe(1);
  });

  it('drops vehicles that are no longer in the snapshot (fleet unassigned)', () => {
    const next = applySnapshot(map(vehicle('a', 1), vehicle('b', 1)), [
      vehicle('a', 1),
    ]);
    expect(Object.keys(next)).toEqual(['a']);
  });
});

describe('applyVehicleUpdated', () => {
  it('applies a newer version', () => {
    const next = applyVehicleUpdated(
      map(vehicle('a', 1)),
      vehicle('a', 2, { batteryPct: 42 }),
    );
    expect(next.a.batteryPct).toBe(42);
  });

  it('ignores an older or equal version and returns the same object', () => {
    const current = map(vehicle('a', 5));
    expect(applyVehicleUpdated(current, vehicle('a', 4))).toBe(current);
    expect(applyVehicleUpdated(current, vehicle('a', 5))).toBe(current);
  });

  it('adds an unknown vehicle (the server only sends what the user may see)', () => {
    const current = map(vehicle('a', 1));
    const added = vehicle('new', 1, { code: 'DRN-NEW' });
    const next = applyVehicleUpdated(current, added);
    expect(next.new).toBe(added);
    expect(next.a).toBe(current.a);
  });
});

describe('applyConnectivityChanged', () => {
  it('changes only connectivity, lastSeenAt and version', () => {
    const before = vehicle('a', 3, { batteryPct: 70, status: 'Fault' });
    const next = applyConnectivityChanged(map(before), {
      vehicleId: 'a',
      connectivity: 'Offline',
      lastSeenAt: '2026-11-26T10:05:00Z',
      version: 4,
    });
    expect(next.a).toEqual({
      ...before,
      connectivity: 'Offline',
      lastSeenAt: '2026-11-26T10:05:00Z',
      version: 4,
    });
  });

  it('ignores an older change, e.g. after a newer telemetry push brought it back Online', () => {
    const current = map(vehicle('a', 10, { connectivity: 'Online' }));
    const next = applyConnectivityChanged(current, {
      vehicleId: 'a',
      connectivity: 'Offline',
      lastSeenAt: null,
      version: 9,
    });
    expect(next).toBe(current);
  });

  it('ignores unknown vehicles', () => {
    const current = map(vehicle('a', 1));
    const next = applyConnectivityChanged(current, {
      vehicleId: 'zzz',
      connectivity: 'Offline',
      lastSeenAt: null,
      version: 2,
    });
    expect(next).toBe(current);
  });
});
