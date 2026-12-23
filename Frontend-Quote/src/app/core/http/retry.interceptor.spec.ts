import { HttpClient, HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { authInterceptor } from '../auth/auth.interceptor';
import { AuthService } from '../auth/auth.service';
import { RETRY_POLICY, retryInterceptor } from './retry.interceptor';

/** Unsigned token; the client never verifies signatures. */
function fakeJwt(claims: object): string {
  const encode = (value: object) => btoa(JSON.stringify(value)).replace(/=+$/, '').replace(/\+/g, '-').replace(/\//g, '_');
  return `${encode({ alg: 'HS256', typ: 'JWT' })}.${encode(claims)}.signature`;
}

const QUOTES_URL = '/api/quotes';
const fail = (status: number, statusText: string) => ({ status, statusText });

describe('retryInterceptor', () => {
  let http: HttpClient;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      // Same order as app.config.ts.
      providers: [provideHttpClient(withInterceptors([authInterceptor, retryInterceptor])), provideHttpClientTesting()],
    });
    http = TestBed.inject(HttpClient);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
    vi.useRealTimers();
  });

  /** Subscribes and records the outcome. */
  function get() {
    const outcome: { value?: unknown; error?: HttpErrorResponse } = {};
    const subscription = http.get(QUOTES_URL).subscribe({
      next: (value) => (outcome.value = value),
      error: (error: HttpErrorResponse) => (outcome.error = error),
    });
    return { outcome, subscription };
  }

  it('follows RETRY_POLICY: 1 + maxRetries attempts, each wait doubling from initialDelayMs', () => {
    const { outcome } = get();
    const waits: number[] = [];

    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
    for (let retry = 1; retry <= RETRY_POLICY.maxRetries; retry++) {
      const wait = RETRY_POLICY.initialDelayMs * 2 ** (retry - 1);
      // Nothing is sent a millisecond early; the retry goes out exactly when the wait ends.
      vi.advanceTimersByTime(wait - 1);
      httpMock.expectNone(QUOTES_URL);
      vi.advanceTimersByTime(1);
      httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
      waits.push(wait);
    }

    // The policy in numbers: 2 retries after 500 ms and 1000 ms, then the error is final.
    expect(waits).toEqual([500, 1000]);
    vi.advanceTimersByTime(60_000);
    httpMock.expectNone(QUOTES_URL);
    expect(outcome.error!.status).toBe(503);
  });

  it('retries a GET after a network failure (status 0) with exponential backoff, then succeeds', () => {
    const { outcome } = get();

    httpMock.expectOne(QUOTES_URL).error(new ProgressEvent('error'), fail(0, 'Unknown Error'));

    // Retry 1 waits 500 ms: nothing is sent before that.
    vi.advanceTimersByTime(499);
    httpMock.expectNone(QUOTES_URL);
    vi.advanceTimersByTime(1);
    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));

    // Retry 2 waits 1000 ms (doubled).
    vi.advanceTimersByTime(999);
    httpMock.expectNone(QUOTES_URL);
    vi.advanceTimersByTime(1);
    httpMock.expectOne(QUOTES_URL).flush({ ok: true });

    expect(outcome.value).toEqual({ ok: true });
    expect(outcome.error).toBeUndefined();
  });

  it.each([500, 502, 503, 504])('retries a GET that fails with %i', (status) => {
    const { outcome } = get();

    httpMock.expectOne(QUOTES_URL).flush(null, fail(status, 'Server Error'));
    vi.advanceTimersByTime(500);
    httpMock.expectOne(QUOTES_URL).flush({ ok: true });

    expect(outcome.value).toEqual({ ok: true });
  });

  it('stops after the retry limit and propagates the last error unchanged', () => {
    const { outcome } = get();

    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
    vi.advanceTimersByTime(500);
    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
    vi.advanceTimersByTime(1000);
    httpMock.expectOne(QUOTES_URL).flush({ title: 'last' }, fail(502, 'Bad Gateway'));

    // 3 attempts in total; no 4th, however long we wait.
    vi.advanceTimersByTime(60_000);
    httpMock.expectNone(QUOTES_URL);
    expect(outcome.error).toBeInstanceOf(HttpErrorResponse);
    expect(outcome.error!.status).toBe(502);
    expect(outcome.error!.error).toEqual({ title: 'last' });
  });

  it.each([
    [400, 'Bad Request'],
    [401, 'Unauthorized'],
    [403, 'Forbidden'],
    [404, 'Not Found'],
    [409, 'Conflict'],
    [429, 'Too Many Requests'],
  ])('does not retry a GET that fails with %i', (status, statusText) => {
    const { outcome } = get();

    httpMock.expectOne(QUOTES_URL).flush(null, fail(status, statusText));
    vi.advanceTimersByTime(60_000);

    httpMock.expectNone(QUOTES_URL);
    expect(outcome.error!.status).toBe(status);
  });

  it('does not retry a permanent server error (501 Not Implemented)', () => {
    const { outcome } = get();
    httpMock.expectOne(QUOTES_URL).flush(null, fail(501, 'Not Implemented'));
    vi.advanceTimersByTime(60_000);
    httpMock.expectNone(QUOTES_URL);
    expect(outcome.error!.status).toBe(501);
  });

  it.each(['POST', 'PUT', 'PATCH', 'DELETE'])('never retries %s, even on a transient failure', (method) => {
    let error: HttpErrorResponse | undefined;
    http.request(method, QUOTES_URL, { body: {} }).subscribe({ error: (e: HttpErrorResponse) => (error = e) });

    httpMock.expectOne({ method, url: QUOTES_URL }).flush(null, fail(503, 'Service Unavailable'));
    vi.advanceTimersByTime(60_000);

    httpMock.expectNone(QUOTES_URL);
    expect(error!.status).toBe(503);
  });

  it('cancelling during the backoff stops further attempts', () => {
    const { outcome, subscription } = get();

    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
    subscription.unsubscribe();
    vi.advanceTimersByTime(60_000);

    httpMock.expectNone(QUOTES_URL);
    expect(outcome.error).toBeUndefined();
    expect(outcome.value).toBeUndefined();
  });

  it('cancelling an in-flight retry cancels that request', () => {
    const { subscription } = get();

    httpMock.expectOne(QUOTES_URL).flush(null, fail(503, 'Service Unavailable'));
    vi.advanceTimersByTime(500);
    const retried = httpMock.expectOne(QUOTES_URL);
    subscription.unsubscribe();

    expect(retried.cancelled).toBe(true);
  });

  describe('chained with authInterceptor', () => {
    async function logIn(): Promise<void> {
      const done = firstValueFrom(TestBed.inject(AuthService).login('creator@piece2.local', 'pw'));
      httpMock.expectOne('/api/auth/login').flush({ access_token: fakeJwt({ scope: 'quotes.write' }), refresh_token: 'r', expires_in: 900 });
      await done;
    }

    it('re-sends the retried GET with the same Bearer token', async () => {
      await logIn();
      get();

      const first = httpMock.expectOne(QUOTES_URL);
      expect(first.request.headers.get('Authorization')).toMatch(/^Bearer /);
      first.flush(null, fail(503, 'Service Unavailable'));

      vi.advanceTimersByTime(500);
      const retried = httpMock.expectOne(QUOTES_URL);
      expect(retried.request.headers.get('Authorization')).toBe(first.request.headers.get('Authorization'));
      retried.flush([]);
    });

    it('does not retry a 401 and still clears the session once', async () => {
      await logIn();
      const auth = TestBed.inject(AuthService);
      const { outcome } = get();

      httpMock.expectOne(QUOTES_URL).flush(null, fail(401, 'Unauthorized'));
      vi.advanceTimersByTime(60_000);

      httpMock.expectNone(QUOTES_URL);
      expect(outcome.error!.status).toBe(401);
      expect(auth.isAuthenticated()).toBe(false);
    });

    it('does not attach the API token to external GETs it retries', async () => {
      await logIn();
      http.get('https://example.com/data').subscribe();

      const first = httpMock.expectOne('https://example.com/data');
      expect(first.request.headers.has('Authorization')).toBe(false);
      first.flush(null, fail(503, 'Service Unavailable'));

      vi.advanceTimersByTime(500);
      const retried = httpMock.expectOne('https://example.com/data');
      expect(retried.request.headers.has('Authorization')).toBe(false);
      retried.flush({});
    });
  });
});
