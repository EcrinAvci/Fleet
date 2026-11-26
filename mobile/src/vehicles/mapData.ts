// Pure helpers that turn vehicles and track points into map data (unit-tested).
import { statusColors } from '../ui/theme';
import type { Vehicle } from './types';

// Status colour; grey whenever the vehicle is offline or has not sent telemetry yet.
export function markerColor(vehicle: Vehicle): string {
  if (vehicle.connectivity === 'Offline' || vehicle.status === null) {
    return statusColors.offline;
  }
  return statusColors[vehicle.status];
}

const hasPosition = (v: Vehicle): v is Vehicle & { lat: number; lon: number } =>
  v.lat !== null && v.lon !== null;

// One point per vehicle that has a position. A vehicle without telemetry gets no marker
// (never a marker at 0, 0).
export function vehicleFeatures(
  vehicles: readonly Vehicle[],
): GeoJSON.FeatureCollection<GeoJSON.Point> {
  return {
    type: 'FeatureCollection',
    features: vehicles.filter(hasPosition).map(v => ({
      type: 'Feature',
      id: v.id,
      geometry: { type: 'Point', coordinates: [v.lon, v.lat] },
      properties: { id: v.id, code: v.code, color: markerColor(v) },
    })),
  };
}

export type Bounds = [west: number, south: number, east: number, north: number];

// Bounds of the given positions, padded so that a single point still gives a usable view.
// null when there is nothing to show.
export function boundsOf(
  positions: ReadonlyArray<{ lat: number | null; lon: number | null }>,
  minSpanDegrees = 0.02,
): Bounds | null {
  const known = positions.filter(
    (p): p is { lat: number; lon: number } => p.lat !== null && p.lon !== null,
  );
  if (known.length === 0) {
    return null;
  }
  let west = Math.min(...known.map(p => p.lon));
  let east = Math.max(...known.map(p => p.lon));
  let south = Math.min(...known.map(p => p.lat));
  let north = Math.max(...known.map(p => p.lat));
  const padLon = Math.max(minSpanDegrees - (east - west), 0) / 2;
  const padLat = Math.max(minSpanDegrees - (north - south), 0) / 2;
  west -= padLon;
  east += padLon;
  south -= padLat;
  north += padLat;
  return [west, south, east, north];
}

export interface TrackPoint {
  recordedAt: string;
  lat: number;
  lon: number;
}

// The detail map's data in one source: the track as a line (needs two points) plus the vehicle's
// current position as a point. Two layers pick them apart by geometry type.
export function trackFeatures(
  points: readonly TrackPoint[],
  vehicle: Vehicle,
): GeoJSON.FeatureCollection {
  const features: GeoJSON.Feature[] = [];
  if (points.length >= 2) {
    features.push({
      type: 'Feature',
      geometry: {
        type: 'LineString',
        coordinates: points.map(p => [p.lon, p.lat]),
      },
      properties: {},
    });
  }
  if (hasPosition(vehicle)) {
    features.push({
      type: 'Feature',
      geometry: { type: 'Point', coordinates: [vehicle.lon, vehicle.lat] },
      properties: { color: markerColor(vehicle) },
    });
  }
  return { type: 'FeatureCollection', features };
}

// Same limit as the API's track endpoint.
export const MAX_TRACK_POINTS = 5_000;

// While the detail screen is open, the track grows with the live position: the vehicle's current
// position is appended if its telemetry is newer than the last point (late or repeated pushes add
// nothing). Beyond `max` points the oldest are dropped. Returns the same array when nothing changes.
export function appendLivePosition(
  points: readonly TrackPoint[],
  vehicle: Vehicle,
  max = MAX_TRACK_POINTS,
): readonly TrackPoint[] {
  if (!hasPosition(vehicle) || vehicle.lastTelemetryAt === null) {
    return points;
  }
  const last = points[points.length - 1];
  if (
    last &&
    Date.parse(vehicle.lastTelemetryAt) <= Date.parse(last.recordedAt)
  ) {
    return points;
  }
  const next = [
    ...points,
    { recordedAt: vehicle.lastTelemetryAt, lat: vehicle.lat, lon: vehicle.lon },
  ];
  return next.length > max ? next.slice(next.length - max) : next;
}
