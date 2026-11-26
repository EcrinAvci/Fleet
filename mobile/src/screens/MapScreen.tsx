import {
  Camera,
  CameraRef,
  GeoJSONSource,
  Layer,
  Map,
} from '@maplibre/maplibre-react-native';
import React, { useEffect, useMemo, useRef } from 'react';
import { StyleSheet, Text, View } from 'react-native';
import { useRootNavigation } from '../navigation';
import { useVehicleStore } from '../state/vehicleStore';
import { OSM_STYLE, OsmAttribution } from '../ui/osm';
import { colors, radius, spacing, statusColors } from '../ui/theme';
import { ConnectionBanner } from '../ui/vehicleUi';
import { boundsOf, vehicleFeatures } from '../vehicles/mapData';
import { VEHICLE_STATUSES } from '../vehicles/types';

// Turkey, until the first snapshot tells us where the vehicles are.
const INITIAL_VIEW = { center: [31.5, 40.0] as [number, number], zoom: 5 };

// One marker per vehicle with a position, coloured by status (grey when offline). Tap -> detail.
export function MapScreen() {
  const navigation = useRootNavigation();
  const vehicles = useVehicleStore(s => s.vehicles);
  const list = useMemo(() => Object.values(vehicles), [vehicles]);
  const features = useMemo(() => vehicleFeatures(list), [list]);
  const camera = useRef<CameraRef>(null);
  const fitted = useRef(false);

  // Fit all vehicles once, when positions first arrive; after that the user controls the camera.
  useEffect(() => {
    const bounds = boundsOf(list);
    if (!fitted.current && bounds && camera.current) {
      camera.current.fitBounds(bounds, {
        padding: { top: 60, right: 40, bottom: 60, left: 40 },
        duration: 0,
      });
      fitted.current = true;
    }
  }, [list]);

  return (
    <View style={styles.screen}>
      <ConnectionBanner />
      <View style={styles.mapBox}>
        <Map
          style={styles.map}
          mapStyle={OSM_STYLE}
          attribution={false}
          logo={false}
          compass={false}
        >
          <Camera ref={camera} initialViewState={INITIAL_VIEW} />
          <GeoJSONSource
            id="vehicles"
            data={features}
            hitbox={{ top: 12, right: 12, bottom: 12, left: 12 }}
            onPress={event => {
              const id = event.nativeEvent.features[0]?.properties?.id;
              if (typeof id === 'string') {
                navigation.navigate('VehicleDetail', { id });
              }
            }}
          >
            <Layer
              type="circle"
              id="vehicle-markers"
              paint={{
                'circle-color': ['get', 'color'],
                'circle-radius': 10,
                'circle-stroke-color': '#ffffff',
                'circle-stroke-width': 2,
              }}
            />
          </GeoJSONSource>
        </Map>
        <Legend />
        <OsmAttribution />
      </View>
    </View>
  );
}

function Legend() {
  const entries: Array<[string, string]> = [
    ...VEHICLE_STATUSES.map(s => [s, statusColors[s]] as [string, string]),
    ['Offline / no data', statusColors.offline],
  ];
  return (
    <View pointerEvents="none" style={styles.legend}>
      {entries.map(([label, color]) => (
        <View key={label} style={styles.legendRow}>
          <View style={[styles.legendDot, { backgroundColor: color }]} />
          <Text style={styles.legendText}>{label}</Text>
        </View>
      ))}
    </View>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  mapBox: { flex: 1 },
  map: { flex: 1 },
  legend: {
    position: 'absolute',
    top: spacing.sm,
    left: spacing.sm,
    backgroundColor: 'rgba(255,255,255,0.9)',
    borderRadius: radius.sm,
    padding: spacing.sm,
  },
  legendRow: { flexDirection: 'row', alignItems: 'center', marginVertical: 1 },
  legendDot: {
    width: 10,
    height: 10,
    borderRadius: 5,
    marginRight: spacing.xs,
    borderWidth: 1,
    borderColor: '#fff',
  },
  legendText: { fontSize: 11, color: colors.text },
});
