import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

/** Unsigned token with the given claims; the client never verifies signatures. */
function fakeJwt(claims: object): string {
  const encode = (value: object) => btoa(JSON.stringify(value)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(claims)}.signature`;
}

describe('AuthService + authInterceptor', () => {
  let auth: AuthService;
  let http: HttpClient;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    // Test files can share one browser environment, so remove what other specs stored (e.g. the page size).
    localStorage.clear();
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([authInterceptor])), provideHttpClientTesting()],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  async function logIn(scope?: string): Promise<void> {
    const done = firstValueFrom(auth.login(' Creator@Piece2.local ', 'pw'));
    const req = httpMock.expectOne('/api/auth/login');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ email: ' Creator@Piece2.local ', password: 'pw' });
    req.flush({ access_token: fakeJwt(scope ? { scope } : {}), refresh_token: 'refresh-1', expires_in: 900 });
    await done;
  }

  it('stores the session in memory only and reads permissions from the scope claim', async () => {
    localStorage.clear();
    sessionStorage.clear();
    await logIn('quotes.write quotes.admin');

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.email()).toBe('creator@piece2.local');
    expect(auth.permissions()).toEqual(['quotes.write', 'quotes.admin']);
    expect(auth.canWrite()).toBe(true);
    expect(localStorage.length).toBe(0);
    expect(sessionStorage.length).toBe(0);
  });

  it('treats a token without a scope claim as read-only', async () => {
    await logIn();
    expect(auth.permissions()).toEqual([]);
    expect(auth.canWrite()).toBe(false);
  });

  it('adds the bearer token to API requests only', async () => {
    await logIn('quotes.write');

    http.get('/api/quotes').subscribe();
    http.get('https://example.com/api/quotes').subscribe();

    const apiReq = httpMock.expectOne('/api/quotes');
    expect(apiReq.request.headers.get('Authorization')).toMatch(/^Bearer /);
    const otherReq = httpMock.expectOne('https://example.com/api/quotes');
    expect(otherReq.request.headers.has('Authorization')).toBe(false);
    apiReq.flush({});
    otherReq.flush({});
  });

  it('sends no Authorization header when logged out', () => {
    http.get('/api/quotes').subscribe();
    const req = httpMock.expectOne('/api/quotes');
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
  });

  it('drops the session when the API answers 401 to an authenticated request', async () => {
    await logIn('quotes.write');

    http.post('/api/quotes', {}).subscribe({ error: () => undefined });
    httpMock.expectOne('/api/quotes').flush(null, { status: 401, statusText: 'Unauthorized' });

    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.sessionMessage()).toContain('expired');
  });

  it('keeps the session on 403 (authenticated but not allowed)', async () => {
    await logIn();

    http.post('/api/quotes', {}).subscribe({ error: () => undefined });
    httpMock.expectOne('/api/quotes').flush(null, { status: 403, statusText: 'Forbidden' });

    expect(auth.isAuthenticated()).toBe(true);
  });

  it('logs out when the server answers 204 with no body', async () => {
    await logIn('quotes.write');

    const done = firstValueFrom(auth.logout());
    httpMock.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    await done;

    expect(auth.isAuthenticated()).toBe(false);
    expect(auth.sessionMessage()).toBeNull();
  });

  it('revokes the refresh token on logout and clears the session even if that call fails', async () => {
    await logIn('quotes.write');

    const done = firstValueFrom(auth.logout(), { defaultValue: undefined });
    const req = httpMock.expectOne('/api/auth/logout');
    expect(req.request.body).toEqual({ refreshToken: 'refresh-1' });
    req.flush(null, { status: 500, statusText: 'Server Error' });
    await done;

    expect(auth.isAuthenticated()).toBe(false);
  });
});
