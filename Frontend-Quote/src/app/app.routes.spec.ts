import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Route, Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { logIn } from '../testing/auth';
import { makePage, makeQuote } from '../testing/quotes';
import { routes } from './app.routes';
import { authGuard } from './core/auth/auth.guard';
import { AuthService } from './core/auth/auth.service';
import { LoginPage } from './core/auth/login-page';
import { QuoteDetail } from './features/quotes/components/quote-detail';
import { QuoteList } from './features/quotes/components/quote-list';

const route = (path: string): Route => routes.find((r) => r.path === path)!;

describe('app routes (configuration)', () => {
  it('lazy-loads the list, the detail page and the login page instead of importing them eagerly', async () => {
    for (const path of ['quotes', 'quotes/:id', 'login']) {
      expect(route(path).component, path).toBeUndefined();
      expect(route(path).loadComponent, path).toBeTypeOf('function');
    }

    // The loaders resolve to the right standalone components.
    expect(await route('quotes').loadComponent!()).toBe(QuoteList);
    expect(await route('quotes/:id').loadComponent!()).toBe(QuoteDetail);
    expect(await route('login').loadComponent!()).toBe(LoginPage);
  });

  it('guards only the detail page', () => {
    expect(route('quotes/:id').canActivate).toEqual([authGuard]);
    expect(route('quotes').canActivate).toBeUndefined();
    expect(route('login').canActivate).toBeUndefined();
  });
});

describe('app routes (navigation through the real route table)', () => {
  let httpMock: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;
  const quote = makeQuote(7);

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter(routes)],
    });
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => httpMock.verify());

  it('sends a logged-out user from /quotes/:id to /login?returnUrl=… without calling the API', async () => {
    await harness.navigateByUrl(`/quotes/${quote.id}`);

    expect(router.url).toBe(`/login?returnUrl=%2Fquotes%2F${quote.id}`);
    expect(harness.routeNativeElement?.querySelector('h1')?.textContent).toBe('Welcome back');
    httpMock.expectNone(`/api/quotes/${quote.id}`);
  });

  it('opens the detail page for a logged-in user and fetches the quote by its GUID', async () => {
    await logIn(TestBed.inject(AuthService), httpMock);

    await harness.navigateByUrl(`/quotes/${quote.id}`);
    expect(router.url).toBe(`/quotes/${quote.id}`);

    const req = httpMock.expectOne(`/api/quotes/${quote.id}`);
    expect(req.request.method).toBe('GET');
    req.flush(quote);
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement?.querySelector('[data-testid="quote"]')?.textContent).toContain('Quote text 7');
  });

  it('returns to the requested quote after logging in on /login', async () => {
    await harness.navigateByUrl(`/quotes/${quote.id}`);
    expect(router.url).toContain('/login');

    await logIn(TestBed.inject(AuthService), httpMock);
    await harness.fixture.whenStable();

    expect(router.url).toBe(`/quotes/${quote.id}`);
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await harness.fixture.whenStable();
    expect(harness.routeNativeElement?.textContent).toContain('Author 7');
  });

  it('keeps the list public', async () => {
    await harness.navigateByUrl('/quotes');

    expect(router.url).toBe('/quotes');
    httpMock.expectOne((r) => r.urlWithParams === '/api/quotes?page=1&size=10').flush(makePage(1, 10, 1));
  });
});
