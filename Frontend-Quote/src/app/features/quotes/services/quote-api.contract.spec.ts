import { HttpClient, HttpErrorResponse, HttpHeaders, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../../../core/http/api-base-url';
import { toApiError } from '../../../core/http/api-error';
import { QuoteApiService } from './quote-api.service';

/**
 * Characterization tests: they pin the contract the Day3/Piece2 API really has.
 *
 * Every response body below was captured from the running backend
 * (`dotnet run --launch-profile http`, http://localhost:5103) on 2026-12-23 with curl,
 * and copied here unchanged. If the backend changes, recapture; do not edit by hand.
 *
 * Source of the behaviour: Day3/Piece2/Endpoints/QuoteEndpoints.cs (GET /api/quotes,
 * GET /api/quotes/{id}, POST /api/quotes) and Middleware/ExceptionHandingMiddleware.cs.
 */

// GET /api/quotes?page=1&size=2 -> 200 application/json; charset=utf-8
const REAL_PAGE_RESPONSE = {
  page: 1,
  size: 2,
  totalCount: 21,
  totalPages: 11,
  items: [
    {
      id: '06dac256-4ffd-4d8d-8244-33ca7089adc1',
      author: 'Steve Jobs',
      text: 'Innovation distinguishes between a leader and a follower.',
      isDeleted: false,
      createdAt: '2026-08-03T13:15:35.42736',
      tag: 'innovation',
      category: 'modern',
    },
    {
      id: '2328649f-732e-4f8b-b961-6b58fbc841e6',
      author: 'Grace Hopper',
      text: 'The most dangerous phrase in the language is: we have always done it this way.',
      isDeleted: false,
      createdAt: '2026-12-03T14:10:43.642532',
      tag: 'innovation',
      category: 'modern',
    },
  ],
};

// GET /api/quotes?page=0&size=101 -> 400 application/problem+json (Results.ValidationProblem)
const REAL_PAGING_VALIDATION_PROBLEM = {
  type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
  title: 'One or more validation errors occurred.',
  status: 400,
  errors: {
    page: ['Page must be at least 1.'],
    size: ['Size must be between 1 and 100.'],
  },
};

// GET /api/quotes?page=abc -> 500 application/problem+json (ExceptionHandlingMiddleware)
const REAL_MIDDLEWARE_PROBLEM = {
  title: 'An unexpected error occurred.',
  status: 500,
  detail: 'The server could not process your request.',
  instance: '/api/quotes',
  traceId: '0HNR0UPOOJBNL:00000001',
};

const PROBLEM_JSON = new HttpHeaders({ 'Content-Type': 'application/problem+json' });

describe('Day3/Piece2 Quotes API contract (characterization)', () => {
  let api: QuoteApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: '/api' },
      ],
    });
    api = TestBed.inject(QuoteApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  describe('GET /api/quotes (list, paged)', () => {
    it('is a GET to /api/quotes with the query parameters "page" and "size"', () => {
      api.getPage(1, 2).subscribe();

      const req = httpMock.expectOne((r) => r.url === '/api/quotes');
      expect(req.request.method).toBe('GET');
      expect(req.request.urlWithParams).toBe('/api/quotes?page=1&size=2');
      expect(req.request.params.keys()).toEqual(['page', 'size']);
      req.flush(REAL_PAGE_RESPONSE);
    });

    it('answers with a { page, size, totalCount, totalPages, items } envelope, not a bare array', () => {
      let result: any;
      api.getPage(1, 2).subscribe((r) => (result = r));
      httpMock.expectOne((r) => r.url === '/api/quotes').flush(REAL_PAGE_RESPONSE);

      expect(Object.keys(result).sort()).toEqual(['items', 'page', 'size', 'totalCount', 'totalPages']);
      expect(result.page).toBe(1);
      expect(result.size).toBe(2);
      expect(result.totalCount).toBe(21);
      expect(result.totalPages).toBe(11);
      expect(Array.isArray(result.items)).toBe(true);
    });

    it('gives each item camelCase id (GUID string), author and text, passed through unchanged', () => {
      let result: any;
      api.getPage(1, 2).subscribe((r) => (result = r));
      httpMock.expectOne((r) => r.url === '/api/quotes').flush(REAL_PAGE_RESPONSE);

      const first = result.items[0];
      expect(first.id).toBe('06dac256-4ffd-4d8d-8244-33ca7089adc1');
      expect(first.id).toMatch(/^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/);
      expect(first.author).toBe('Steve Jobs');
      expect(first.text).toBe('Innovation distinguishes between a leader and a follower.');
      // The other fields the backend really sends; createdBy is [JsonIgnore] and never appears.
      expect(Object.keys(first).sort()).toEqual(['author', 'category', 'createdAt', 'id', 'isDeleted', 'tag', 'text']);
    });
  });

  describe('4xx/5xx responses at the HTTP boundary', () => {
    it('invalid paging: 400 ValidationProblemDetails reaches the subscriber as HttpErrorResponse with the body intact', () => {
      let error: HttpErrorResponse | undefined;
      api.getPage(0, 101).subscribe({ next: () => undefined, error: (e) => (error = e) });

      httpMock
        .expectOne('/api/quotes?page=0&size=101')
        .flush(REAL_PAGING_VALIDATION_PROBLEM, { status: 400, statusText: 'Bad Request', headers: PROBLEM_JSON });

      expect(error).toBeInstanceOf(HttpErrorResponse);
      expect(error!.status).toBe(400);
      expect(error!.headers.get('Content-Type')).toBe('application/problem+json');
      // ValidationProblemDetails = ProblemDetails (type, title, status) + errors; no detail, no instance.
      expect(error!.error).toEqual(REAL_PAGING_VALIDATION_PROBLEM);
      // The paging error keys are lowercase as written in the endpoint ("page", "size").
      expect(Object.keys(error!.error.errors)).toEqual(['page', 'size']);
    });

    it('existing toApiError: maps the real paging ValidationProblem to its title and per-field errors', () => {
      const mapped = toApiError(
        new HttpErrorResponse({ status: 400, error: REAL_PAGING_VALIDATION_PROBLEM, headers: PROBLEM_JSON }),
      );

      expect(mapped.status).toBe(400);
      expect(mapped.message).toBe('One or more validation errors occurred.');
      expect(mapped.fieldErrors).toEqual(REAL_PAGING_VALIDATION_PROBLEM.errors);
      expect(mapped.retryable).toBe(false);
    });

    it('unknown quote id: 404 with an EMPTY body (not ProblemDetails)', () => {
      let error: HttpErrorResponse | undefined;
      const id = '00000000-0000-0000-0000-000000000000';
      api.getById(id).subscribe({ next: () => undefined, error: (e) => (error = e) });

      // Real response: "HTTP/1.1 404 Not Found", Content-Length: 0, no Content-Type.
      httpMock.expectOne(`/api/quotes/${id}`).flush(null, { status: 404, statusText: 'Not Found' });

      expect(error!.status).toBe(404);
      expect(error!.error).toBeNull();
    });

    it('create without a token: 401 with an EMPTY body and WWW-Authenticate: Bearer (not ProblemDetails)', () => {
      let error: HttpErrorResponse | undefined;
      api.create({ author: '', text: 'x' }).subscribe({ next: () => undefined, error: (e) => (error = e) });

      httpMock.expectOne('/api/quotes').flush(null, {
        status: 401,
        statusText: 'Unauthorized',
        headers: new HttpHeaders({ 'WWW-Authenticate': 'Bearer' }),
      });

      expect(error!.status).toBe(401);
      expect(error!.error).toBeNull();
      expect(error!.headers.get('WWW-Authenticate')).toBe('Bearer');
    });

    it('known backend quirk: a non-numeric page (?page=abc) answers 500 ProblemDetails, not 400', () => {
      // Pinned so the frontend never relies on the server rejecting malformed numbers with 400:
      // the parse failure reaches ExceptionHandlingMiddleware, which turns it into 500.
      let error: HttpErrorResponse | undefined;
      // QuoteApiService.getPage only accepts numbers, so the raw request goes through HttpClient.
      TestBed.inject(HttpClient)
        .get('/api/quotes', { params: { page: 'abc' } })
        .subscribe({ next: () => undefined, error: (e: HttpErrorResponse) => (error = e) });

      httpMock
        .expectOne('/api/quotes?page=abc')
        .flush(REAL_MIDDLEWARE_PROBLEM, { status: 500, statusText: 'Internal Server Error', headers: PROBLEM_JSON });

      expect(error!.status).toBe(500);
      // ProblemDetails from the middleware: title, status, detail, instance, traceId; no type, no errors.
      expect(Object.keys(error!.error).sort()).toEqual(['detail', 'instance', 'status', 'title', 'traceId']);
    });
  });
});
