import { formatDate } from '@angular/common';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Observable, Subject, of } from 'rxjs';
import { makePage, makeQuote } from '../../../../testing/quotes';
import { PagedQuotes, Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';
import { QuoteBrowser } from './quote-browser';

describe('QuoteBrowser (real QuoteApiService + HttpTestingController)', () => {
  let fixture: ComponentFixture<QuoteBrowser>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      imports: [QuoteBrowser],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteBrowser);
    el = fixture.nativeElement;
  });

  afterEach(() => httpMock.verify());

  const byTestId = (id: string) => el.querySelector(`[data-testid="${id}"]`);
  const textOf = (id: string) => byTestId(id)?.textContent?.replace(/\s+/g, ' ').trim() ?? '';
  const items = () => Array.from(el.querySelectorAll<HTMLButtonElement>('[data-testid="list-item"]'));
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes(label)) as HTMLButtonElement;

  function expectList(page: number): TestRequest {
    return httpMock.expectOne((r) => r.method === 'GET' && r.urlWithParams === `/api/quotes?page=${page}&size=10`);
  }

  function expectDetail(id: string): TestRequest {
    return httpMock.expectOne((r) => r.method === 'GET' && r.url === `/api/quotes/${id}`);
  }

  async function loadList(body: PagedQuotes): Promise<void> {
    expectList(body.page).flush(body);
    await fixture.whenStable();
  }

  it('shows a loading indicator, then renders the list from a successful response', async () => {
    const req = expectList(1);
    await fixture.whenStable();
    expect(byTestId('list-loading')).not.toBeNull();

    req.flush(makePage(1, 10, 3));
    await fixture.whenStable();

    expect(byTestId('list-loading')).toBeNull();
    expect(items()).toHaveLength(3);
    items().forEach((item, i) => {
      expect(item.textContent).toContain(`“Quote text ${i + 1}”`);
      expect(item.textContent).toContain(`— Author ${i + 1}`);
    });
    expect(textOf('page-info')).toBe('Page 1 of 1');
    expect(textOf('detail-placeholder')).toContain('Select a quote');
  });

  it('shows the empty state when items is empty', async () => {
    await loadList(makePage(1, 10, 0));

    expect(items()).toHaveLength(0);
    expect(textOf('list-empty')).toBe('No quotes to show yet.');
    expect(textOf('page-info')).toBe('No pages');
  });

  it('shows the list error, and clears it when the retry starts', async () => {
    expectList(1).flush(null, { status: 500, statusText: 'Internal Server Error' });
    await fixture.whenStable();

    expect(textOf('list-error')).toContain('Could not load quotes.');
    expect(byTestId('list-loading')).toBeNull(); // not stuck loading

    button('Retry').click();
    await fixture.whenStable();
    expect(byTestId('list-error')).toBeNull(); // cleared as soon as the new request starts
    expect(byTestId('list-loading')).not.toBeNull();

    await loadList(makePage(1, 10, 1));
    expect(items()).toHaveLength(1);
  });

  it('reports a network failure (status 0) on the list', async () => {
    expectList(1).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
    await fixture.whenStable();
    expect(textOf('list-error')).toContain('Cannot reach the server');
  });

  it('lists the field messages of a 400 ValidationProblem under the list error', async () => {
    expectList(1).flush(
      {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { size: ['Size must be between 1 and 100.'] },
      },
      { status: 400, statusText: 'Bad Request' },
    );
    await fixture.whenStable();

    expect(textOf('list-error')).toContain('Could not load quotes. One or more validation errors occurred.');
    expect(textOf('list-field-errors')).toBe('Size must be between 1 and 100.');
  });

  it('pages with page/size query parameters and respects the boundaries', async () => {
    await loadList(makePage(1, 10, 15));
    expect(button('Previous').disabled).toBe(true);
    expect(button('Next').disabled).toBe(false);

    button('Next').click();
    await loadList(makePage(2, 10, 15));

    expect(textOf('page-info')).toBe('Page 2 of 2');
    expect(button('Next').disabled).toBe(true);
    expect(items()).toHaveLength(5);
  });

  it('falls back to the last real page when the requested page no longer exists', async () => {
    await loadList(makePage(1, 10, 11));
    button('Next').click();

    // Page 2's only quote was deleted meanwhile: the API answers 200 with no items and totalPages 1.
    expectList(2).flush({ page: 2, size: 10, totalCount: 10, totalPages: 1, items: [] });
    await fixture.whenStable();
    expect(byTestId('list-empty')).toBeNull(); // not "No quotes to show yet" while quotes exist

    await loadList(makePage(1, 10, 10));
    expect(items()).toHaveLength(10);
    expect(textOf('page-info')).toBe('Page 1 of 1');
  });

  it('loads the selected quote by GUID and shows its details', async () => {
    const quote = makeQuote(2, { tag: 'innovation', category: 'modern' });
    await loadList(makePage(1, 10, 3));

    items()[1].click();
    await fixture.whenStable();
    expect(byTestId('detail-loading')).not.toBeNull();
    expect(items()[1].getAttribute('aria-pressed')).toBe('true');

    expectDetail(quote.id).flush(quote);
    await fixture.whenStable();

    const detail = textOf('detail');
    expect(detail).toContain('Quote text 2');
    expect(detail).toContain('Author 2');
    expect(detail).toContain(quote.id);
    expect(detail).toContain('innovation');
    expect(detail).toContain('modern');
  });

  it('treats a createdAt without a timezone suffix as UTC', async () => {
    const raw = '2026-08-03T13:15:35.42736'; // exact shape the SQLite-backed API returns
    const quote = makeQuote(1, { createdAt: raw });
    await loadList(makePage(1, 10, 1, [quote]));

    items()[0].click();
    expectDetail(quote.id).flush(quote);
    await fixture.whenStable();

    // textOf collapses whitespace, including the narrow no-break space DatePipe puts before AM/PM.
    const expected = formatDate(new Date(`${raw}Z`), 'medium', 'en-US').replace(/\s+/g, ' ');
    expect(textOf('detail-created')).toBe(expected);
  });

  it('handles a 404 detail as "not found", not as a quote', async () => {
    await loadList(makePage(1, 10, 1));

    items()[0].click();
    expectDetail(makeQuote(1).id).flush(null, { status: 404, statusText: 'Not Found' }); // empty body, like the API
    await fixture.whenStable();

    expect(textOf('detail-not-found')).toContain('Quote not found');
    expect(byTestId('detail')).toBeNull();
    expect(byTestId('detail-loading')).toBeNull();
  });

  it('shows a retryable detail error for other failures and clears it on retry', async () => {
    const quote = makeQuote(1);
    await loadList(makePage(1, 10, 1, [quote]));

    items()[0].click();
    expectDetail(quote.id).flush(null, { status: 503, statusText: 'Service Unavailable' });
    await fixture.whenStable();
    expect(textOf('detail-error')).toContain('Could not load this quote.');

    button('Retry').click();
    await fixture.whenStable();
    expect(byTestId('detail-error')).toBeNull();
    expectDetail(quote.id).flush(quote);
    await fixture.whenStable();
    expect(textOf('detail')).toContain('Quote text 1');
  });

  it('cancels the older detail request when another quote is selected', async () => {
    const [a, b] = [makeQuote(1), makeQuote(2)];
    await loadList(makePage(1, 10, 2, [a, b]));

    items()[0].click(); // select A
    const reqA = expectDetail(a.id);
    items()[1].click(); // select B before A answers
    const reqB = expectDetail(b.id);

    expect(reqA.cancelled).toBe(true); // switchMap unsubscribed: A can no longer deliver
    reqB.flush(b);
    await fixture.whenStable();

    expect(textOf('detail')).toContain('Quote text 2');
    expect(items()[1].getAttribute('aria-pressed')).toBe('true');
    expect(items()[0].getAttribute('aria-pressed')).toBe('false');
  });
});

describe('QuoteBrowser stale-response race (responses arrive out of order)', () => {
  /** Hands out one Subject per detail request so the test decides when each one answers. */
  class ControlledQuoteApi {
    readonly pending = new Map<string, Subject<Quote>>();

    getPage(page: number, size: number): Observable<PagedQuotes> {
      return of(makePage(page, size, 2, [makeQuote(1), makeQuote(2)]));
    }

    getById(id: string): Observable<Quote> {
      const response = new Subject<Quote>();
      this.pending.set(id, response);
      return response;
    }
  }

  it('keeps B when A answers after B', async () => {
    const api = new ControlledQuoteApi();
    TestBed.configureTestingModule({
      imports: [QuoteBrowser],
      providers: [{ provide: QuoteApiService, useValue: api }],
    });
    const fixture = TestBed.createComponent(QuoteBrowser);
    const el: HTMLElement = fixture.nativeElement;
    await fixture.whenStable();

    const [a, b] = [makeQuote(1), makeQuote(2)];
    const items = () => el.querySelectorAll<HTMLButtonElement>('[data-testid="list-item"]');
    const detail = () => el.querySelector('[data-testid="detail"]')?.textContent ?? '';

    items()[0].click(); // user selects A
    items()[1].click(); // ...then B, before A finished

    api.pending.get(b.id)!.next(b); // B finishes first
    await fixture.whenStable();
    expect(detail()).toContain('Quote text 2');

    api.pending.get(a.id)!.next(a); // A finishes later
    await fixture.whenStable();

    expect(detail()).toContain('Quote text 2'); // still B
    expect(detail()).not.toContain('Quote text 1');
    expect(api.pending.get(a.id)!.observed).toBe(false); // nobody listens to A any more
  });
});
