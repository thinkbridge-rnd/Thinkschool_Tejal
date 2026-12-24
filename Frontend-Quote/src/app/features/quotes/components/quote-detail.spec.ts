import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { makeQuote } from '../../../../testing/quotes';
import { QuoteDetail } from './quote-detail';

describe('QuoteDetail', () => {
  let harness: RouterTestingHarness;
  let httpMock: HttpTestingController;
  const quote = makeQuote(7, { createdAt: null, tag: 'stoic', category: 'classic' });

  const el = () => harness.routeNativeElement as HTMLElement;
  const settle = () => harness.fixture.whenStable();

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        // The guard is covered in auth.guard.spec / app.routes.spec; here only the component.
        provideRouter([{ path: 'quotes/:id', component: QuoteDetail }]),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    harness = await RouterTestingHarness.create();
    await harness.navigateByUrl(`/quotes/${quote.id}`);
    await settle();
  });

  afterEach(() => httpMock.verify());

  it('reads the :id route parameter and requests exactly that GUID', () => {
    const req = httpMock.expectOne(`/api/quotes/${quote.id}`);
    expect(req.request.method).toBe('GET');
    req.flush(quote);
  });

  it('loads and renders the selected quote', async () => {
    expect(el().querySelector('[data-testid="loading"]')).not.toBeNull();
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await settle();

    const card = el().querySelector('[data-testid="quote"]')!.textContent!;
    expect(card).toContain('Quote text 7');
    expect(card).toContain('Author 7');
    expect(card).toContain(quote.id);
    expect(card).toContain('Unknown'); // createdAt null for older quotes
    expect(card).toContain('stoic (classic)');
  });

  it('shows "not found" for a 404', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 404, statusText: 'Not Found' });
    await settle();
    expect(el().querySelector('[data-testid="not-found"]')).not.toBeNull();
    expect(el().querySelector('button')).toBeNull(); // retrying a 404 is pointless
  });

  it('shows a retryable error for a server failure and recovers', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 503, statusText: 'Unavailable' });
    await settle();
    expect(el().querySelector('[data-testid="error"]')?.textContent).toContain('unavailable');

    (el().querySelector('button') as HTMLButtonElement).click();
    await settle();
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await settle();
    expect(el().querySelector('[data-testid="quote"]')).not.toBeNull();
  });

  it('shows a friendly message for an empty-body 403', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 403, statusText: 'Forbidden' });
    await settle();
    expect(el().querySelector('[data-testid="error"]')?.textContent).toContain('You do not have permission to do that.');
  });

  it('loads the new quote when the route parameter changes on the same component', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await settle();
    const before = harness.routeNativeElement;

    const other = makeQuote(8);
    await harness.navigateByUrl(`/quotes/${other.id}`);
    await settle();
    httpMock.expectOne(`/api/quotes/${other.id}`).flush(other);
    await settle();
    expect(el().textContent).toContain('Quote text 8');
    expect(harness.routeNativeElement).toBe(before); // reused, not recreated
  });

  it('rejects an id that is not a GUID without calling the API', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await settle();

    await harness.navigateByUrl('/quotes/not-a-guid');
    await settle();

    httpMock.expectNone(() => true);
    expect(el().querySelector('[data-testid="invalid-id"]')).not.toBeNull();
    expect(el().querySelector('[data-testid="quote"]')).toBeNull();
  });
});
