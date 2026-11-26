// OpenStreetMap raster tiles (no API key) and the attribution OSM requires on every map.
import type { StyleSpecification } from '@maplibre/maplibre-react-native';
import React from 'react';
import { StyleSheet, Text, View } from 'react-native';

export const OSM_STYLE: StyleSpecification = {
  version: 8,
  sources: {
    osm: {
      type: 'raster',
      tiles: ['https://tile.openstreetmap.org/{z}/{x}/{y}.png'],
      tileSize: 256,
      maxzoom: 19,
      attribution: '© OpenStreetMap contributors',
    },
  },
  layers: [{ id: 'osm', type: 'raster', source: 'osm' }],
};

// Always visible (MapLibre's own attribution is a button that hides the text).
export function OsmAttribution() {
  return (
    <View pointerEvents="none" style={styles.box}>
      <Text style={styles.text}>© OpenStreetMap contributors</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  box: {
    position: 'absolute',
    right: 0,
    bottom: 0,
    backgroundColor: 'rgba(255,255,255,0.8)',
    paddingHorizontal: 6,
    paddingVertical: 2,
    borderTopLeftRadius: 4,
  },
  text: { fontSize: 11, color: '#333' },
});
