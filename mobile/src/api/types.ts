// Wire types of the FleetMonitor API (see backend README "Authentication" / "REST API").

export type Role = 'Viewer' | 'Operator' | 'Admin';

export interface FleetRef {
  id: string;
  name: string;
}

export interface AuthUser {
  id: string;
  email: string;
  displayName: string;
  role: Role;
}

export interface AuthResponse {
  accessToken: string;
  refreshToken: string;
  expiresIn: number; // seconds
  user: AuthUser;
}

export interface Me extends AuthUser {
  fleets: FleetRef[]; // visible fleets (all fleets for an Admin)
}

// RFC 7807 body of every API error.
export interface ProblemDetails {
  type?: string;
  title?: string;
  status?: number;
  detail?: string;
  errors?: Record<string, string[]>;
}
