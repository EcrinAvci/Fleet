import { useEffect, useState } from 'react';
import { AppState } from 'react-native';
import { useVehicleStore } from '../state/vehicleStore';

// Mounted once while signed in. The live connection runs only while the app is in the foreground:
// in the background it is stopped (no battery or data use, and Android may kill the socket anyway);
// back in the foreground it reconnects, and the Subscribed -> snapshot step resyncs everything missed.
// Unmounting (sign-out) stops it and clears the vehicles.
export function useLiveVehicles() {
  useEffect(() => {
    const { startLive, stopLive, reset } = useVehicleStore.getState();
    if (AppState.currentState === 'active') {
      startLive();
    }
    const subscription = AppState.addEventListener('change', state => {
      if (state === 'active') {
        startLive();
      } else if (state === 'background') {
        stopLive();
      }
    });
    return () => {
      subscription.remove();
      stopLive();
      reset();
    };
  }, []);
}

// Re-renders the caller every `intervalMs` (relative times, banner age).
export function useNow(intervalMs: number): number {
  const [now, setNow] = useState(() => Date.now());
  useEffect(() => {
    const id = setInterval(() => setNow(Date.now()), intervalMs);
    return () => clearInterval(id);
  }, [intervalMs]);
  return now;
}
