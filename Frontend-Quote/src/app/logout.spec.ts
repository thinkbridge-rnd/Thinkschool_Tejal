import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { logIn } from '../testing/auth';
import { makePage, makeQuote } from '../testing/quotes';
import { App } from './app';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth/auth.interceptor';
import { AuthService } from './core/auth/auth.service';

describe('Logging out from the header on a quote page', () => {
  const quote = makeQuote(7);
  let httpMock: HttpTestingController;
  let router: Router;
  let auth: AuthService;
  let fixture: ComponentFixture<App>;

  const quoteArticle = () => fixture.nativeElement.querySelector('[data-testid="quote"]');

  async function clickLogout(): Promise<void> {
    fixture.nativeElement.querySelector('.session button').click();
    await fixture.whenStable();
  }

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        provideRouter(routes),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    auth = TestBed.inject(AuthService);
    fixture = TestBed.createComponent(App);

    await logIn(auth, httpMock);
    await router.navigateByUrl(`/quotes/${quote.id}`);
    await fixture.whenStable();
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await fixture.whenStable();
    expect(quoteArticle()).not.toBeNull();
  });

  afterEach(() => httpMock.verify());

  it('shows the login page at once, without cancelling the request that revokes the session', async () => {
    await clickLogout();

    // The server has not answered yet.
    const req = httpMock.expectOne('/api/auth/logout');
    expect(auth.isAuthenticated()).toBe(false);
    expect(router.url).toBe('/login');
    expect(quoteArticle()).toBeNull();
    expect(req.cancelled).toBe(false);
    expect(req.request.body).toEqual({ refreshToken: 'refresh-1' });

    req.flush(null, { status: 204, statusText: 'No Content' });
    await fixture.whenStable();
    expect(router.url).toBe('/login');
  });

  it('asks for login when the quote is reopened, even if the logout request failed', async () => {
    await clickLogout();
    httpMock.expectOne('/api/auth/logout').flush(null, { status: 503, statusText: 'Unavailable' });

    await router.navigateByUrl('/quotes');
    httpMock.expectOne((r) => r.url === '/api/quotes').flush(makePage(1, 10, 1));
    await router.navigateByUrl(`/quotes/${quote.id}`);

    expect(router.url).toBe(`/login?returnUrl=%2Fquotes%2F${quote.id}`);
  });
});
