import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { App } from '../../../app';
import { routes } from '../../../app.routes';
import { makeQuote } from '../../../../testing/quotes';

/** The two comparison pages, rendered through the real App shell, navbar and route config. */
describe('Create quote comparison pages (navbar + routes)', () => {
  let fixture: ComponentFixture<App>;
  let el: HTMLElement;
  let router: Router;
  let httpMock: HttpTestingController;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter(routes, withComponentInputBinding()), provideHttpClient(), provideHttpClientTesting()],
    });
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    fixture = TestBed.createComponent(App);
    el = fixture.nativeElement;
  });

  afterEach(() => httpMock.verify());

  async function go(url: string): Promise<void> {
    await router.navigateByUrl(url);
    await fixture.whenStable();
  }

  const navLink = (label: string) =>
    Array.from(el.querySelectorAll<HTMLAnchorElement>('.app-nav a')).find((a) => a.textContent?.trim() === label)!;

  it('keeps the existing navbar links and adds the two form links', async () => {
    await go('/browse');
    httpMock.match(() => true).forEach((r) => r.flush({ page: 1, size: 10, totalCount: 0, totalPages: 0, items: [] }));
    const links = Array.from(el.querySelectorAll<HTMLAnchorElement>('.app-nav a')).map((a) => [
      a.textContent?.trim(),
      a.getAttribute('href'),
    ]);
    expect(links).toEqual([
      ['Manage', '/quotes'],
      ['Browse', '/browse'],
      ['Original Form (Reactive Forms)', '/create/reactive'],
      ['Signal Form (Preview API)', '/create/signal'],
    ]);
  });

  it('Original Form renders the existing Reactive Forms QuoteForm and highlights only its link', async () => {
    await go('/create/reactive');

    expect(el.querySelector('app-quote-form')).not.toBeNull();
    expect(el.querySelector('app-quote-signal-form')).toBeNull();
    expect(el.querySelector('[data-testid="variant"]')?.textContent).toContain('Reactive Forms');
    expect(navLink('Original Form (Reactive Forms)').classList).toContain('active');
    expect(navLink('Original Form (Reactive Forms)').getAttribute('aria-current')).toBe('page');
    expect(navLink('Signal Form (Preview API)').classList).not.toContain('active');
    expect(navLink('Signal Form (Preview API)').hasAttribute('aria-current')).toBe(false);
    expect(navLink('Manage').classList).not.toContain('active');
  });

  it('Signal Form renders the Signal Forms implementation and highlights only its link', async () => {
    await go('/create/signal');

    expect(el.querySelector('app-quote-signal-form')).not.toBeNull();
    expect(el.querySelector('app-quote-form')).toBeNull();
    expect(navLink('Signal Form (Preview API)').classList).toContain('active');
    expect(navLink('Original Form (Reactive Forms)').classList).not.toContain('active');
  });

  it('switches between the two pages by clicking the navbar links', async () => {
    await go('/create/reactive');
    navLink('Signal Form (Preview API)').click();
    await fixture.whenStable();
    expect(router.url).toBe('/create/signal');
    expect(el.querySelector('app-quote-signal-form')).not.toBeNull();

    navLink('Original Form (Reactive Forms)').click();
    await fixture.whenStable();
    expect(router.url).toBe('/create/reactive');
    expect(el.querySelector('app-quote-form')).not.toBeNull();
  });

  it.each([
    ['/create/reactive', '#author', '#text'],
    ['/create/signal', '#signal-author', '#signal-text'],
  ])('%s posts to /api/quotes and shows the visible "Added a quote" notice', async (url, authorSel, textSel) => {
    await go(url);
    for (const [selector, value] of [[authorSel, 'Tejal'], [textSel, 'Learning Angular Signal Forms.']]) {
      const input = el.querySelector(selector) as HTMLInputElement;
      input.value = value;
      input.dispatchEvent(new Event('input'));
    }
    // '.create-page form': the header's login panel is also a <form>, and comes first in the DOM.
    el.querySelector('.create-page form')!.dispatchEvent(new Event('submit', { cancelable: true }));
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();

    const req = httpMock.expectOne('/api/quotes');
    expect(req.request.body).toEqual({ author: 'Tejal', text: 'Learning Angular Signal Forms.' });
    req.flush(makeQuote(7, { author: 'Tejal' }), { status: 201, statusText: 'Created' });
    await new Promise((resolve) => setTimeout(resolve));
    await fixture.whenStable();

    const notice = el.querySelector('[data-testid="notice"]')!;
    expect(notice.textContent).toContain('Added a quote by Tejal.');
    expect(notice.querySelector('a')?.getAttribute('href')).toBe(`/quotes/${makeQuote(7).id}`);
    // Each form announces its own success; the page notice adds no second live region.
    expect(notice.hasAttribute('role')).toBe(false);
    expect(Array.from(el.querySelectorAll('[role="status"]')).map((r) => r.textContent?.trim())).toEqual([
      'Quote by Tejal added.',
    ]);

    // Switching to the other form starts fresh: the notice belongs to the page that created the quote.
    navLink(url === '/create/signal' ? 'Original Form (Reactive Forms)' : 'Signal Form (Preview API)').click();
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="notice"]')).toBeNull();
  });
});
