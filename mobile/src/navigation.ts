// Route names and params, shared by App.tsx and the screens.
import { useNavigation } from '@react-navigation/native';
import type { NativeStackNavigationProp } from '@react-navigation/native-stack';

export type RootStackParamList = {
  Login: undefined;
  Main: undefined;
  VehicleDetail: { id: string };
};

export type TabParamList = {
  Map: undefined;
  Vehicles: undefined;
  Profile: undefined;
};

export const useRootNavigation = () =>
  useNavigation<NativeStackNavigationProp<RootStackParamList>>();
