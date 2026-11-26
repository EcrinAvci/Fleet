import React from 'react';
import { ActivityIndicator, StyleSheet, Text, View } from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { useAuthStore } from '../state/authStore';
import { Button } from '../ui/components';
import { colors, spacing, text } from '../ui/theme';

// Shown while the saved session is restored, and when the server cannot be reached at start.
// "Unreachable" keeps the tokens: being offline is not the same as being signed out.
export function StartupScreen() {
  const status = useAuthStore(s => s.status);
  const message = useAuthStore(s => s.message);
  const server = useAuthStore(s => s.serverUrl);
  const start = useAuthStore(s => s.start);
  const signOut = useAuthStore(s => s.signOut);

  return (
    <SafeAreaView style={styles.screen}>
      <View style={styles.content}>
        <Text style={text.title}>FleetMonitor</Text>
        {status === 'starting' ? (
          <View style={styles.row}>
            <ActivityIndicator color={colors.primary} />
            <Text style={[text.subtitle, styles.rowText]}>Connecting…</Text>
          </View>
        ) : (
          <>
            <Text style={[text.body, styles.message]}>{message}</Text>
            <Text style={text.small}>{server}</Text>
            <View style={styles.actions}>
              <Button title="Try again" onPress={start} />
              <View style={styles.gap} />
              <Button title="Sign out" variant="secondary" onPress={signOut} />
            </View>
          </>
        )}
      </View>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  content: { flex: 1, justifyContent: 'center', padding: spacing.xl },
  row: { flexDirection: 'row', alignItems: 'center', marginTop: spacing.lg },
  rowText: { marginLeft: spacing.sm },
  message: { marginTop: spacing.lg, marginBottom: spacing.xs },
  actions: { marginTop: spacing.xl },
  gap: { height: spacing.md },
});
