import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { makeQuote } from '../../../../testing/quotes';
import { QuoteDetail } from './quote-detail';

describe('QuoteDetail', () => {
  let fixture: ComponentFixture<QuoteDetail>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;
  const quote = makeQuote(7, { createdAt: null, tag: 'stoic', category: 'classic' });

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [QuoteDetail],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteDetail);
    fixture.componentRef.setInput('id', quote.id);
    el = fixture.nativeElement;
    await fixture.whenStable();
  });

  afterEach(() => httpMock.verify());

  it('loads and renders the selected quote', async () => {
    expect(el.querySelector('[data-testid="loading"]')).not.toBeNull();
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await fixture.whenStable();

    const card = el.querySelector('[data-testid="quote"]')!.textContent!;
    expect(card).toContain('Quote text 7');
    expect(card).toContain('Author 7');
    expect(card).toContain(quote.id);
    expect(card).toContain('Unknown'); // createdAt null for older quotes
    expect(card).toContain('stoic (classic)');
  });

  it('shows "not found" for a 404', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="not-found"]')).not.toBeNull();
    expect(el.querySelector('button')).toBeNull(); // retrying a 404 is pointless
  });

  it('shows a retryable error for a server failure and recovers', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 503, statusText: 'Unavailable' });
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="error"]')?.textContent).toContain('unavailable');

    (el.querySelector('button') as HTMLButtonElement).click();
    await fixture.whenStable();
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="quote"]')).not.toBeNull();
  });

  it('shows a friendly message for an empty-body 403', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(null, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="error"]')?.textContent).toContain('You do not have permission to do that.');
  });

  it('loads the new quote when the id input changes', async () => {
    httpMock.expectOne(`/api/quotes/${quote.id}`).flush(quote);
    await fixture.whenStable();

    const other = makeQuote(8);
    fixture.componentRef.setInput('id', other.id);
    await fixture.whenStable();
    httpMock.expectOne(`/api/quotes/${other.id}`).flush(other);
    await fixture.whenStable();
    expect(el.textContent).toContain('Quote text 8');
  });
});
