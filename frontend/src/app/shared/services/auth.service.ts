import { Injectable, signal, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Observable, tap } from 'rxjs';
import { AuthUser as UserInfo, AuthResponse, UserProfile } from '@shared/types';
import { clearAccessPreview, readAccessPreview, storeAccessPreview, type PreviewSession } from './preview-storage';

@Injectable({
  providedIn: 'root',
})
export class AuthService {
  private readonly TOKEN_KEY = 'fastasys_auth_token';
  private readonly USER_KEY = 'fastasys_auth_user';

  private readonly http = inject(HttpClient);

  public readonly currentUser = signal<UserInfo | null>(null);
  public readonly isAuthenticated = signal(false);
  public readonly accessPreview = signal<PreviewSession | null>(null);

  constructor() {
    if (this.hasUnexpiredToken()) {
      const actor = this.getStoredUser();
      const session = readAccessPreview();
      const preview = session && actor?.id === session.actorId && actor.roles.includes('Admin') ? session : null;
      if (session && !preview) {
        this.logout();
        return;
      }
      this.accessPreview.set(preview);
      this.currentUser.set(preview?.user ?? actor);
      this.isAuthenticated.set(true);
    }
  }

  public login(credentials: { username: string; password: string; newPassword?: string }): Observable<AuthResponse> {
    return this.http.post<AuthResponse>('/api/auth/login', credentials).pipe(
      tap(res => {
        clearAccessPreview();
        this.accessPreview.set(null);
        if (typeof localStorage !== 'undefined' && typeof localStorage.setItem === 'function') {
          localStorage.setItem(this.TOKEN_KEY, res.token);
          localStorage.setItem(this.USER_KEY, JSON.stringify(res.user));
        }
        this.currentUser.set(res.user);
        this.isAuthenticated.set(true);
      }),
    );
  }

  public updateProfile(profile: UserProfile): Observable<UserProfile> {
    const token = this.getToken();
    return this.http.put<UserProfile>('/api/profile', profile).pipe(
      tap(updated => {
        const user = this.currentUser();
        if (!user || this.getToken() !== token) return;

        const updatedUser = { ...user, ...updated };
        if (typeof localStorage !== 'undefined') {
          localStorage.setItem(this.USER_KEY, JSON.stringify(updatedUser));
        }
        this.currentUser.set(updatedUser);
      }),
    );
  }

  public startAccessPreview(id: number): Observable<PreviewSession> {
    return this.http
      .post<PreviewSession>(`/api/admin/access-preview/${id}`, {})
      .pipe(tap(session => storeAccessPreview(session)));
  }

  public exitAccessPreview(): void {
    clearAccessPreview();
  }

  public logout(): void {
    clearAccessPreview();
    this.accessPreview.set(null);
    if (typeof localStorage !== 'undefined') {
      localStorage.removeItem(this.TOKEN_KEY);
      localStorage.removeItem(this.USER_KEY);
    }
    this.currentUser.set(null);
    this.isAuthenticated.set(false);
  }

  // Whether the user has one of the privileges. The Admin role may do everything, as in the API's policies. This
  // only decides what the page offers; the API checks every request.
  public hasPrivilege(...keys: string[]): boolean {
    const user = this.currentUser();
    if (!user) return false;
    return user.roles.includes('Admin') || keys.some(key => user.privileges.includes(key));
  }

  public syncSessionPrivileges(userId: string, privileges: string[]): void {
    const current = this.currentUser();
    if (!current || String(current.id) !== userId) return;
    if (privileges.length === current.privileges.length && privileges.every(key => current.privileges.includes(key)))
      return;

    const updatedUser = { ...current, privileges };
    this.currentUser.set(updatedUser);
    if (!this.accessPreview() && typeof localStorage !== 'undefined') {
      localStorage.setItem(this.USER_KEY, JSON.stringify(updatedUser));
    }
  }

  public getToken(): string | null {
    if (typeof localStorage === 'undefined' || typeof localStorage.getItem !== 'function') return null;
    return localStorage.getItem(this.TOKEN_KEY);
  }

  public hasUnexpiredToken(): boolean {
    const token = this.getToken();
    if (token && this.isUnexpiredJwt(token)) return true;

    this.logout();
    return false;
  }

  private isUnexpiredJwt(token: string): boolean {
    const parts = token.split('.');
    if (parts.length !== 3 || parts.some(part => !part)) return false;

    try {
      const { exp } = JSON.parse(atob(parts[1].replace(/-/g, '+').replace(/_/g, '/')));
      return typeof exp === 'number' && Number.isFinite(exp) && exp > Date.now() / 1000;
    } catch {
      return false;
    }
  }

  private getStoredUser(): UserInfo | null {
    if (typeof localStorage === 'undefined' || typeof localStorage.getItem !== 'function') return null;
    const raw = localStorage.getItem(this.USER_KEY);
    return raw ? (JSON.parse(raw) as UserInfo) : null;
  }
}
