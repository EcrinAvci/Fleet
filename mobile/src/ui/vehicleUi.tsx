// Small vehicle widgets shared by the list, the map and the detail screen.
import React from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { useNow } from '../realtime/useLiveVehicles';
import { useVehicleStore } from '../state/vehicleStore';
import { banner } from '../vehicles/format';
import type { Vehicle } from '../vehicles/types';
import { bannerColors, radius, spacing, statusColors } from './theme';

// Grey when offline or before the first telemetry; otherwise the status colour.
export function vehicleColor(vehicle: Vehicle): string {
  if (vehicle.connectivity === 'Offline' || vehicle.status === null) {
    return statusColors.offline;
  }
  return statusColors[vehicle.status];
}

export function StatusBadge({ vehicle }: { vehicle: Vehicle }) {
  const label = vehicle.status ?? 'No data yet';
  return (
    <View style={[styles.badge, { backgroundColor: vehicleColor(vehicle) }]}>
      <Text style={styles.badgeText}>{label}</Text>
    </View>
  );
}

export function ConnectivityLabel({ vehicle }: { vehicle: Vehicle }) {
  const online = vehicle.connectivity === 'Online';
  return (
    <View style={styles.row}>
      <View
        style={[
          styles.dot,
          { backgroundColor: online ? statusColors.Active : statusColors.offline },
        ]}
      />
      <Text style={styles.connectivity}>{vehicle.connectivity}</Text>
    </View>
  );
}

// Live / Reconnecting… / Offline – data from 2 min ago.
export function ConnectionBanner() {
  const connection = useVehicleStore(s => s.connection);
  const now = useNow(5_000);
  const { kind, text } = banner(connection, now);
  const color = bannerColors[kind];
  return (
    <View
      accessibilityRole="summary"
      style={[styles.banner, { backgroundColor: color.background }]}
    >
      <Text style={[styles.bannerText, { color: color.text }]}>{text}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  badge: {
    paddingHorizontal: spacing.sm,
    paddingVertical: 2,
    borderRadius: radius.sm,
    alignSelf: 'flex-start',
  },
  badgeText: { color: '#fff', fontSize: 12, fontWeight: '700' },
  row: { flexDirection: 'row', alignItems: 'center' },
  dot: { width: 8, height: 8, borderRadius: 4, marginRight: spacing.xs },
  connectivity: { fontSize: 13, color: '#5E6B78' },
  banner: { paddingVertical: spacing.xs, paddingHorizontal: spacing.lg },
  bannerText: { fontSize: 13, fontWeight: '600', textAlign: 'center' },
});
