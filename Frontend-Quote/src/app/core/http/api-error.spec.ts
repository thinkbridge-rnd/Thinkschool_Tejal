import { HttpErrorResponse } from '@angular/common/http';
import { fieldErrorMessages, toApiError } from './api-error';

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

  it.each([
    [413, 'The request body is too large.', 'The request body is too large.'],
    [415, 'The request body must be JSON.', 'The request body must be JSON.'],
    [502, 'The quotes service is unavailable.', 'The API is unavailable right now.'],
  ])('describes the Function proxy\'s own %i error', (status, title, message) => {
    expect(toApiError(new HttpErrorResponse({ status, error: { title, status } })).message).toContain(message);
  });

  it('reports an empty-body 500 (dev proxy, backend not running) as "API unavailable"', () => {
    // Observed for real: ng serve's proxy answers 500 text/plain with an empty body when :5103 is down.
    const error = toApiError(new HttpErrorResponse({ status: 500, error: '' }));
    expect(error.message).toContain('API is unavailable');
    expect(error.retryable).toBe(true);
  });

  it('marks 5xx as retryable and shows a fixed message for a backend ProblemDetails 500', () => {
    const error = toApiError(
      new HttpErrorResponse({ status: 500, error: { title: 'x', detail: 'The server could not process your request.' } }),
    );
    expect(error.kind).toBe('server');
    expect(error.retryable).toBe(true);
    expect(error.message).toBe('The server could not process your request.');
  });

  it('never shows server-supplied 5xx text (it could carry exception details or a stack trace)', () => {
    const error = toApiError(
      new HttpErrorResponse({
        status: 500,
        error: {
          title: 'System.NullReferenceException',
          detail: 'Object reference not set to an instance of an object.\n   at Piece2.Endpoints.QuoteEndpoints...',
          traceId: '0HNR0UPOOJBNL:00000001',
        },
      }),
    );
    expect(error.message).not.toContain('NullReference');
    expect(error.message).not.toContain('Piece2.');
    expect(error.traceId).toBe('0HNR0UPOOJBNL:00000001');
  });

  it('ignores a plain-text error body (e.g. an exception page)', () => {
    const error = toApiError(new HttpErrorResponse({ status: 400, error: 'System.Exception: boom\n   at Foo.Bar()' }));
    expect(error.message).toBe('The request was invalid.');
    expect(error.fieldErrors).toEqual({});
  });
});

describe('toApiError: typed application errors', () => {
  it('maps a ProblemDetails 409 to kind "conflict" with its detail, status and traceId', () => {
    const error = toApiError(
      new HttpErrorResponse({
        status: 409,
        error: { title: 'Duplicate collection item', status: 409, detail: 'The quote is already in this collection.', instance: '/api/collections/x/items', traceId: 't-1' },
      }),
    );
    expect(error).toEqual({
      kind: 'conflict',
      status: 409,
      message: 'The quote is already in this collection.',
      fieldErrors: {},
      retryable: false,
      traceId: 't-1',
    });
  });

  it('uses a ProblemDetails detail for 404 when there is one', () => {
    const error = toApiError(
      new HttpErrorResponse({ status: 404, error: { title: 'Collection item not found', status: 404, detail: 'The quote is not in this collection.' } }),
    );
    expect(error.kind).toBe('not-found');
    expect(error.message).toBe('The quote is not in this collection.');
  });

  it('maps a ValidationProblemDetails to kind "validation", preserving every field error', () => {
    // Shape of POST /api/quotes (PascalCase keys from GetCreationErrors) with two fields.
    const error = toApiError(
      new HttpErrorResponse({
        status: 400,
        error: {
          type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
          title: 'One or more validation errors occurred.',
          status: 400,
          errors: { Author: ['Author must not be null, empty, or whitespace.'], Text: ['Text must contain no more than 1000 characters.'] },
        },
      }),
    );
    expect(error.kind).toBe('validation');
    expect(error.status).toBe(400);
    expect(error.fieldErrors).toEqual({
      author: ['Author must not be null, empty, or whitespace.'],
      text: ['Text must contain no more than 1000 characters.'],
    });
    expect(fieldErrorMessages(error)).toEqual([
      'Author must not be null, empty, or whitespace.',
      'Text must contain no more than 1000 characters.',
    ]);
  });

  it('maps the login { message } 400 to kind "bad-request"', () => {
    const error = toApiError(new HttpErrorResponse({ status: 400, error: { message: 'Email and password are required.' } }));
    expect(error.kind).toBe('bad-request');
    expect(error.fieldErrors).toEqual({});
  });

  it.each([
    [401, 'unauthorized', 'log in'],
    [403, 'forbidden', 'permission'],
    [404, 'not-found', 'Not found.'],
  ] as const)('handles the empty-body (null) %i the API really sends', (status, kind, text) => {
    const error = toApiError(new HttpErrorResponse({ status, error: null }));
    expect(error.kind).toBe(kind);
    expect(error.status).toBe(status);
    expect(error.message).toContain(text);
    expect(error.fieldErrors).toEqual({});
    expect(error.retryable).toBe(false);
    expect(error.traceId).toBeUndefined();
  });

  it('classifies network, other 4xx and non-HTTP failures', () => {
    expect(toApiError(new HttpErrorResponse({ status: 0 })).kind).toBe('network');
    expect(toApiError(new HttpErrorResponse({ status: 422 })).kind).toBe('client');
    expect(toApiError(new Error('boom'))).toMatchObject({ kind: 'unknown', status: -1 });
  });

  it('fieldErrorMessages is empty for no error or an error without fields', () => {
    expect(fieldErrorMessages(null)).toEqual([]);
    expect(fieldErrorMessages(toApiError(new HttpErrorResponse({ status: 404 })))).toEqual([]);
  });
});
