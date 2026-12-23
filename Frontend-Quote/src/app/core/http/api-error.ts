import { HttpErrorResponse } from '@angular/common/http';

/** What kind of failure it was, so callers can branch without comparing status codes. */
export type ApiErrorKind =
  | 'network' // status 0: no response at all
  | 'validation' // 400 with field errors (ValidationProblemDetails)
  | 'bad-request' // other 400 (ProblemDetails or the login { message } body)
  | 'unauthorized' // 401 (empty body from the API)
  | 'forbidden' // 403 (empty body from the API)
  | 'not-found' // 404 (usually an empty body)
  | 'conflict' // 409 ProblemDetails
  | 'client' // any other 4xx
  | 'server' // 5xx
  | 'unknown'; // not an HTTP error at all

/** A failed API call, reduced to what the UI needs. */
export interface ApiError {
  readonly kind: ApiErrorKind;
  /** HTTP status; 0 when the request never reached a server, -1 when it was not an HTTP error. */
  readonly status: number;
  readonly message: string;
  /** Backend validation errors, keyed by camelCase field name (e.g. 'author'). */
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;
  /** True for failures worth trying again unchanged (network, 5xx). */
  readonly retryable: boolean;
  /** ProblemDetails traceId, when the backend sent one: safe to show for support requests. */
  readonly traceId?: string;
}

/**
 * Body shapes the Day3/Piece2 backend sends on failure:
 * - ValidationProblem (400): { title, errors: { Author: [...] } } (keys are PascalCase)
 * - ProblemDetails (500, 409...): { title, detail }
 * - login 400: { message }
 */
interface ErrorBody {
  title?: string;
  status?: number;
  traceId?: string;
  detail?: string;
  message?: string;
  errors?: Record<string, string[]>;
}

export function toApiError(error: unknown): ApiError {
  if (!(error instanceof HttpErrorResponse)) {
    return { kind: 'unknown', status: -1, message: 'Something went wrong. Please try again.', fieldErrors: {}, retryable: true };
  }

  // 401/403/404 arrive with an empty body (null); a proxy may send text. Only a JSON object is read.
  const body: ErrorBody = typeof error.error === 'object' && error.error !== null ? error.error : {};
  const status = error.status;
  const fieldErrors = normalizeFieldErrors(body.errors);

  return {
    kind: kindFor(status, Object.keys(fieldErrors).length > 0),
    status,
    message: messageFor(status, body),
    fieldErrors,
    retryable: status === 0 || status >= 500,
    ...(typeof body.traceId === 'string' ? { traceId: body.traceId } : {}),
  };
}

/** All field messages, flattened for display (e.g. under a load error). */
export function fieldErrorMessages(error: ApiError | null | undefined): string[] {
  return error ? Object.values(error.fieldErrors).flat() : [];
}

function kindFor(status: number, hasFieldErrors: boolean): ApiErrorKind {
  if (status === 0) return 'network';
  if (status === 400) return hasFieldErrors ? 'validation' : 'bad-request';
  if (status === 401) return 'unauthorized';
  if (status === 403) return 'forbidden';
  if (status === 404) return 'not-found';
  if (status === 409) return 'conflict';
  if (status >= 500) return 'server';
  if (status >= 400) return 'client';
  return 'unknown';
}

function messageFor(status: number, body: ErrorBody): string {
  switch (status) {
    case 0:
      return 'Cannot reach the server. Check your network connection and that the API is running.';
    case 400:
      return body.message ?? body.title ?? 'The request was invalid.';
    case 401:
      return 'You need to log in to do that (or your session has expired).';
    case 403:
      return 'You do not have permission to do that.';
    case 404:
      // Collection endpoints send a ProblemDetails detail (e.g. "item not found"); quotes send nothing.
      return body.detail ?? 'Not found.';
    case 502:
    case 503:
    case 504:
      return API_UNAVAILABLE;
    default:
      if (status >= 500) {
        // The backend's middleware always answers 500 with ProblemDetails. A 5xx without one
        // came from something in front of it: the dev-server proxy answers an empty
        // 500 text/plain when the backend is not running at all.
        // Server text is never shown for 5xx: a misconfigured server could put exception
        // details there. The user gets a fixed message instead.
        return isProblemDetails(body) ? SERVER_ERROR : API_UNAVAILABLE;
      }
      return body.detail ?? body.title ?? `Request failed (HTTP ${status}).`;
  }
}

const API_UNAVAILABLE = 'The API is unavailable right now. Make sure the backend is running, then retry.';
const SERVER_ERROR = 'The server could not process your request.';

function isProblemDetails(body: ErrorBody): boolean {
  return body.title !== undefined || body.status !== undefined || body.detail !== undefined;
}

function normalizeFieldErrors(errors: Record<string, string[]> | undefined): Record<string, string[]> {
  const result: Record<string, string[]> = {};
  for (const [key, messages] of Object.entries(errors ?? {})) {
    const camel = key.charAt(0).toLowerCase() + key.slice(1);
    result[camel] = messages;
  }
  return result;
}
