import { statusColors } from '../../ui/theme';
import {
  appendLivePosition,
  boundsOf,
  markerColor,
  trackFeatures,
  vehicleFeatures,
} from '../mapData';
import type { VehicleSummary } from '../types';

const vehicle = (overrides: Partial<VehicleSummary>): VehicleSummary => ({
  id: 'a',
  code: 'DRN-A',
  name: 'A',
  type: 'Drone',
  fleetId: 'f',
  fleetName: 'Istanbul',
  status: 'Active',
  connectivity: 'Online',
  lat: 41,
  lon: 29,
  batteryPct: 80,
  lastSeenAt: null,
  lastTelemetryAt: null,
  version: 1,
  ...overrides,
});

describe('markerColor', () => {
  it('uses the status colour while online', () => {
    expect(markerColor(vehicle({ status: 'Fault' }))).toBe(statusColors.Fault);
  });

  it('is grey when offline, whatever the status', () => {
    expect(
      markerColor(vehicle({ status: 'Fault', connectivity: 'Offline' })),
    ).toBe(statusColors.offline);
  });

  it('is grey before the first telemetry', () => {
    expect(markerColor(vehicle({ status: null }))).toBe(statusColors.offline);
  });
});

describe('vehicleFeatures', () => {
  it('creates a point per vehicle as [lon, lat] with its colour', () => {
    const { features } = vehicleFeatures([
      vehicle({ id: 'a', lat: 41.5, lon: 29.5 }),
    ]);
    expect(features).toHaveLength(1);
    expect(features[0].geometry.coordinates).toEqual([29.5, 41.5]);
    expect(features[0].properties).toEqual({
      id: 'a',
      code: 'DRN-A',
      color: statusColors.Active,
    });
  });

  it('leaves out vehicles without a position (no marker at 0, 0)', () => {
    const { features } = vehicleFeatures([
      vehicle({ id: 'a' }),
      vehicle({
        id: 'b',
        lat: null,
        lon: null,
        status: null,
        connectivity: 'Offline',
      }),
    ]);
    expect(features.map(f => f.id)).toEqual(['a']);
  });
});

describe('boundsOf', () => {
  it('is null when nothing has a position', () => {
    expect(boundsOf([{ lat: null, lon: null }])).toBeNull();
    expect(boundsOf([])).toBeNull();
  });

  it('spans all positions as [west, south, east, north]', () => {
    expect(
      boundsOf([
        { lat: 41, lon: 29 },
        { lat: 39.9, lon: 32.9 },
        { lat: null, lon: null },
      ]),
    ).toEqual([29, 39.9, 32.9, 41]);
  });

  it('pads a single point to a minimum span', () => {
    const [w, s, e, n] = boundsOf([{ lat: 41, lon: 29 }], 0.02)!;
    expect(e - w).toBeCloseTo(0.02);
    expect(n - s).toBeCloseTo(0.02);
    expect((w + e) / 2).toBeCloseTo(29);
  });
});

describe('trackFeatures', () => {
  const points = [
    { recordedAt: 't1', lat: 1, lon: 2 },
    { recordedAt: 't2', lat: 3, lon: 4 },
  ];

  it('has the track as a [lon, lat] line in order, plus the current position', () => {
    const { features } = trackFeatures(points, vehicle({ lat: 5, lon: 6 }));
    expect(features.map(f => f.geometry.type)).toEqual(['LineString', 'Point']);
    expect((features[0].geometry as GeoJSON.LineString).coordinates).toEqual([
      [2, 1],
      [4, 3],
    ]);
    expect((features[1].geometry as GeoJSON.Point).coordinates).toEqual([6, 5]);
    expect(features[1].properties).toEqual({ color: statusColors.Active });
  });

  it('draws no line from fewer than two points and no point without a position', () => {
    const { features } = trackFeatures(
      [points[0]],
      vehicle({ lat: null, lon: null }),
    );
    expect(features).toEqual([]);
  });
});

describe('appendLivePosition', () => {
  const t = (s: number) =>
    new Date(Date.UTC(2026, 10, 27, 10, 0, s)).toISOString();
  const track = [
    { recordedAt: t(0), lat: 1, lon: 1 },
    { recordedAt: t(1), lat: 2, lon: 2 },
  ];

  it('appends a newer position', () => {
    const next = appendLivePosition(
      track,
      vehicle({ lastTelemetryAt: t(2), lat: 3, lon: 3 }),
    );
    expect(next).toHaveLength(3);
    expect(next[2]).toEqual({ recordedAt: t(2), lat: 3, lon: 3 });
  });

  it('adds nothing for the same or an older telemetry time, or without a position', () => {
    expect(
      appendLivePosition(
        track,
        vehicle({ lastTelemetryAt: t(1), lat: 9, lon: 9 }),
      ),
    ).toBe(track);
    expect(
      appendLivePosition(
        track,
        vehicle({ lastTelemetryAt: t(0), lat: 9, lon: 9 }),
      ),
    ).toBe(track);
    expect(
      appendLivePosition(
        track,
        vehicle({ lastTelemetryAt: t(5), lat: null, lon: null }),
      ),
    ).toBe(track);
  });

  it('starts an empty track', () => {
    expect(
      appendLivePosition([], vehicle({ lastTelemetryAt: t(0) })),
    ).toHaveLength(1);
  });

  it('drops the oldest points beyond the cap', () => {
    const next = appendLivePosition(
      track,
      vehicle({ lastTelemetryAt: t(2), lat: 3, lon: 3 }),
      2,
    );
    expect(next.map(p => p.lat)).toEqual([2, 3]);
  });
});
