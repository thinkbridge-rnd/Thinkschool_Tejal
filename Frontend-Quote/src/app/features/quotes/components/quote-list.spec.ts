import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { authInterceptor } from '../../../core/auth/auth.interceptor';
import { retryInterceptor } from '../../../core/http/retry.interceptor';
import { makePage, makeQuote } from '../../../../testing/quotes';
import { PagedQuotes } from '../models/quote';
import { PAGE_SIZE_STORAGE_KEY, QuoteList } from './quote-list';

describe('QuoteList', () => {
  let fixture: ComponentFixture<QuoteList>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [QuoteList],
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpMock.verify());

  function create(): void {
    fixture = TestBed.createComponent(QuoteList);
    el = fixture.nativeElement;
  }

  function expectPageRequest(page: number, size: number): TestRequest {
    return httpMock.expectOne((r) => r.method === 'GET' && r.urlWithParams === `/api/quotes?page=${page}&size=${size}`);
  }

  async function respond(req: TestRequest, body: PagedQuotes): Promise<void> {
    req.flush(body);
    await fixture.whenStable();
  }

  const text = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';
  const button = (label: string) =>
    Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes(label)) as HTMLButtonElement;
  const quoteCards = () => el.querySelectorAll('[data-testid="quote"]');

  it('shows the loading state, then renders id, author and text of each quote', async () => {
    create();
    const req = expectPageRequest(1, 10);
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="loading"]')).not.toBeNull();

    await respond(req, makePage(1, 10, 3));

    expect(el.querySelector('[data-testid="loading"]')).toBeNull();
    expect(quoteCards().length).toBe(3);
    const first = quoteCards()[0].textContent!;
    expect(first).toContain('Quote text 1');
    expect(first).toContain('Author 1');
    expect(first).toContain(makeQuote(1).id);
    expect(text('[data-testid="range"]')).toBe('Showing 1–3 of 3 quotes');
  });

  it('shows the empty state when the API returns no quotes', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 0));

    expect(text('[data-testid="empty"]')).toContain('No quotes yet');
    expect(text('[data-testid="page-info"]')).toBe('No pages');
    expect(button('Next').disabled).toBe(true);
    expect(button('Previous').disabled).toBe(true);
  });

  it('shows an error with Retry when the API is unreachable, and recovers on retry', async () => {
    create();
    expectPageRequest(1, 10).error(new ProgressEvent('error'), { status: 0, statusText: 'Unknown Error' });
    await fixture.whenStable();

    expect(text('[data-testid="load-error"]')).toContain('Cannot reach the server');
    expect(el.querySelector('[data-testid="loading"]')).toBeNull();

    button('Retry').click();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 2));
    expect(el.querySelector('[data-testid="load-error"]')).toBeNull();
    expect(quoteCards().length).toBe(2);
  });

  it('shows the validation title and each field message for a 400 ValidationProblem', async () => {
    create();
    expectPageRequest(1, 10).flush(
      {
        type: 'https://tools.ietf.org/html/rfc9110#section-15.5.1',
        title: 'One or more validation errors occurred.',
        status: 400,
        errors: { size: ['Size must be between 1 and 100.'] },
      },
      { status: 400, statusText: 'Bad Request', headers: { 'Content-Type': 'application/problem+json' } },
    );
    await fixture.whenStable();

    expect(text('[data-testid="load-error"]')).toContain('One or more validation errors occurred.');
    const fieldErrors = el.querySelectorAll('[data-testid="load-field-errors"] li');
    expect(Array.from(fieldErrors).map((li) => li.textContent?.trim())).toEqual(['Size must be between 1 and 100.']);
  });

  it('shows a friendly message, never the server text, for a 500 ProblemDetails', async () => {
    create();
    expectPageRequest(1, 10).flush(
      { title: 'An unexpected error occurred.', status: 500, detail: 'System.InvalidOperationException at Piece2.Repositories', traceId: 't' },
      { status: 500, statusText: 'Internal Server Error' },
    );
    await fixture.whenStable();

    expect(text('[data-testid="load-error"]')).toContain('The server could not process your request.');
    expect(text('[data-testid="load-error"]')).not.toContain('Piece2');
    expect(el.querySelector('[data-testid="load-field-errors"]')).toBeNull();
  });

  it('recomputes the filtered list when the searchTerm signal changes', async () => {
    create();
    await respond(
      expectPageRequest(1, 10),
      makePage(1, 10, 3, [
        makeQuote(1, { author: 'Ada Lovelace', text: 'Imagination is the discovering faculty.' }),
        makeQuote(2, { author: 'Grace Hopper', text: 'Ships are safe in harbour.' }),
        makeQuote(3, { author: 'Alan Kay', text: 'The best way to predict the future is to invent it.' }),
      ]),
    );
    const search = el.querySelector('input[type="search"]') as HTMLInputElement;

    search.value = 'HOPPER';
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(quoteCards().length).toBe(1);
    expect(quoteCards()[0].textContent).toContain('Grace Hopper');

    search.value = 'future'; // matches on text, not author
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(quoteCards().length).toBe(1);
    expect(quoteCards()[0].textContent).toContain('Alan Kay');

    search.value = 'nothing-matches';
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(text('[data-testid="empty"]')).toContain('No quotes on this page match');

    search.value = '';
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(quoteCards().length).toBe(3);
  });

  it('recomputes the filtered list when the quotes signal changes and the search term does not', async () => {
    create();
    await respond(
      expectPageRequest(1, 10),
      makePage(1, 10, 20, [makeQuote(1, { author: 'Grace Hopper' }), makeQuote(2, { author: 'Ada Lovelace' })]),
    );
    const search = el.querySelector('input[type="search"]') as HTMLInputElement;
    search.value = 'hopper';
    search.dispatchEvent(new Event('input'));
    await fixture.whenStable();
    expect(quoteCards().length).toBe(1);

    // Only the quotes signal changes (next page arrives); the existing term is reapplied automatically.
    button('Next').click();
    await respond(
      expectPageRequest(2, 10),
      makePage(2, 10, 20, [
        makeQuote(11, { author: 'Grace Hopper', text: 'A ship in port is safe.' }),
        makeQuote(12, { author: 'grace hopper', text: 'It is easier to ask forgiveness.' }),
        makeQuote(13, { author: 'Alan Kay' }),
      ]),
    );
    expect(search.value).toBe('hopper');
    expect(quoteCards().length).toBe(2);
    expect(quoteCards()[0].textContent).toContain('A ship in port is safe.');
  });

  it('disables Previous on the first page and Next on the last page', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 25));
    expect(text('[data-testid="page-info"]')).toBe('Page 1 of 3');
    expect(button('Previous').disabled).toBe(true);
    expect(button('Next').disabled).toBe(false);

    button('Last').click();
    await respond(expectPageRequest(3, 10), makePage(3, 10, 25));
    expect(text('[data-testid="page-info"]')).toBe('Page 3 of 3');
    expect(text('[data-testid="range"]')).toBe('Showing 21–25 of 25 quotes');
    expect(button('Next').disabled).toBe(true);
    expect(button('Previous').disabled).toBe(false);

    button('Previous').click();
    await respond(expectPageRequest(2, 10), makePage(2, 10, 25));
    expect(text('[data-testid="page-info"]')).toBe('Page 2 of 3');
  });

  it('resets to page 1 when the page size changes and persists it to localStorage (effect)', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 25));
    button('Next').click();
    await respond(expectPageRequest(2, 10), makePage(2, 10, 25));

    const select = el.querySelector('select') as HTMLSelectElement;
    select.value = '20';
    select.dispatchEvent(new Event('change'));
    await respond(expectPageRequest(1, 20), makePage(1, 20, 25));

    expect(text('[data-testid="page-info"]')).toBe('Page 1 of 2');
    expect(localStorage.getItem(PAGE_SIZE_STORAGE_KEY)).toBe('20');
  });

  it('starts with the stored page size, ignoring invalid stored values', async () => {
    localStorage.setItem(PAGE_SIZE_STORAGE_KEY, '5');
    create();
    await respond(expectPageRequest(1, 5), makePage(1, 5, 1));
    fixture.destroy();

    localStorage.setItem(PAGE_SIZE_STORAGE_KEY, '1000');
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 1));
  });

  it('asks for confirmation before deleting, and cancel sends nothing', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 2));

    button('Delete').click();
    await fixture.whenStable();
    expect(text('.actions span')).toContain('Delete this quote?');

    button('Cancel').click();
    await fixture.whenStable();
    expect(button('Yes, delete')).toBeUndefined();
    httpMock.expectNone((r) => r.method === 'DELETE');
  });

  it('deletes after confirmation, shows success and reloads', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 2));
    const id = makeQuote(1).id;

    button('Delete').click();
    await fixture.whenStable();
    button('Yes, delete').click();
    await fixture.whenStable();
    expect(button('Deleting').disabled).toBe(true);

    httpMock.expectOne(`/api/quotes/${id}`).flush(null, { status: 204, statusText: 'No Content' });
    await respond(expectPageRequest(1, 10), makePage(1, 10, 1, [makeQuote(2)]));

    expect(text('[data-testid="notice"]')).toContain('Deleted the quote by Author 1');
    expect(quoteCards().length).toBe(1);
  });

  it('explains a 403 delete failure without reloading or leaving the button stuck', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 1));

    button('Delete').click();
    await fixture.whenStable();
    button('Yes, delete').click();
    httpMock.expectOne(`/api/quotes/${makeQuote(1).id}`).flush(null, { status: 403, statusText: 'Forbidden' });
    await fixture.whenStable();

    expect(text('[data-testid="notice"]')).toContain('only delete quotes you created');
    expect(button('Delete').disabled).toBe(false);
  });

  it('explains a 401 delete failure', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 1));
    button('Delete').click();
    await fixture.whenStable();
    button('Yes, delete').click();
    httpMock.expectOne(`/api/quotes/${makeQuote(1).id}`).flush(null, { status: 401, statusText: 'Unauthorized' });
    await fixture.whenStable();
    expect(text('[data-testid="notice"]')).toContain('Log in to delete');
  });

  it('steps back a page when the last quote of the last page was deleted', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 11));
    button('Next').click();
    await respond(expectPageRequest(2, 10), makePage(2, 10, 11));

    const lastId = makeQuote(11).id;
    button('Delete').click();
    await fixture.whenStable();
    button('Yes, delete').click();
    httpMock.expectOne(`/api/quotes/${lastId}`).flush(null, { status: 204, statusText: 'No Content' });

    // Page 2 is now past the end: the component must fall back to page 1 instead of showing "empty".
    expectPageRequest(2, 10).flush({ page: 2, size: 10, totalCount: 10, totalPages: 1, items: [] });
    await respond(expectPageRequest(1, 10), makePage(1, 10, 10));

    expect(text('[data-testid="page-info"]')).toBe('Page 1 of 1');
    expect(quoteCards().length).toBe(10);
  });

  it('falls back to page 1 with the empty state when nothing is left at all', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 11));
    button('Next').click();
    await respond(expectPageRequest(2, 10), makePage(2, 10, 11));

    button('Delete').click();
    await fixture.whenStable();
    button('Yes, delete').click();
    httpMock.expectOne(`/api/quotes/${makeQuote(11).id}`).flush(null, { status: 204, statusText: 'No Content' });

    // Meanwhile everything else was deleted elsewhere: totalPages is 0.
    expectPageRequest(2, 10).flush({ page: 2, size: 10, totalCount: 0, totalPages: 0, items: [] });
    await respond(expectPageRequest(1, 10), makePage(1, 10, 0));

    expect(text('[data-testid="empty"]')).toContain('No quotes yet');
    expect(button('Previous').disabled).toBe(true);
  });

  it('shows the created-quote notice without a second live announcement (QuoteForm announces it)', async () => {
    create();
    await respond(expectPageRequest(1, 10), makePage(1, 10, 0));

    for (const [selector, value] of [['#author', 'Ada'], ['#text', 'Hello']]) {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    await fixture.whenStable();

    const createdQuote = makeQuote(1, { author: 'Ada', text: 'Hello' });
    httpMock.expectOne((r) => r.method === 'POST' && r.url === '/api/quotes').flush(createdQuote, { status: 201, statusText: 'Created' });
    await respond(expectPageRequest(1, 10), makePage(1, 10, 1, [createdQuote]));

    const notice = el.querySelector('[data-testid="notice"]')!;
    expect(notice.textContent).toContain('Added a quote by Ada');
    expect(notice.hasAttribute('role')).toBe(false);
    // Exactly one announcement of the success, from the form's status region.
    const announcements = Array.from(el.querySelectorAll('[role="status"]')).map((r) => r.textContent?.trim());
    expect(announcements).toEqual(['Quote by Ada added.']);
  });
});

describe('QuoteList with the app interceptor chain (auth + retry)', () => {
  let fixture: ComponentFixture<QuoteList>;
  let el: HTMLElement;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    localStorage.clear();
    TestBed.configureTestingModule({
      imports: [QuoteList],
      providers: [
        // Same chain as app.config.ts.
        provideHttpClient(withInterceptors([authInterceptor, retryInterceptor])),
        provideHttpClientTesting(),
        provideRouter([]),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(QuoteList);
    el = fixture.nativeElement;
  });

  afterEach(() => {
    httpMock.verify();
    vi.useRealTimers();
  });

  const pageUrl = '/api/quotes?page=1&size=10';
  const expectPage = () => httpMock.expectOne((r) => r.method === 'GET' && r.urlWithParams === pageUrl);
  const unavailable = { status: 503, statusText: 'Service Unavailable' };
  const text = (selector: string) => el.querySelector(selector)?.textContent?.trim() ?? '';

  it('keeps showing "Loading" while retrying, then shows the error with Retry after the last attempt', async () => {
    fixture.detectChanges();

    expectPage().flush(null, unavailable);
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="loading"]')).not.toBeNull(); // retry pending: no error yet
    expect(el.querySelector('[data-testid="load-error"]')).toBeNull();

    await vi.advanceTimersByTimeAsync(500);
    expectPage().flush(null, unavailable);
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="loading"]')).not.toBeNull();

    await vi.advanceTimersByTimeAsync(1000);
    expectPage().flush(null, unavailable);
    fixture.detectChanges();

    // Retries exhausted: the friendly error appears once, with the existing Retry button.
    expect(el.querySelector('[data-testid="loading"]')).toBeNull();
    expect(text('[data-testid="load-error"]')).toContain('The API is unavailable right now.');
    expect(el.querySelector('[data-testid="load-error"] button')?.textContent?.trim()).toBe('Retry');
    await vi.advanceTimersByTimeAsync(60_000);
    httpMock.expectNone(pageUrl);
  });

  it('shows a 4xx error at once, without retrying', async () => {
    fixture.detectChanges();

    expectPage().flush(null, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(text('[data-testid="load-error"]')).toContain('Not found.');
    await vi.advanceTimersByTimeAsync(60_000);
    httpMock.expectNone(pageUrl);
  });
});

describe('QuoteList navigation to the detail page', () => {
  @Component({ template: 'detail stub' })
  class DetailStub {}

  it('navigates to /quotes/:id with the GUID of the clicked quote', async () => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'quotes', component: QuoteList },
          { path: 'quotes/:id', component: DetailStub },
        ]),
      ],
    });
    const httpMock = TestBed.inject(HttpTestingController);
    const harness = await RouterTestingHarness.create('/quotes');
    httpMock.expectOne((r) => r.urlWithParams === '/api/quotes?page=1&size=10').flush(makePage(1, 10, 3));
    await harness.fixture.whenStable();

    const second = makeQuote(2);
    const links = Array.from(harness.routeNativeElement!.querySelectorAll<HTMLAnchorElement>('[data-testid="quote"] a'));
    const view = links.find((a) => a.getAttribute('href') === `/quotes/${second.id}`)!;
    expect(view.textContent?.trim()).toBe('View');

    view.click();
    await harness.fixture.whenStable();

    expect(TestBed.inject(Router).url).toBe(`/quotes/${second.id}`);
    expect(harness.routeNativeElement?.textContent).toBe('detail stub');
    httpMock.verify();
  });
});
