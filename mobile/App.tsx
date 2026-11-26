import { NavigationContainer } from '@react-navigation/native';
import { createNativeStackNavigator } from '@react-navigation/native-stack';
import React, { useEffect } from 'react';
import { StatusBar } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { LoginScreen } from './src/screens/LoginScreen';
import { ProfileScreen } from './src/screens/ProfileScreen';
import { StartupScreen } from './src/screens/StartupScreen';
import { useAuthStore } from './src/state/authStore';
import { colors } from './src/ui/theme';

export type RootStackParamList = {
  Login: undefined;
  Profile: undefined;
};

const Stack = createNativeStackNavigator<RootStackParamList>();

export default function App() {
  const status = useAuthStore(s => s.status);
  const start = useAuthStore(s => s.start);

  useEffect(() => {
    start();
  }, [start]);

  return (
    <SafeAreaProvider>
      <StatusBar barStyle="dark-content" />
      {status === 'starting' || status === 'unreachable' ? (
        <StartupScreen />
      ) : (
        <NavigationContainer>
          {/* The signed-in and signed-out screens are separate branches, so "back" can never
              return to a screen of the other state. */}
          <Stack.Navigator
            screenOptions={{
              contentStyle: { backgroundColor: colors.background },
            }}
          >
            {status === 'signedIn' ? (
              <Stack.Screen
                name="Profile"
                component={ProfileScreen}
                options={{ title: 'FleetMonitor' }}
              />
            ) : (
              <Stack.Screen
                name="Login"
                component={LoginScreen}
                options={{ headerShown: false }}
              />
            )}
          </Stack.Navigator>
        </NavigationContainer>
      )}
    </SafeAreaProvider>
  );
}
