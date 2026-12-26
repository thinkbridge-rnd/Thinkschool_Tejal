import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { logIn } from '../../../testing/auth';
import { makePage, makeQuote } from '../../../testing/quotes';
import { QuoteApiService } from '../../features/quotes/services/quote-api.service';
import { API_BASE_URL } from '../http/api-base-url';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

const BASE_URL = 'https://proxy.example.net/api';

describe('authInterceptor with an absolute API URL on another origin', () => {
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: BASE_URL },
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    await logIn(TestBed.inject(AuthService), httpMock, BASE_URL);
  });

  afterEach(() => httpMock.verify());

  it('adds the bearer token to list, create and delete requests from QuoteApiService', () => {
    const api = TestBed.inject(QuoteApiService);
    const expected = `Bearer ${TestBed.inject(AuthService).accessToken()}`;
    const quote = makeQuote(1);

    api.getPage(1, 10).subscribe();
    api.create({ author: 'Ada', text: 'Hello' }).subscribe();
    api.delete(quote.id).subscribe();

    const list = httpMock.expectOne(`${BASE_URL}/quotes?page=1&size=10`);
    const create = httpMock.expectOne({ method: 'POST', url: `${BASE_URL}/quotes` });
    const remove = httpMock.expectOne({ method: 'DELETE', url: `${BASE_URL}/quotes/${quote.id}` });
    for (const { request } of [list, create, remove]) {
      expect(request.headers.get('Authorization'), request.method).toBe(expected);
    }

    list.flush(makePage(1, 10, 1));
    create.flush(quote, { status: 201, statusText: 'Created' });
    remove.flush(null, { status: 204, statusText: 'No Content' });
  });

  it.each([
    'https://proxy.example.net/api-other/quotes',
    'https://proxy.example.net.evil.example/api/quotes',
    'http://proxy.example.net/api/quotes',
    '/api/quotes',
  ])('sends no token to the lookalike URL %s', (url) => {
    TestBed.inject(HttpClient).get(url).subscribe();

    const req = httpMock.expectOne(url);
    expect(req.request.headers.has('Authorization')).toBe(false);
    req.flush({});
  });
});
