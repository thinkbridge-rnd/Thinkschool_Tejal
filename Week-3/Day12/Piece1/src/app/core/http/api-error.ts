import { HttpErrorResponse } from '@angular/common/http';

/** A failed API call, reduced to what the UI needs. */
export interface ApiError {
  /** HTTP status; 0 when the request never reached a server. */
  readonly status: number;
  readonly message: string;
  /** Backend validation errors, keyed by camelCase field name (e.g. 'author'). */
  readonly fieldErrors: Readonly<Record<string, readonly string[]>>;
  /** True for failures worth trying again unchanged (network, 5xx). */
  readonly retryable: boolean;
}

/**
 * Body shapes the Day3/Piece2 backend sends on failure:
 * - ValidationProblem (400): { title, errors: { Author: [...] } } (keys are PascalCase)
 * - ProblemDetails (500, 409...): { title, detail }
 * - login 400: { message }
 */
interface ErrorBody {
  title?: string;
  detail?: string;
  message?: string;
  errors?: Record<string, string[]>;
}

export function toApiError(error: unknown): ApiError {
  if (!(error instanceof HttpErrorResponse)) {
    return { status: -1, message: 'Something went wrong. Please try again.', fieldErrors: {}, retryable: true };
  }

  const body: ErrorBody = typeof error.error === 'object' && error.error !== null ? error.error : {};
  const status = error.status;

  return {
    status,
    message: messageFor(status, body),
    fieldErrors: normalizeFieldErrors(body.errors),
    retryable: status === 0 || status >= 500,
  };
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
      return 'Not found.';
    case 502:
    case 503:
    case 504:
      return API_UNAVAILABLE;
    default:
      if (status >= 500) {
        // The backend's middleware always answers 500 with ProblemDetails. A 5xx without one
        // came from something in front of it: the dev-server proxy answers an empty
        // 500 text/plain when the backend is not running at all.
        return body.detail ?? API_UNAVAILABLE;
      }
      return body.detail ?? body.title ?? `Request failed (HTTP ${status}).`;
  }
}

const API_UNAVAILABLE = 'The API is unavailable right now. Make sure the backend is running, then retry.';

function normalizeFieldErrors(errors: Record<string, string[]> | undefined): Record<string, string[]> {
  const result: Record<string, string[]> = {};
  for (const [key, messages] of Object.entries(errors ?? {})) {
    const camel = key.charAt(0).toLowerCase() + key.slice(1);
    result[camel] = messages;
  }
  return result;
}
