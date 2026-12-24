import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { logIn } from '../../../testing/auth';
import { AuthService } from './auth.service';
import { LoginPage, safeReturnUrl } from './login-page';

@Component({ template: 'target page' })
class Target {}

describe('safeReturnUrl', () => {
  it('keeps in-app paths, including their query string', () => {
    expect(safeReturnUrl('/quotes/00000000-0000-4000-8000-000000000007')).toBe(
      '/quotes/00000000-0000-4000-8000-000000000007',
    );
    expect(safeReturnUrl('/browse?x=1')).toBe('/browse?x=1');
  });

  it('falls back to /quotes for missing, external or looping URLs', () => {
    for (const value of [null, '', 'quotes', '//evil.example', '/\\evil.example', 'https://evil.example', '/login', '/login?returnUrl=%2Fx']) {
      expect(safeReturnUrl(value), String(value)).toBe('/quotes');
    }
  });
});

describe('LoginPage', () => {
  let httpMock: HttpTestingController;
  let harness: RouterTestingHarness;
  let router: Router;

  beforeEach(async () => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([
          { path: 'login', component: LoginPage },
          { path: 'quotes', component: Target },
          { path: 'quotes/:id', component: Target },
        ]),
      ],
    });
    httpMock = TestBed.inject(HttpTestingController);
    router = TestBed.inject(Router);
    harness = await RouterTestingHarness.create();
  });

  afterEach(() => httpMock.verify());

  it('shows the login form, then goes to returnUrl after a successful login', async () => {
    await harness.navigateByUrl('/login?returnUrl=%2Fquotes%2Fabc');
    expect(harness.routeNativeElement?.querySelector('input[type="password"]')).not.toBeNull();

    await logIn(TestBed.inject(AuthService), httpMock);
    await harness.fixture.whenStable();

    expect(router.url).toBe('/quotes/abc');
  });

  it('ignores an external returnUrl', async () => {
    await harness.navigateByUrl('/login?returnUrl=%2F%2Fevil.example');
    await logIn(TestBed.inject(AuthService), httpMock);
    await harness.fixture.whenStable();

    expect(router.url).toBe('/quotes');
  });
});
