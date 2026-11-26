// The one merge rule, for snapshot rows and pushes alike: an incoming vehicle (or ConnectivityChanged)
// is applied only if its `version` is greater than the stored one. `version` is incremented by every
// write on the server, so it orders all changes of a vehicle, including connectivity changes that do
// not touch lastTelemetryAt.
//
// Pure functions: they return the same object when nothing changes (no re-render).
import type { ConnectivityChanged, Vehicle } from './types';

export type VehicleMap = Readonly<Record<string, Vehicle>>;

const isNewer = (stored: Vehicle | undefined, version: number) =>
  stored === undefined || version > stored.version;

// The snapshot is the complete list of vehicles the user can see now: vehicles missing from it are
// dropped (e.g. a fleet was unassigned). For the others the version rule decides, so a push that
// arrived while the snapshot request was in flight is not overwritten by the older snapshot row.
export function applySnapshot(
  current: VehicleMap,
  rows: readonly Vehicle[],
): VehicleMap {
  const next: Record<string, Vehicle> = {};
  for (const row of rows) {
    const stored = current[row.id];
    next[row.id] = isNewer(stored, row.version) ? row : stored!;
  }
  return next;
}

// An unknown vehicle is added: the server only sends vehicles the user may see, and the DTO is
// complete (e.g. a vehicle registered while the app is open).
export function applyVehicleUpdated(
  current: VehicleMap,
  vehicle: Vehicle,
): VehicleMap {
  if (!isNewer(current[vehicle.id], vehicle.version)) {
    return current;
  }
  return { ...current, [vehicle.id]: vehicle };
}

// Unknown vehicles are ignored here: a ConnectivityChanged is not a complete vehicle (no name, fleet
// or position); the next VehicleUpdated or snapshot brings it.
// Changes only connectivity, lastSeenAt and version; the rest of the stored state stays.
export function applyConnectivityChanged(
  current: VehicleMap,
  change: ConnectivityChanged,
): VehicleMap {
  const stored = current[change.vehicleId];
  if (stored === undefined || !isNewer(stored, change.version)) {
    return current;
  }
  return {
    ...current,
    [change.vehicleId]: {
      ...stored,
      connectivity: change.connectivity,
      lastSeenAt: change.lastSeenAt,
      version: change.version,
    },
  };
}
