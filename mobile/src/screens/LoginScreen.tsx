import React, { useRef, useState } from 'react';
import {
  KeyboardAvoidingView,
  Platform,
  ScrollView,
  StyleSheet,
  Text,
} from 'react-native';
import { SafeAreaView } from 'react-native-safe-area-context';
import { normalizeServerUrl } from '../config/serverUrl';
import { describeError, useAuthStore } from '../state/authStore';
import { Button, ErrorBox, Field, TextInputRef } from '../ui/components';
import { colors, spacing, text } from '../ui/theme';

export function LoginScreen() {
  const savedServer = useAuthStore(s => s.serverUrl);
  const storeMessage = useAuthStore(s => s.message);
  const signIn = useAuthStore(s => s.signIn);

  const [server, setServer] = useState(savedServer);
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const emailRef = useRef<TextInputRef>(null);
  const passwordRef = useRef<TextInputRef>(null);

  async function submit() {
    if (busy) {
      return;
    }
    if (!server.trim() || !email.trim() || !password) {
      setError('Enter the server address, your email and your password.');
      return;
    }
    const url = normalizeServerUrl(server);
    if (!url) {
      setError('The server address should look like 192.168.1.20:8080');
      return;
    }
    setBusy(true);
    setError(null);
    try {
      await signIn(url, email, password);
    } catch (e) {
      setError(describeError(e));
      setBusy(false); // on success this screen is replaced, so only reset on failure
    }
  }

  return (
    <SafeAreaView style={styles.screen}>
      <KeyboardAvoidingView
        style={styles.screen}
        behavior={Platform.OS === 'ios' ? 'padding' : undefined}
      >
        <ScrollView
          contentContainerStyle={styles.content}
          keyboardShouldPersistTaps="handled"
        >
          <Text style={text.title}>FleetMonitor</Text>
          <Text style={[text.subtitle, styles.subtitle]}>
            Sign in to monitor your fleet.
          </Text>

          <ErrorBox message={error ?? storeMessage} />

          <Field
            label="Server"
            hint="Address of the FleetMonitor API on your network"
            placeholder="192.168.1.20:8080"
            value={server}
            onChangeText={setServer}
            autoCapitalize="none"
            autoCorrect={false}
            keyboardType="url"
            returnKeyType="next"
            onSubmitEditing={() => emailRef.current?.focus()}
          />
          <Field
            ref={emailRef}
            label="Email"
            placeholder="you@company.com"
            value={email}
            onChangeText={setEmail}
            autoCapitalize="none"
            autoCorrect={false}
            autoComplete="email"
            keyboardType="email-address"
            textContentType="username"
            returnKeyType="next"
            onSubmitEditing={() => passwordRef.current?.focus()}
          />
          <Field
            ref={passwordRef}
            label="Password"
            value={password}
            onChangeText={setPassword}
            secureTextEntry
            autoComplete="password"
            textContentType="password"
            returnKeyType="go"
            onSubmitEditing={submit}
          />

          <Button title="Sign in" onPress={submit} busy={busy} />
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: colors.background },
  content: { padding: spacing.xl, paddingTop: spacing.xxl * 2 },
  subtitle: { marginTop: spacing.xs, marginBottom: spacing.xxl },
});
