import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { retry, throwError, timer } from 'rxjs';

/**
 * Retry policy for transient failures. Attempts: 1 original + up to maxRetries,
 * waiting initialDelayMs * 2^(n-1) before retry n (500 ms, then 1000 ms).
 */
export const RETRY_POLICY = {
  maxRetries: 2,
  initialDelayMs: 500,
} as const;

/**
 * Statuses worth repeating unchanged: 0 (the request never reached a server) and the
 * server/gateway errors that are usually temporary. 500 is included because the dev proxy
 * answers an empty 500 while the backend is restarting. 501, 505 etc. are permanent.
 */
const TRANSIENT_STATUSES: ReadonlySet<number> = new Set([0, 500, 502, 503, 504]);

export function isTransientHttpError(error: unknown): boolean {
  return error instanceof HttpErrorResponse && TRANSIENT_STATUSES.has(error.status);
}

/**
 * Retries GET requests only (idempotent and safe to repeat); POST/PUT/PATCH/DELETE pass
 * straight through, so a write is never sent twice. 4xx and non-HTTP errors are rethrown
 * at once. After the last retry the final error propagates to the subscriber unchanged.
 * Unsubscribing cancels the pending backoff timer, so no further attempt is made.
 */
export const retryInterceptor: HttpInterceptorFn = (req, next) => {
  if (req.method !== 'GET') {
    return next(req);
  }

  return next(req).pipe(
    retry({
      count: RETRY_POLICY.maxRetries,
      delay: (error: unknown, retryCount: number) =>
        isTransientHttpError(error)
          ? timer(RETRY_POLICY.initialDelayMs * 2 ** (retryCount - 1))
          : throwError(() => error),
    }),
  );
};
