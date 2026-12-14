import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { environment } from '../../environments/environment';
import { AuthService } from './auth/auth.service';
import { authGuard, guestGuard, roleGuard } from './auth/auth.guard';
import { NotificationsApiService } from './services/notifications-api.service';
import { parseApiError } from './services/api-error.util';
import { UsersApiService } from './services/users-api.service';

describe('Core Auth, Guards, Services & Error Parsing', () => {
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    localStorage.clear();
    httpMock.verify();
  });

  it('AuthService handles login, logout revocation call, role home routes, and profile refresh', () => {
    const auth = TestBed.inject(AuthService);
    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    expect(auth.getDefaultRouteForRole('Admin')).toBe('/admin');
    expect(auth.getDefaultRouteForRole('Employee')).toBe('/employee');
    expect(auth.getDefaultRouteForRole('Approver')).toBe('/approver');
    expect(auth.getDefaultRouteForRole(null)).toBe('/login');

    const futureExp = new Date(Date.now() + 3600_000).toISOString();
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    const jwt = `hdr.${payload}.sig`;

    auth.login({ email: 'adm@w.local', password: 'pw' }).subscribe();
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/login`).flush({
      accessToken: jwt,
      expiresAtUtc: futureExp,
      refreshToken: 'ref-1',
      refreshTokenExpiresAtUtc: futureExp,
      user: { id: 'u1', email: 'adm@w.local', fullName: 'Adm', role: 'Admin', department: 'IT', isActive: true, lastLoginAtUtc: null }
    });

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.userRole()).toBe('Admin');

    auth.logout();
    const logoutReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/logout`);
    expect(logoutReq.request.body).toEqual({ refreshToken: 'ref-1' });
    logoutReq.flush(null);
    expect(auth.isAuthenticated()).toBe(false);
    expect(navSpy).toHaveBeenCalledWith(['/login']);
  });

  it('roleGuard and guestGuard enforce role checks and authenticated redirects', () => {
    const futureExp = new Date(Date.now() + 3600_000).toISOString();
    const payload = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 3600 }));
    localStorage.setItem('workweave_access_token', `h.${payload}.s`);
    localStorage.setItem('workweave_token_expires_utc', futureExp);
    localStorage.setItem('workweave_user', JSON.stringify({ id: 'u2', email: 'e@w.local', fullName: 'E', role: 'Employee', department: null, isActive: true, lastLoginAtUtc: null }));

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
    const freshAuth = TestBed.inject(AuthService);
    expect(freshAuth.userRole()).toBe('Employee');

    const adminOnlyGuard = roleGuard(['Admin']);
    const denied = TestBed.runInInjectionContext(() => adminOnlyGuard({} as never, { url: '/admin' } as never));
    expect(String(denied)).toContain('/unauthorized');

    const guestRes = TestBed.runInInjectionContext(() => guestGuard({} as never, { url: '/login' } as never));
    expect(String(guestRes)).toContain('/employee');

    localStorage.clear();
    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });
    httpMock = TestBed.inject(HttpTestingController);
    const loggedOut = TestBed.runInInjectionContext(() => authGuard({} as never, { url: '/admin' } as never));
    expect(String(loggedOut)).toContain('/login');
  });

  it('NotificationsApiService, UsersApiService, and parseApiError cover HTTP endpoints and status codes', () => {
    const notif = TestBed.inject(NotificationsApiService);
    const users = TestBed.inject(UsersApiService);

    notif.getOutbox(20).subscribe((list) => expect(list.length).toBe(1));
    httpMock.expectOne(`${environment.apiBaseUrl}/api/notifications/outbox?limit=20`).flush([{ id: 'n1', status: 'Sent' }]);

    users.getUsers().subscribe((list) => expect(list.length).toBe(1));
    httpMock.expectOne(`${environment.apiBaseUrl}/api/users`).flush([{ id: 'u1' }]);

    expect(parseApiError(new Error('boom'), 'fallback').message).toBe('fallback');
    expect(parseApiError(new HttpErrorResponse({ status: 400, error: { detail: 'Bad data', errors: { name: ['Required'] } } }), 'fallback').details).toContain('Required');
    expect(parseApiError(new HttpErrorResponse({ status: 401, error: 'Unauthorized string' }), 'fallback').message).toBe('Unauthorized string');
    expect(parseApiError(new HttpErrorResponse({ status: 409, error: { detail: 'Conflict error' } }), 'fallback').message).toBe('Conflict error');
    expect(parseApiError(new HttpErrorResponse({ status: 0 }), 'fallback').message).toContain('Unable to reach');
  });
});
