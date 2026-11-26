// Wire types of vehicles (REST snapshot and SignalR pushes share them; see backend VehicleDtos.cs).
import type { FleetRef } from '../api/types';

export type VehicleStatus =
  | 'Active'
  | 'Idle'
  | 'Charging'
  | 'Fault'
  | 'Maintenance';

export type Connectivity = 'Online' | 'Offline';

export const VEHICLE_STATUSES: VehicleStatus[] = [
  'Active',
  'Idle',
  'Charging',
  'Fault',
  'Maintenance',
];

// Viewer shape. Status, position, battery and lastTelemetryAt are null until the first telemetry.
export interface VehicleSummary {
  id: string;
  code: string;
  name: string;
  type: string;
  fleetId: string;
  fleetName: string;
  status: VehicleStatus | null;
  connectivity: Connectivity;
  lat: number | null;
  lon: number | null;
  batteryPct: number | null;
  lastSeenAt: string | null; // server receive time (ISO 8601, UTC)
  lastTelemetryAt: string | null; // vehicle time
  version: number; // incremented by every write on the server: the merge key
}

// Operator / Admin shape: the summary plus full telemetry.
export interface VehicleFull extends VehicleSummary {
  altitudeM: number | null;
  speedMps: number | null;
  headingDeg: number | null;
  extra: Record<string, unknown> | null;
}

export type Vehicle = VehicleSummary | VehicleFull;

// The keys are absent (not null) in the summary shape, so this is a reliable test.
export function isFull(vehicle: Vehicle): vehicle is VehicleFull {
  return 'altitudeM' in vehicle;
}

export interface ConnectivityChanged {
  vehicleId: string;
  connectivity: Connectivity;
  lastSeenAt: string | null;
  version: number;
}

// Sent once per connection, after the server has put it in its groups.
export interface Subscribed {
  fleets: FleetRef[];
  shape: 'summary' | 'full';
}

// GET /api/vehicles/{id}/track (Operator, Admin). Points ascending; `truncated`: the newest were kept.
export interface TrackPointDto {
  recordedAt: string;
  lat: number;
  lon: number;
  altitudeM: number | null;
  speedMps: number | null;
  headingDeg: number | null;
  batteryPct: number;
  status: VehicleStatus;
}

export interface Track {
  vehicleId: string;
  from: string;
  to: string;
  truncated: boolean;
  points: TrackPointDto[];
}

// GET /api/vehicles/{id}/events (Operator, Admin), newest first.
export interface VehicleEvent {
  id: number;
  type: 'StatusChanged' | 'WentOffline' | 'CameOnline';
  fromValue: string | null;
  toValue: string | null;
  occurredAt: string;
  receivedAt: string;
}
