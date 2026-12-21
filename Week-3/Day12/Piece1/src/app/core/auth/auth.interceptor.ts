import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { API_BASE_URL } from '../http/api-base-url';
import { AuthService } from './auth.service';

/**
 * Adds the in-memory access token to requests for our own API only (never to
 * third-party URLs). If the API rejects that token with 401, the session is
 * dropped so the UI shows the login form again.
 */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  const auth = inject(AuthService);
  const baseUrl = inject(API_BASE_URL);
  const token = auth.accessToken();

  const isApiRequest = req.url === baseUrl || req.url.startsWith(`${baseUrl}/`);
  if (!token || !isApiRequest) {
    return next(req);
  }

  return next(req.clone({ setHeaders: { Authorization: `Bearer ${token}` } })).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401) {
        auth.clearSession('Your session has expired. Please log in again.');
      }
      return throwError(() => error);
    }),
  );
};
