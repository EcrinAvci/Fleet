import React, { useMemo, useState } from 'react';
import {
  ActivityIndicator,
  FlatList,
  Pressable,
  ScrollView,
  StyleSheet,
  Text,
  View,
} from 'react-native';
import { useRootNavigation } from '../navigation';
import { useNow } from '../realtime/useLiveVehicles';
import { useVehicleStore } from '../state/vehicleStore';
import { colors, radius, spacing, text } from '../ui/theme';
import {
  ConnectionBanner,
  ConnectivityLabel,
  StatusBadge,
} from '../ui/vehicleUi';
import { relativeTime } from '../vehicles/format';
import {
  Connectivity,
  Vehicle,
  VEHICLE_STATUSES,
  VehicleStatus,
} from '../vehicles/types';

type StatusFilter = VehicleStatus | 'All';
type ConnectivityFilter = Connectivity | 'All';

// Vehicles of the user's fleets, live. Filter by status and connectivity.
export function VehiclesScreen() {
  const navigation = useRootNavigation();
  const vehicles = useVehicleStore(s => s.vehicles);
  const hasSnapshot = useVehicleStore(s => s.hasSnapshot);
  const [status, setStatus] = useState<StatusFilter>('All');
  const [connectivity, setConnectivity] = useState<ConnectivityFilter>('All');
  const now = useNow(5_000);

  const rows = useMemo(
    () =>
      Object.values(vehicles)
        .filter(v => status === 'All' || v.status === status)
        .filter(v => connectivity === 'All' || v.connectivity === connectivity)
        .sort((a, b) => a.code.localeCompare(b.code)),
    [vehicles, status, connectivity],
  );

  return (
    <View style={styles.screen}>
      <ConnectionBanner />
      <ScrollView
        horizontal
        showsHorizontalScrollIndicator={false}
        style={styles.filters}
        contentContainerStyle={styles.filterContent}
      >
        {(['All', ...VEHICLE_STATUSES] as StatusFilter[]).map(s => (
          <Chip
            key={s}
            label={s}
            selected={status === s}
            onPress={() => setStatus(s)}
          />
        ))}
        <View style={styles.separator} />
        {(['All', 'Online', 'Offline'] as ConnectivityFilter[]).map(c => (
          <Chip
            key={`c-${c}`}
            label={c === 'All' ? 'Any connection' : c}
            selected={connectivity === c}
            onPress={() => setConnectivity(c)}
          />
        ))}
      </ScrollView>

      {!hasSnapshot ? (
        <ActivityIndicator style={styles.loading} color={colors.primary} />
      ) : (
        <FlatList
          data={rows}
          keyExtractor={v => v.id}
          contentContainerStyle={styles.list}
          ListEmptyComponent={
            <Text style={[text.subtitle, styles.empty]}>
              {Object.keys(vehicles).length === 0
                ? 'No vehicles in your fleets.'
                : 'No vehicle matches the filter.'}
            </Text>
          }
          renderItem={({ item }) => (
            <VehicleRow
              vehicle={item}
              now={now}
              onPress={v => navigation.navigate('VehicleDetail', { id: v.id })}
            />
          )}
        />
      )}
    </View>
  );
}

function VehicleRow({
  vehicle,
  now,
  onPress,
}: {
  vehicle: Vehicle;
  now: number;
  onPress?: (vehicle: Vehicle) => void;
}) {
  const noData = vehicle.status === null;
  return (
    <Pressable
      accessibilityRole="button"
      disabled={!onPress}
      onPress={() => onPress?.(vehicle)}
      style={({ pressed }) => [styles.card, pressed && styles.pressed]}
    >
      <View style={styles.cardTop}>
        <View style={styles.flex}>
          <Text style={styles.code}>{vehicle.code}</Text>
          <Text style={text.small}>
            {vehicle.name} · {vehicle.fleetName}
          </Text>
        </View>
        <StatusBadge vehicle={vehicle} />
      </View>
      <View style={styles.cardBottom}>
        <ConnectivityLabel vehicle={vehicle} />
        <Text style={text.small}>
          {noData || vehicle.batteryPct === null
            ? 'Battery –'
            : `Battery ${Math.round(vehicle.batteryPct)} %`}
        </Text>
        <Text style={text.small}>
          Last seen {relativeTime(vehicle.lastSeenAt, now)}
        </Text>
      </View>
    </Pressable>
  );
}

function Chip({
  label,
  selected,
  onPress,
}: {
  label: string;
  selected: boolean;
  onPress: () => void;
}) {
  return (
    <Pressable
      accessibilityRole="button"
      accessibilityState={{ selected }}
      onPress={onPress}
      style={[styles.chip, selected && styles.chipSelected]}
    >
      <Text style={[styles.chipText, selected && styles.chipTextSelected]}>
        {label}
      </Text>
    </Pressable>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  filters: { flexGrow: 0 },
  filterContent: {
    paddingHorizontal: spacing.lg,
    paddingVertical: spacing.sm,
    alignItems: 'center',
  },
  separator: {
    width: 1,
    height: 20,
    backgroundColor: colors.border,
    marginHorizontal: spacing.sm,
  },
  chip: {
    paddingHorizontal: spacing.md,
    paddingVertical: 6,
    borderRadius: 16,
    borderWidth: 1,
    borderColor: colors.border,
    backgroundColor: colors.surface,
    marginRight: spacing.sm,
  },
  chipSelected: {
    backgroundColor: colors.primary,
    borderColor: colors.primary,
  },
  chipText: { fontSize: 13, color: colors.text },
  chipTextSelected: { color: '#fff', fontWeight: '600' },
  loading: { marginTop: spacing.xxl },
  list: { paddingHorizontal: spacing.lg, paddingBottom: spacing.xl },
  empty: { textAlign: 'center', marginTop: spacing.xxl },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radius.md,
    borderColor: colors.border,
    borderWidth: StyleSheet.hairlineWidth,
    padding: spacing.md,
    marginTop: spacing.sm,
  },
  pressed: { backgroundColor: colors.background },
  cardTop: { flexDirection: 'row', alignItems: 'flex-start' },
  flex: { flex: 1 },
  code: { fontSize: 16, fontWeight: '700', color: colors.text },
  cardBottom: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    marginTop: spacing.sm,
  },
});
