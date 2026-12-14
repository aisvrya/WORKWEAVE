import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { forkJoin } from 'rxjs';
import { environment } from '../../../environments/environment';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

function encodeJwt(expUnixSeconds: number): string {
  const h = btoa(JSON.stringify({ alg: 'HS256', typ: 'JWT' })).replace(/=/g, '');
  const p = btoa(JSON.stringify({ sub: 'u-1', role: 'Employee', exp: expUnixSeconds })).replace(/=/g, '');
  return `${h}.${p}.sig`;
}

describe('authInterceptor refresh token flow', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;
  let router: Router;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting()
      ]
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
  });

  afterEach(() => {
    localStorage.clear();
    httpMock.verify();
  });

  it('coalesces concurrent 401 responses into one refresh request and retries both calls', () => {
    const token1 = encodeJwt(Math.floor(Date.now() / 1000) + 3600);
    const token2 = encodeJwt(Math.floor(Date.now() / 1000) + 7200);
    localStorage.setItem('workweave_access_token', token1);
    localStorage.setItem('workweave_refresh_token', 'raw-refresh-1');
    localStorage.setItem('workweave_user', JSON.stringify({ id: 'u-1', email: 'e@w.local', fullName: 'E', role: 'Employee' }));

    const results: unknown[] = [];
    forkJoin([
      http.get(`${environment.apiBaseUrl}/api/workflows`),
      http.get(`${environment.apiBaseUrl}/api/instances`)
    ]).subscribe((res) => results.push(res));

    const wfReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`);
    const instReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    expect(wfReq.request.headers.get('Authorization')).toBe(`Bearer ${token1}`);
    expect(instReq.request.headers.get('Authorization')).toBe(`Bearer ${token1}`);

    wfReq.flush({}, { status: 401, statusText: 'Unauthorized' });
    instReq.flush({}, { status: 401, statusText: 'Unauthorized' });

    // Must dispatch ONLY ONE /api/auth/refresh call
    const refreshReq = httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/refresh`);
    expect(refreshReq.request.body).toEqual({ refreshToken: 'raw-refresh-1' });
    refreshReq.flush({
      accessToken: token2,
      tokenType: 'Bearer',
      expiresAtUtc: new Date(Date.now() + 3600_000).toISOString(),
      user: { id: 'u-1', email: 'e@w.local', fullName: 'E', role: 'Employee', department: null, isActive: true, lastLoginAtUtc: null },
      refreshToken: 'raw-refresh-2'
    });

    const wfRetry = httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`);
    const instRetry = httpMock.expectOne(`${environment.apiBaseUrl}/api/instances`);
    expect(wfRetry.request.headers.get('Authorization')).toBe(`Bearer ${token2}`);
    expect(wfRetry.request.headers.get('X-WorkWeave-Retry')).toBe('1');
    wfRetry.flush([]);
    instRetry.flush([]);

    expect(results.length).toBe(1);
    expect(localStorage.getItem('workweave_refresh_token')).toBe('raw-refresh-2');
  });

  it('logs out cleanly without infinite retry loop when refresh fails', () => {
    const token1 = encodeJwt(Math.floor(Date.now() / 1000) + 3600);
    localStorage.setItem('workweave_access_token', token1);
    localStorage.setItem('workweave_refresh_token', 'revoked-refresh');
    localStorage.setItem('workweave_user', JSON.stringify({ id: 'u-1', email: 'e@w.local', fullName: 'E', role: 'Employee' }));

    const navSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);
    const authService = TestBed.inject(AuthService);

    let failedStatus = 0;
    http.get(`${environment.apiBaseUrl}/api/workflows`).subscribe({
      error: (err) => {
        failedStatus = err.status;
      }
    });

    httpMock.expectOne(`${environment.apiBaseUrl}/api/workflows`).flush({}, { status: 401, statusText: 'Unauthorized' });
    httpMock.expectOne(`${environment.apiBaseUrl}/api/auth/refresh`).flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(failedStatus).toBe(401);
    expect(authService.isAuthenticated()).toBe(false);
    expect(navSpy).toHaveBeenCalledWith(['/login']);
  });
});
