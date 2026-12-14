import { TestBed } from '@angular/core/testing';
import { provideRouter, Router, UrlTree } from '@angular/router';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { authGuard, roleGuard } from './auth.guard';
import { AuthService } from './auth.service';

function encodeJwt(expUnixSeconds: number): string {
  const header = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' }))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');
  const payload = btoa(JSON.stringify({ sub: 'user-1', role: 'Employee', exp: expUnixSeconds }))
    .replace(/\+/g, '-')
    .replace(/\//g, '_')
    .replace(/=+$/, '');
  return `${header}.${payload}.sig`;
}

describe('authGuard & AuthService expired JWT handling', () => {
  afterEach(() => {
    localStorage.removeItem('workweave_access_token');
    localStorage.removeItem('workweave_token_expires_utc');
    localStorage.removeItem('workweave_user');
  });

  it('rejects expired JWT tokens on startup and redirects authGuard to /login', () => {
    const expiredJwt = encodeJwt(Math.floor(Date.now() / 1000) - 3600);
    localStorage.setItem('workweave_access_token', expiredJwt);
    localStorage.setItem(
      'workweave_user',
      JSON.stringify({ id: 'user-1', email: 'emp@workweave.local', fullName: 'Emp', role: 'Employee' })
    );

    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });

    const authService = TestBed.inject(AuthService);
    const router = TestBed.inject(Router);

    expect(authService.isAuthenticated()).toBe(false);
    expect(authService.getValidToken()).toBeNull();
    expect(localStorage.getItem('workweave_access_token')).toBeNull();

    const guardResult = TestBed.runInInjectionContext(() =>
      authGuard({} as never, {} as never)
    );
    expect(guardResult instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(guardResult as UrlTree)).toBe('/login');
  });

  it('blocks unauthorized role via roleGuard to /unauthorized when token is valid', () => {
    const validJwt = encodeJwt(Math.floor(Date.now() / 1000) + 3600);
    localStorage.setItem('workweave_access_token', validJwt);
    localStorage.setItem(
      'workweave_user',
      JSON.stringify({ id: 'user-1', email: 'emp@workweave.local', fullName: 'Emp', role: 'Employee' })
    );

    TestBed.configureTestingModule({
      providers: [provideRouter([]), provideHttpClient(), provideHttpClientTesting()]
    });

    const authService = TestBed.inject(AuthService);
    const router = TestBed.inject(Router);
    expect(authService.getValidToken()).toBe(validJwt);

    const adminOnlyGuard = roleGuard(['Admin']);
    const result = TestBed.runInInjectionContext(() => adminOnlyGuard({} as never, {} as never));
    expect(result instanceof UrlTree).toBe(true);
    expect(router.serializeUrl(result as UrlTree)).toBe('/unauthorized');
  });
});
