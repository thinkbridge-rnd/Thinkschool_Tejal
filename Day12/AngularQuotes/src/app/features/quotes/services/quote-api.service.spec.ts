import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { API_BASE_URL } from '../../../core/http/api-base-url';
import { makePage, makeQuote } from '../../../../testing/quotes';
import { QuoteApiService, normalizeQuote } from './quote-api.service';

describe('QuoteApiService', () => {
  let api: QuoteApiService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: 'http://backend.test/api' },
      ],
    });
    api = TestBed.inject(QuoteApiService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  it('builds URLs from API_BASE_URL and sends page/size query parameters', () => {
    const page = makePage(2, 5, 12);
    let result: unknown;
    api.getPage(2, 5).subscribe((r) => (result = r));

    const req = httpMock.expectOne((r) => r.url === 'http://backend.test/api/quotes');
    expect(req.request.method).toBe('GET');
    expect(req.request.params.get('page')).toBe('2');
    expect(req.request.params.get('size')).toBe('5');
    expect(req.request.urlWithParams).toBe('http://backend.test/api/quotes?page=2&size=5');
    req.flush(page);

    expect(result).toEqual(page);
  });

  it('GETs a single quote by GUID', () => {
    const quote = makeQuote(1);
    api.getById(quote.id).subscribe();
    const req = httpMock.expectOne(`http://backend.test/api/quotes/${quote.id}`);
    expect(req.request.method).toBe('GET');
    req.flush(quote);
  });

  it('encodes the id so a malformed route parameter cannot change the path', () => {
    api.getById('../auth/login').subscribe({ error: () => undefined });
    httpMock.expectOne('http://backend.test/api/quotes/..%2Fauth%2Flogin').flush(null, { status: 404, statusText: 'Not Found' });
  });

  it('POSTs { author, text } to create a quote', () => {
    api.create({ author: 'Ada', text: 'Hello' }).subscribe();
    const req = httpMock.expectOne('http://backend.test/api/quotes');
    expect(req.request.method).toBe('POST');
    expect(req.request.body).toEqual({ author: 'Ada', text: 'Hello' });
    req.flush(makeQuote(1, { author: 'Ada', text: 'Hello' }), { status: 201, statusText: 'Created' });
  });

  it('DELETEs a quote by id', () => {
    const id = makeQuote(3).id;
    api.delete(id).subscribe();
    const req = httpMock.expectOne(`http://backend.test/api/quotes/${id}`);
    expect(req.request.method).toBe('DELETE');
    req.flush(null, { status: 204, statusText: 'No Content' });
  });

  it('treats createdAt without a timezone designator (as read back from SQLite) as UTC', () => {
    // Exact shape observed from the real Day3/Piece2 API: no 'Z' on stored quotes.
    let result: unknown;
    api.getPage(1, 10).subscribe((r) => (result = r));
    httpMock
      .expectOne((r) => r.url === 'http://backend.test/api/quotes')
      .flush(makePage(1, 10, 1, [makeQuote(1, { createdAt: '2026-08-03T13:15:35.42736' })]));

    const createdAt = (result as { items: { createdAt: string }[] }).items[0].createdAt;
    expect(createdAt).toBe('2026-08-03T13:15:35.42736Z');
    expect(new Date(createdAt).toISOString()).toBe('2026-08-03T13:15:35.427Z');
  });
});

describe('normalizeQuote', () => {
  it('leaves values that already carry Z, an offset, or null untouched', () => {
    for (const createdAt of ['2026-12-21T03:06:13.8871818Z', '2026-12-21T08:36:13+05:30', null]) {
      const quote = makeQuote(1, { createdAt });
      expect(normalizeQuote(quote)).toBe(quote);
    }
  });
});
