import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from './auth.service';

export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const authService = inject(AuthService);
  const isAuthPublicEndpoint =
    req.url.endsWith('/api/auth/login') ||
    req.url.endsWith('/api/auth/refresh') ||
    req.url.endsWith('/api/auth/logout');

  const token = isAuthPublicEndpoint ? null : authService.getValidToken();

  const outgoingReq = token
    ? req.clone({
        setHeaders: {
          Authorization: `Bearer ${token}`
        }
      })
    : req;

  return next(outgoingReq).pipe(
    catchError((error: unknown) => {
      if (
        error instanceof HttpErrorResponse &&
        error.status === 401 &&
        !isAuthPublicEndpoint &&
        !req.headers.has('X-WorkWeave-Retry')
      ) {
        if (authService.hasRefreshToken()) {
          return authService.refreshAccessToken().pipe(
            switchMap((newToken) => {
              if (!newToken) {
                authService.logout(true);
                return throwError(() => error);
              }

              const retriedReq = req.clone({
                setHeaders: {
                  Authorization: `Bearer ${newToken}`,
                  'X-WorkWeave-Retry': '1'
                }
              });
              return next(retriedReq);
            })
          );
        }

        authService.logout(true);
      }

      return throwError(() => error);
    })
  );
};
