import {
  Camera,
  GeoJSONSource,
  Layer,
  Map,
} from '@maplibre/maplibre-react-native';
import { useFocusEffect } from '@react-navigation/native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import React, {
  useCallback,
  useEffect,
  useLayoutEffect,
  useMemo,
  useState,
} from 'react';
import {
  ActivityIndicator,
  ScrollView,
  StyleSheet,
  Text,
  View,
} from 'react-native';
import { ApiError } from '../api/errors';
import type { RootStackParamList } from '../navigation';
import { useNow } from '../realtime/useLiveVehicles';
import { api } from '../services';
import { describeError, useAuthStore } from '../state/authStore';
import { useVehicleStore } from '../state/vehicleStore';
import { Button } from '../ui/components';
import { OSM_STYLE, OsmAttribution } from '../ui/osm';
import { colors, radius, spacing, text } from '../ui/theme';
import {
  ConnectionBanner,
  ConnectivityLabel,
  StatusBadge,
} from '../ui/vehicleUi';
import { clockTime, relativeTime } from '../vehicles/format';
import {
  appendLivePosition,
  boundsOf,
  TrackPoint,
  trackFeatures,
} from '../vehicles/mapData';
import {
  isFull,
  Track,
  Vehicle,
  VehicleEvent,
  VehicleFull,
} from '../vehicles/types';

type Props = NativeStackScreenProps<RootStackParamList, 'VehicleDetail'>;

// Summary for every role. Operator/Admin also get full telemetry (only present in their payload),
// the track of the last 60 minutes and the latest events. The UI hides what the role cannot see;
// the backend enforces it (a Viewer's payload has no full-telemetry keys; track/events answer 403).
export function VehicleDetailScreen({ route, navigation }: Props) {
  const { id } = route.params;
  const vehicle = useVehicleStore(s => s.vehicles[id]);
  const role = useAuthStore(s => s.me?.role);
  const canSeeHistory = role === 'Operator' || role === 'Admin';
  const now = useNow(5_000);

  useLayoutEffect(() => {
    navigation.setOptions({ title: vehicle?.code ?? 'Vehicle' });
  }, [navigation, vehicle?.code]);

  if (!vehicle) {
    // E.g. the fleet was unassigned and the resync removed it.
    return (
      <View style={styles.center}>
        <Text style={text.subtitle}>This vehicle is no longer available.</Text>
      </View>
    );
  }

  return (
    <View style={styles.screen}>
      <ConnectionBanner />
      <ScrollView contentContainerStyle={styles.content}>
        <Summary vehicle={vehicle} now={now} />
        {isFull(vehicle) ? <Telemetry vehicle={vehicle} /> : null}
        {canSeeHistory ? <History vehicle={vehicle} now={now} /> : null}
      </ScrollView>
    </View>
  );
}

function Summary({ vehicle, now }: { vehicle: Vehicle; now: number }) {
  const noData = vehicle.status === null;
  return (
    <View style={styles.card}>
      <View style={styles.headerRow}>
        <View style={styles.flex}>
          <Text style={styles.name}>{vehicle.name}</Text>
          <Text style={text.small}>
            {vehicle.code} · {vehicle.fleetName}
          </Text>
        </View>
        <StatusBadge vehicle={vehicle} />
      </View>
      <View style={styles.divider} />
      <Row
        label="Connectivity"
        value={<ConnectivityLabel vehicle={vehicle} />}
      />
      {noData ? (
        <Text style={[text.subtitle, styles.noData]}>
          No data yet: this vehicle has not sent any telemetry.
        </Text>
      ) : (
        <>
          <Row
            label="Battery"
            value={
              vehicle.batteryPct === null
                ? '–'
                : `${Math.round(vehicle.batteryPct)} %`
            }
          />
          <Row
            label="Position"
            value={
              vehicle.lat === null || vehicle.lon === null
                ? '–'
                : `${vehicle.lat.toFixed(5)}, ${vehicle.lon.toFixed(5)}`
            }
          />
          <Row
            label="Last telemetry"
            value={clockTime(vehicle.lastTelemetryAt, now)}
          />
        </>
      )}
      <Row label="Last seen" value={relativeTime(vehicle.lastSeenAt, now)} />
    </View>
  );
}

function Telemetry({ vehicle }: { vehicle: VehicleFull }) {
  const fmt = (value: number | null, unit: string, digits = 1) =>
    value === null ? '–' : `${value.toFixed(digits)} ${unit}`;
  const extra = Object.entries(vehicle.extra ?? {});
  return (
    <>
      <Text style={[text.label, styles.section]}>TELEMETRY</Text>
      <View style={styles.card}>
        <Row label="Altitude" value={fmt(vehicle.altitudeM, 'm')} />
        <Row label="Speed" value={fmt(vehicle.speedMps, 'm/s')} />
        <Row label="Heading" value={fmt(vehicle.headingDeg, '°', 0)} />
        {extra.map(([key, value]) => (
          <Row key={key} label={key} value={String(value)} />
        ))}
      </View>
    </>
  );
}

function History({ vehicle, now }: { vehicle: Vehicle; now: number }) {
  const [track, setTrack] = useState<Track | null>(null);
  const [events, setEvents] = useState<VehicleEvent[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(false);

  const load = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const [t, e] = await Promise.all([
        api.get<Track>(`/api/vehicles/${vehicle.id}/track`),
        api.get<VehicleEvent[]>(`/api/vehicles/${vehicle.id}/events?limit=20`),
      ]);
      setTrack(t);
      setEvents(e);
    } catch (err) {
      setError(
        err instanceof ApiError && err.status === 403
          ? 'Your role cannot see the history of this vehicle.'
          : describeError(err),
      );
    } finally {
      setLoading(false);
    }
  }, [vehicle.id]);

  // On open and whenever the screen comes back into focus.
  useFocusEffect(
    useCallback(() => {
      load();
    }, [load]),
  );

  return (
    <>
      <Text style={[text.label, styles.section]}>
        {/* The last 60 minutes when loaded, then growing live. */}
        TRACK{track ? ` · SINCE ${clockTime(track.from, now)}` : ''}
      </Text>
      <View style={[styles.card, styles.noPadding]}>
        {track ? (
          <TrackMap track={track} vehicle={vehicle} />
        ) : (
          <View style={styles.trackPlaceholder}>
            {loading ? <ActivityIndicator color={colors.primary} /> : null}
          </View>
        )}
        {track?.truncated ? (
          <Text style={[text.small, styles.truncated]}>
            Showing the newest points only.
          </Text>
        ) : null}
      </View>

      <Text style={[text.label, styles.section]}>EVENTS</Text>
      <View style={styles.card}>
        {error ? <Text style={styles.error}>{error}</Text> : null}
        {events === null ? null : events.length === 0 ? (
          <Text style={text.subtitle}>No events yet.</Text>
        ) : (
          events.map(e => <EventRow key={e.id} event={e} now={now} />)
        )}
      </View>
      <View style={styles.refresh}>
        <Button
          title="Refresh history"
          variant="secondary"
          busy={loading}
          onPress={load}
        />
      </View>
    </>
  );
}

function TrackMap({ track, vehicle }: { track: Track; vehicle: Vehicle }) {
  // The loaded track plus every live position received since (capped), so it grows while watched.
  const [points, setPoints] = useState<readonly TrackPoint[]>(track.points);
  useEffect(() => setPoints(track.points), [track]);
  useEffect(() => setPoints(p => appendLivePosition(p, vehicle)), [vehicle]);
  const data = useMemo(() => trackFeatures(points, vehicle), [points, vehicle]);
  // Framed once per loaded track (the key below remounts the camera when a new track arrives).
  const bounds = useMemo(
    () =>
      boundsOf(
        [...track.points, { lat: vehicle.lat, lon: vehicle.lon }],
        0.005,
      ),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [track],
  );

  if (!bounds) {
    return (
      <View style={styles.trackPlaceholder}>
        <Text style={text.subtitle}>No positions in the last 60 minutes.</Text>
      </View>
    );
  }

  return (
    <View style={styles.trackMap}>
      <Map
        style={styles.flex}
        mapStyle={OSM_STYLE}
        attribution={false}
        logo={false}
        compass={false}
      >
        <Camera
          key={track.to}
          initialViewState={{
            bounds,
            padding: { top: 24, right: 24, bottom: 24, left: 24 },
          }}
        />
        <GeoJSONSource id="track" data={data}>
          <Layer
            type="line"
            id="track-line"
            filter={['==', ['geometry-type'], 'LineString']}
            paint={{ 'line-color': colors.primary, 'line-width': 3 }}
            layout={{ 'line-join': 'round', 'line-cap': 'round' }}
          />
          <Layer
            type="circle"
            id="track-current"
            filter={['==', ['geometry-type'], 'Point']}
            paint={{
              'circle-color': ['get', 'color'],
              'circle-radius': 8,
              'circle-stroke-color': '#ffffff',
              'circle-stroke-width': 2,
            }}
          />
        </GeoJSONSource>
      </Map>
      <OsmAttribution />
    </View>
  );
}

function EventRow({ event, now }: { event: VehicleEvent; now: number }) {
  const label =
    event.type === 'StatusChanged'
      ? `Status ${event.fromValue ?? '–'} → ${event.toValue ?? '–'}`
      : event.type === 'WentOffline'
      ? 'Went offline'
      : 'Came online';
  return (
    <View style={styles.eventRow}>
      <Text style={[text.body, styles.flex]}>{label}</Text>
      <Text style={text.small}>{clockTime(event.occurredAt, now)}</Text>
    </View>
  );
}

function Row({ label, value }: { label: string; value: React.ReactNode }) {
  return (
    <View style={styles.row}>
      <Text style={text.small}>{label}</Text>
      {typeof value === 'string' ? (
        <Text style={text.body}>{value}</Text>
      ) : (
        value
      )}
    </View>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  content: { padding: spacing.lg, paddingBottom: spacing.xxl },
  center: {
    flex: 1,
    alignItems: 'center',
    justifyContent: 'center',
    padding: spacing.xl,
  },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radius.md,
    borderColor: colors.border,
    borderWidth: StyleSheet.hairlineWidth,
    padding: spacing.lg,
  },
  noPadding: { padding: 0, overflow: 'hidden' },
  headerRow: { flexDirection: 'row', alignItems: 'flex-start' },
  flex: { flex: 1 },
  name: { fontSize: 20, fontWeight: '700', color: colors.text },
  divider: {
    height: StyleSheet.hairlineWidth,
    backgroundColor: colors.border,
    marginVertical: spacing.md,
  },
  row: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    alignItems: 'center',
    paddingVertical: 6,
  },
  noData: { marginVertical: spacing.sm },
  section: {
    marginTop: spacing.xl,
    marginBottom: spacing.sm,
    marginLeft: spacing.xs,
  },
  trackMap: { height: 240 },
  trackPlaceholder: {
    height: 120,
    alignItems: 'center',
    justifyContent: 'center',
  },
  truncated: { padding: spacing.sm },
  eventRow: { flexDirection: 'row', alignItems: 'center', paddingVertical: 6 },
  error: { color: colors.danger, marginBottom: spacing.sm },
  refresh: { marginTop: spacing.lg },
});
