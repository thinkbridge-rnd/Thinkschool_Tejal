import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, catchError, finalize, map, of } from 'rxjs';
import { API_BASE_URL } from '../http/api-base-url';

/** Response of POST /api/auth/login (snake_case, as the backend sends it). */
interface LoginResponse {
  access_token: string;
  refresh_token: string;
  expires_in: number;
}

interface Session {
  email: string;
  accessToken: string;
  refreshToken: string;
  permissions: readonly string[];
}

/**
 * Holds the login session in memory only (a signal): nothing is written to
 * localStorage/sessionStorage, so a page reload logs the user out.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = inject(API_BASE_URL);

  private readonly session = signal<Session | null>(null);

  readonly isAuthenticated = computed(() => this.session() !== null);
  readonly email = computed(() => this.session()?.email ?? null);
  readonly permissions = computed(() => this.session()?.permissions ?? []);
  readonly canWrite = computed(() => this.permissions().includes('quotes.write'));

  /** Why the user was logged out, e.g. after a 401 from an expired token. */
  readonly sessionMessage = signal<string | null>(null);

  accessToken(): string | null {
    return this.session()?.accessToken ?? null;
  }

  login(email: string, password: string): Observable<void> {
    return this.http
      .post<LoginResponse>(`${this.baseUrl}/auth/login`, { email, password })
      .pipe(
        map((response) => {
          this.session.set({
            email: email.trim().toLowerCase(),
            accessToken: response.access_token,
            refreshToken: response.refresh_token,
            permissions: readPermissions(response.access_token),
          });
          this.sessionMessage.set(null);
        }),
      );
  }

  /** Revokes the refresh token on the server, then forgets the session even if that call fails. */
  logout(): Observable<void> {
    const session = this.session();
    if (!session) {
      return of(undefined);
    }

    return this.http
      .post<void>(`${this.baseUrl}/auth/logout`, { refreshToken: session.refreshToken })
      .pipe(
        catchError(() => of(undefined)),
        map(() => undefined),
        finalize(() => this.clearSession()),
      );
  }

  clearSession(message: string | null = null): void {
    this.session.set(null);
    this.sessionMessage.set(message);
  }
}

/**
 * Reads the space-separated "scope" claim for display only. The token is not
 * verified here; the backend remains the only authority on permissions.
 */
function readPermissions(token: string): string[] {
  try {
    const payload = token.split('.')[1];
    const json = atob(payload.replace(/-/g, '+').replace(/_/g, '/'));
    const scope: unknown = JSON.parse(json).scope;
    return typeof scope === 'string' ? scope.split(' ').filter(Boolean) : [];
  } catch {
    return [];
  }
}
