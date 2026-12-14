export type UserRole = 'Admin' | 'Employee' | 'Approver' | string;

export interface LoginRequest {
  email: string;
  password: string;
}

export interface UserInfo {
  id: string;
  email: string;
  fullName: string;
  role: UserRole;
  department: string | null;
  isActive: boolean;
  lastLoginAtUtc: string | null;
}

export interface LoginResponse {
  accessToken: string;
  tokenType: string;
  expiresAtUtc: string;
  user: UserInfo;
  refreshToken?: string | null;
  refreshTokenExpiresAtUtc?: string | null;
}

export interface RefreshTokenRequest {
  refreshToken: string;
}

export interface CreateUserRequest {
  email: string;
  fullName: string;
  password: string;
  role: string;
  department?: string | null;
}

export interface UpdateUserStatusRequest {
  isActive: boolean;
}

export interface RoleDto {
  id: string;
  name: string;
  description: string | null;
  isSystemRole: boolean;
}
