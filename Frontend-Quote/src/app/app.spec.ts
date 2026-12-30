import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { App } from './app';
import { appConfig } from './app.config';
import { AuthService } from './core/auth/auth.service';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideRouter([{ path: '**', children: [] }]), provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  it('renders the header with a link to the login page, and no create link, when logged out', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('h1')?.textContent).toContain('Quotes');
    expect(el.querySelector('.app-menu a.button')?.getAttribute('href')).toMatch(/^\/login/);
    expect(el.querySelector('input[type="password"]')).toBeNull();
    expect(el.querySelector('.app-nav')?.textContent).not.toContain('Create Quote');
  });

  it('opens and closes the small-screen menu', async () => {
    const fixture = TestBed.createComponent(App);
    await fixture.whenStable();
    const toggle = fixture.nativeElement.querySelector('.menu-toggle') as HTMLButtonElement;
    expect(toggle.getAttribute('aria-expanded')).toBe('false');

    toggle.click();
    await fixture.whenStable();
    expect(toggle.getAttribute('aria-expanded')).toBe('true');

    (fixture.nativeElement.querySelector('.app-nav a') as HTMLAnchorElement).click();
    await fixture.whenStable();
    expect(toggle.getAttribute('aria-expanded')).toBe('false');
  });

  it('shows why the session ended, now that the header has no login form', async () => {
    const fixture = TestBed.createComponent(App);
    TestBed.inject(AuthService).clearSession('Your session has expired. Please log in again.');
    await fixture.whenStable();
    expect(fixture.nativeElement.querySelector('[role="alert"]')?.textContent).toContain('expired');
  });

  it('runs without zone.js', () => {
    expect((globalThis as { Zone?: unknown }).Zone).toBeUndefined();
    expect(appConfig.providers.length).toBeGreaterThan(0);
  });
});
