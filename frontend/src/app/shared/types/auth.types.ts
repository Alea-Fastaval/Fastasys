export interface User {
  id: number;
  username: string;
  email: string;
  firstName: string;
  lastName: string;
  roles: string[];
  privileges: string[];
}

export interface LoginDto {
  username?: string;
  password?: string;
  newPassword?: string;
}

export type UserProfile = Pick<User, 'firstName' | 'lastName' | 'email'>;

export interface AuthResponse {
  token: string;
  refreshToken?: string;
  expiresAt?: string;
  user: User;
}
