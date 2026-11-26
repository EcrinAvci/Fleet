import { createBottomTabNavigator } from '@react-navigation/bottom-tabs';
import { NavigationContainer } from '@react-navigation/native';
import { createNativeStackNavigator } from '@react-navigation/native-stack';
import React, { useEffect } from 'react';
import { StatusBar } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import type { RootStackParamList, TabParamList } from './src/navigation';
import { useLiveVehicles } from './src/realtime/useLiveVehicles';
import { LoginScreen } from './src/screens/LoginScreen';
import { MapScreen } from './src/screens/MapScreen';
import { ProfileScreen } from './src/screens/ProfileScreen';
import { StartupScreen } from './src/screens/StartupScreen';
import { VehicleDetailScreen } from './src/screens/VehicleDetailScreen';
import { VehiclesScreen } from './src/screens/VehiclesScreen';
import { useAuthStore } from './src/state/authStore';
import { colors } from './src/ui/theme';

const Stack = createNativeStackNavigator<RootStackParamList>();
const Tab = createBottomTabNavigator<TabParamList>();

// No icon library: text-only tabs.
const tabOptions = {
  tabBarIcon: () => null,
  tabBarIconStyle: { display: 'none' as const },
  tabBarLabelStyle: { fontSize: 15, fontWeight: '600' as const },
  tabBarActiveTintColor: colors.primary,
  sceneStyle: { backgroundColor: colors.background },
};

// Everything after sign-in. Mounted only while signed in, so the live connection lives exactly as
// long as the session (and the vehicles are cleared on sign-out).
function MainTabs() {
  useLiveVehicles();
  return (
    <Tab.Navigator screenOptions={tabOptions}>
      <Tab.Screen name="Map" component={MapScreen} />
      <Tab.Screen name="Vehicles" component={VehiclesScreen} />
      <Tab.Screen name="Profile" component={ProfileScreen} />
    </Tab.Navigator>
  );
}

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
              <>
                <Stack.Screen
                  name="Main"
                  component={MainTabs}
                  options={{ headerShown: false }}
                />
                <Stack.Screen
                  name="VehicleDetail"
                  component={VehicleDetailScreen}
                  options={{ title: 'Vehicle' }}
                />
              </>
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
