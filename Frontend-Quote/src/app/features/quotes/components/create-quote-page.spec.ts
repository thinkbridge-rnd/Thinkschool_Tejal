import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter, withComponentInputBinding } from '@angular/router';
import { App } from '../../../app';
import { routes } from '../../../app.routes';
import { AuthService } from '../../../core/auth/auth.service';
import { logIn } from '../../../../testing/auth';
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

  const linkIn = (container: string, label: string) =>
    Array.from(el.querySelectorAll<HTMLAnchorElement>(`${container} a`)).find((a) => a.textContent?.trim() === label)!;
  const navLink = (label: string) => linkIn('.app-nav', label);
  const formLink = (label: string) => linkIn('.form-switch', label);

  it('adds one Create Quote link for users who can write, active on both form pages', async () => {
    await go('/create/reactive');
    const links = () =>
      Array.from(el.querySelectorAll<HTMLAnchorElement>('.app-nav a')).map((a) => [
        a.textContent?.trim(),
        a.getAttribute('href'),
      ]);
    expect(links()).toEqual([
      ['Quotes', '/quotes'],
      ['Browse', '/browse'],
    ]);

    await logIn(TestBed.inject(AuthService), httpMock);
    await fixture.whenStable();
    expect(links()).toEqual([
      ['Quotes', '/quotes'],
      ['Browse', '/browse'],
      ['Create Quote', '/create/reactive'],
    ]);
    for (const url of ['/create/reactive', '/create/signal']) {
      await go(url);
      expect(navLink('Create Quote').classList).toContain('active');
      expect(navLink('Create Quote').getAttribute('aria-current')).toBe('page');
    }
  });

  it('Original Form renders the existing Reactive Forms QuoteForm and highlights only its link', async () => {
    await go('/create/reactive');

    expect(el.querySelector('app-quote-form')).not.toBeNull();
    expect(el.querySelector('app-quote-signal-form')).toBeNull();
    expect(el.querySelector('[data-testid="variant"]')?.textContent).toContain('Reactive Forms');
    expect(formLink('Reactive form').classList).toContain('active');
    expect(formLink('Reactive form').getAttribute('aria-current')).toBe('page');
    expect(formLink('Signal form').classList).not.toContain('active');
    expect(formLink('Signal form').hasAttribute('aria-current')).toBe(false);
    expect(navLink('Quotes').classList).not.toContain('active');
  });

  it('Signal Form renders the Signal Forms implementation and highlights only its link', async () => {
    await go('/create/signal');

    expect(el.querySelector('app-quote-signal-form')).not.toBeNull();
    expect(el.querySelector('app-quote-form')).toBeNull();
    expect(formLink('Signal form').classList).toContain('active');
    expect(formLink('Reactive form').classList).not.toContain('active');
  });

  it('switches between the two pages by clicking the form links', async () => {
    await go('/create/reactive');
    formLink('Signal form').click();
    await fixture.whenStable();
    expect(router.url).toBe('/create/signal');
    expect(el.querySelector('app-quote-signal-form')).not.toBeNull();

    formLink('Reactive form').click();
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
    formLink(url === '/create/signal' ? 'Reactive form' : 'Signal form').click();
    await fixture.whenStable();
    expect(el.querySelector('[data-testid="notice"]')).toBeNull();
  });
});
