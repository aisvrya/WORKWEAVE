import { computed, inject, Injectable, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { catchError, finalize, map, Observable, of, shareReplay, tap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { LoginRequest, LoginResponse, UserInfo, UserRole } from '../models/auth.models';

const TOKEN_STORAGE_KEY = 'workweave_access_token';
const REFRESH_TOKEN_STORAGE_KEY = 'workweave_refresh_token';
const EXPIRES_STORAGE_KEY = 'workweave_token_expires_utc';
const USER_STORAGE_KEY = 'workweave_user';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly router = inject(Router);
  private readonly baseUrl = environment.apiBaseUrl;

  private readonly userSignal = signal<UserInfo | null>(this.loadInitialUser());
  private readonly tokenSignal = signal<string | null>(this.loadInitialToken());
  private refreshInFlight$: Observable<string | null> | null = null;

  readonly currentUser = this.userSignal.asReadonly();
  readonly accessToken = this.tokenSignal.asReadonly();
  readonly isAuthenticated = computed(() => {
    const token = this.tokenSignal();
    const user = this.userSignal();
    return Boolean(token && user && !this.isTokenExpired(token));
  });
  readonly userRole = computed<UserRole | null>(() => this.userSignal()?.role ?? null);
  readonly isAdmin = computed(() => this.userRole() === 'Admin');
  readonly isApprover = computed(() => this.userRole() === 'Approver');
  readonly isEmployee = computed(() => this.userRole() === 'Employee');

  login(request: LoginRequest): Observable<LoginResponse> {
    return this.http
      .post<LoginResponse>(`${this.baseUrl}/api/auth/login`, request)
      .pipe(tap((response) => this.persistSession(response)));
  }

  refreshCurrentUser(): Observable<UserInfo> {
    return this.http.get<UserInfo>(`${this.baseUrl}/api/auth/me`).pipe(
      tap((user) => {
        this.userSignal.set(user);
        this.safeSetStorage(USER_STORAGE_KEY, JSON.stringify(user));
      })
    );
  }

  logout(redirectToLogin = true): void {
    const refreshToken = this.safeGetStorage(REFRESH_TOKEN_STORAGE_KEY);
    const accessToken = this.tokenSignal();

    if (refreshToken && accessToken && !this.isTokenExpired(accessToken)) {
      this.http
        .post<void>(
          `${this.baseUrl}/api/auth/logout`,
          { refreshToken },
          { headers: { Authorization: `Bearer ${accessToken}` } }
        )
        .pipe(catchError(() => of(void 0)))
        .subscribe();
    }

    this.refreshInFlight$ = null;
    this.tokenSignal.set(null);
    this.userSignal.set(null);
    this.safeRemoveStorage(TOKEN_STORAGE_KEY);
    this.safeRemoveStorage(REFRESH_TOKEN_STORAGE_KEY);
    this.safeRemoveStorage(EXPIRES_STORAGE_KEY);
    this.safeRemoveStorage(USER_STORAGE_KEY);

    if (redirectToLogin) {
      void this.router.navigate(['/login']);
    }
  }

  hasRefreshToken(): boolean {
    return Boolean(this.safeGetStorage(REFRESH_TOKEN_STORAGE_KEY));
  }

  refreshAccessToken(): Observable<string | null> {
    if (this.refreshInFlight$) {
      return this.refreshInFlight$;
    }

    const refreshToken = this.safeGetStorage(REFRESH_TOKEN_STORAGE_KEY);
    if (!refreshToken) {
      return of(null);
    }

    this.refreshInFlight$ = this.http
      .post<LoginResponse>(`${this.baseUrl}/api/auth/refresh`, { refreshToken })
      .pipe(
        tap((response) => this.persistSession(response)),
        map((response) => response.accessToken),
        catchError(() => {
          this.clearLocalSession();
          return of(null);
        }),
        finalize(() => {
          this.refreshInFlight$ = null;
        }),
        shareReplay(1)
      );

    return this.refreshInFlight$;
  }

  getDefaultRouteForRole(role: UserRole | null | undefined): string {
    switch (role) {
      case 'Admin':
        return '/admin';
      case 'Approver':
        return '/approver';
      case 'Employee':
        return '/employee';
      default:
        return '/login';
    }
  }

  getValidToken(): string | null {
    const token = this.tokenSignal();
    if (!token || this.isTokenExpired(token)) {
      if (token) {
        this.logout(false);
      }
      return null;
    }
    return token;
  }

  private persistSession(response: LoginResponse): void {
    this.tokenSignal.set(response.accessToken);
    this.userSignal.set(response.user);
    this.safeSetStorage(TOKEN_STORAGE_KEY, response.accessToken);
    if (response.refreshToken) {
      this.safeSetStorage(REFRESH_TOKEN_STORAGE_KEY, response.refreshToken);
    }
    this.safeSetStorage(EXPIRES_STORAGE_KEY, response.expiresAtUtc);
    this.safeSetStorage(USER_STORAGE_KEY, JSON.stringify(response.user));
  }

  private clearLocalSession(): void {
    this.tokenSignal.set(null);
    this.userSignal.set(null);
    this.clearStoredSessionKeys();
  }

  private clearStoredSessionKeys(): void {
    this.safeRemoveStorage(TOKEN_STORAGE_KEY);
    this.safeRemoveStorage(REFRESH_TOKEN_STORAGE_KEY);
    this.safeRemoveStorage(EXPIRES_STORAGE_KEY);
    this.safeRemoveStorage(USER_STORAGE_KEY);
  }

  private loadInitialToken(): string | null {
    const token = this.safeGetStorage(TOKEN_STORAGE_KEY);
    if (!token || this.isTokenExpired(token)) {
      this.clearStoredSessionKeys();
      return null;
    }
    return token;
  }

  private loadInitialUser(): UserInfo | null {
    const token = this.safeGetStorage(TOKEN_STORAGE_KEY);
    if (!token || this.isTokenExpired(token)) {
      return null;
    }

    const raw = this.safeGetStorage(USER_STORAGE_KEY);
    if (!raw) {
      return null;
    }

    try {
      return JSON.parse(raw) as UserInfo;
    } catch {
      return null;
    }
  }

  private isTokenExpired(token: string): boolean {
    try {
      const parts = token.split('.');
      if (parts.length !== 3) {
        return true;
      }

      const payloadJson = atob(parts[1].replace(/-/g, '+').replace(/_/g, '/'));
      const payload = JSON.parse(payloadJson) as Record<string, unknown>;
      const exp = payload['exp'];
      if (typeof exp !== 'number') {
        const storedExpiry = this.safeGetStorage(EXPIRES_STORAGE_KEY);
        return storedExpiry ? Date.now() >= Date.parse(storedExpiry) : false;
      }

      return Date.now() >= exp * 1000 - 15_000;
    } catch {
      return true;
    }
  }

  private safeGetStorage(key: string): string | null {
    try {
      return typeof localStorage !== 'undefined' ? localStorage.getItem(key) : null;
    } catch {
      return null;
    }
  }

  private safeSetStorage(key: string, value: string): void {
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.setItem(key, value);
      }
    } catch {
      // Ignore storage quota / privacy mode errors cleanly
    }
  }

  private safeRemoveStorage(key: string): void {
    try {
      if (typeof localStorage !== 'undefined') {
        localStorage.removeItem(key);
      }
    } catch {
      // Ignore storage errors cleanly
    }
  }
}
