import { HttpErrorResponse } from '@angular/common/http';
import { toApiError } from './api-error';

describe('toApiError', () => {
  it('maps a network failure (status 0) to a retryable "cannot reach" error', () => {
    const error = toApiError(new HttpErrorResponse({ status: 0, error: new ProgressEvent('error') }));
    expect(error.status).toBe(0);
    expect(error.retryable).toBe(true);
    expect(error.message).toContain('Cannot reach the server');
  });

  it('camelCases the PascalCase keys of a backend ValidationProblem', () => {
    const error = toApiError(
      new HttpErrorResponse({
        status: 400,
        error: { title: 'One or more validation errors occurred.', errors: { Author: ['Author must not be null, empty, or whitespace.'] } },
      }),
    );
    expect(error.fieldErrors).toEqual({ author: ['Author must not be null, empty, or whitespace.'] });
    expect(error.retryable).toBe(false);
  });

  it('uses the login endpoint { message } body for 400', () => {
    const error = toApiError(new HttpErrorResponse({ status: 400, error: { message: 'Email and password are required.' } }));
    expect(error.message).toBe('Email and password are required.');
  });

  it.each([
    [401, 'log in'],
    [403, 'permission'],
    [404, 'Not found'],
    [504, 'unavailable'],
  ])('describes HTTP %i', (status, text) => {
    expect(toApiError(new HttpErrorResponse({ status })).message).toContain(text);
  });

  it('reports an empty-body 500 (dev proxy, backend not running) as "API unavailable"', () => {
    // Observed for real: ng serve's proxy answers 500 text/plain with an empty body when :5103 is down.
    const error = toApiError(new HttpErrorResponse({ status: 500, error: '' }));
    expect(error.message).toContain('API is unavailable');
    expect(error.retryable).toBe(true);
  });

  it('marks 5xx as retryable and uses ProblemDetails.detail for 500', () => {
    const error = toApiError(
      new HttpErrorResponse({ status: 500, error: { title: 'x', detail: 'The server could not process your request.' } }),
    );
    expect(error.retryable).toBe(true);
    expect(error.message).toBe('The server could not process your request.');
  });
});
