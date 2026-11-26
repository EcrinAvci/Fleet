import React, { useState } from 'react';
import { ScrollView, StyleSheet, Text, View } from 'react-native';
import { useAuthStore } from '../state/authStore';
import { Button } from '../ui/components';
import { colors, radius, spacing, text } from '../ui/theme';

// User, role, visible fleets, sign out. (In 5a this is the only screen after sign-in.)
export function ProfileScreen() {
  const me = useAuthStore(s => s.me);
  const server = useAuthStore(s => s.serverUrl);
  const signOut = useAuthStore(s => s.signOut);
  const [busy, setBusy] = useState(false);

  if (!me) {
    return null;
  }

  return (
    <ScrollView style={styles.screen} contentContainerStyle={styles.content}>
      <View style={styles.card}>
        <Text style={styles.name}>{me.displayName}</Text>
        <Text style={text.subtitle}>{me.email}</Text>
        <View style={styles.badge}>
          <Text style={styles.badgeText}>{me.role}</Text>
        </View>
      </View>

      <Text style={[text.label, styles.section]}>FLEETS</Text>
      <View style={styles.card}>
        {me.fleets.length === 0 ? (
          <Text style={text.subtitle}>No fleets assigned.</Text>
        ) : (
          me.fleets.map((fleet, i) => (
            <Text key={fleet.id} style={[text.body, i > 0 && styles.listGap]}>
              {fleet.name}
            </Text>
          ))
        )}
      </View>

      <Text style={[text.label, styles.section]}>SERVER</Text>
      <View style={styles.card}>
        <Text style={text.body}>{server}</Text>
      </View>

      <View style={styles.signOut}>
        <Button
          title="Sign out"
          variant="secondary"
          busy={busy}
          onPress={async () => {
            setBusy(true);
            await signOut();
          }}
        />
      </View>
    </ScrollView>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  content: { padding: spacing.lg },
  card: {
    backgroundColor: colors.surface,
    borderRadius: radius.md,
    padding: spacing.lg,
    borderColor: colors.border,
    borderWidth: StyleSheet.hairlineWidth,
  },
  name: {
    fontSize: 20,
    fontWeight: '700',
    color: colors.text,
    marginBottom: spacing.xs,
  },
  badge: {
    alignSelf: 'flex-start',
    marginTop: spacing.md,
    paddingHorizontal: spacing.sm,
    paddingVertical: 2,
    borderRadius: radius.sm,
    backgroundColor: '#E7F0FD',
  },
  badgeText: { color: colors.primary, fontWeight: '600', fontSize: 13 },
  section: {
    marginTop: spacing.xl,
    marginBottom: spacing.sm,
    marginLeft: spacing.xs,
  },
  listGap: { marginTop: spacing.sm },
  signOut: { marginTop: spacing.xxl },
});
