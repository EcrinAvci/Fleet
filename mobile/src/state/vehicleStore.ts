import { create } from 'zustand';
import { createRealtimeClient } from '../realtime/realtimeClient';
import { api, createHubConnection } from '../services';
import type { ConnectionInfo } from '../vehicles/format';
import {
  applyConnectivityChanged,
  applySnapshot,
  applyVehicleUpdated,
  VehicleMap,
} from '../vehicles/merge';
import type { Vehicle } from '../vehicles/types';

interface VehicleState {
  vehicles: VehicleMap;
  connection: ConnectionInfo;
  hasSnapshot: boolean; // false until the first snapshot after sign-in
  startLive(): void;
  stopLive(): Promise<void>;
  reset(): void; // sign-out: no vehicle of the previous user may stay in memory
}

const initialConnection = (): ConnectionInfo => ({
  live: false,
  notLiveSince: Date.now(),
  lastLiveAt: null,
});

export const useVehicleStore = create<VehicleState>((set, get) => {
  const realtime = createRealtimeClient({
    createConnection: createHubConnection,
    fetchSnapshot: () => api.get<Vehicle[]>('/api/vehicles'),
    // Hub keeps failing: a REST call lets the HTTP client's 401 -> refresh -> sign-out path run.
    checkSession: () => api.get('/api/me'),
    onSnapshot: rows =>
      set(s => ({
        vehicles: applySnapshot(s.vehicles, rows),
        hasSnapshot: true,
      })),
    onVehicleUpdated: vehicle =>
      set(s => ({ vehicles: applyVehicleUpdated(s.vehicles, vehicle) })),
    onConnectivityChanged: change =>
      set(s => ({ vehicles: applyConnectivityChanged(s.vehicles, change) })),
    onLive: () => set(s => ({ connection: { ...s.connection, live: true } })),
    onNotLive: () => {
      const { connection } = get();
      if (connection.live) {
        const now = Date.now();
        set({
          connection: { live: false, notLiveSince: now, lastLiveAt: now },
        });
      }
    },
  });

  return {
    vehicles: {},
    connection: initialConnection(),
    hasSnapshot: false,

    startLive() {
      // A new attempt: the banner shows "Reconnecting…" for the grace period before "Offline".
      const { connection } = get();
      if (!connection.live) {
        set({ connection: { ...connection, notLiveSince: Date.now() } });
      }
      realtime.start();
    },

    stopLive: () => realtime.stop(),

    reset() {
      set({
        vehicles: {},
        connection: initialConnection(),
        hasSnapshot: false,
      });
    },
  };
});
