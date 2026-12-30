import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AuthService } from './auth.service';
import { LoginPanel } from './login-panel';

describe('LoginPanel', () => {
  it.each([
    [401, null, 'Invalid email or password.'],
    [
      502,
      { title: 'The quotes service is unavailable.', status: 502 },
      'The API is unavailable right now.',
    ],
  ])(
    'shows a clear message and creates no session when login fails with %i',
    async (status, body, message) => {
      TestBed.configureTestingModule({
        providers: [provideHttpClient(), provideHttpClientTesting()],
      });
      const httpMock = TestBed.inject(HttpTestingController);
      const fixture = TestBed.createComponent(LoginPanel);
      await fixture.whenStable();
      const element: HTMLElement = fixture.nativeElement;

      for (const [type, value] of [
        ['email', 'reader@piece2.local'],
        ['password', 'wrong'],
      ]) {
        const input = element.querySelector<HTMLInputElement>(`input[type="${type}"]`)!;
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
      element.querySelector('form')!.dispatchEvent(new Event('submit'));
      httpMock.expectOne('/api/auth/login').flush(body, { status, statusText: 'x' });
      await fixture.whenStable();

      expect(element.querySelector('[role="alert"]')?.textContent).toContain(message);
      expect(TestBed.inject(AuthService).isAuthenticated()).toBe(false);
      httpMock.verify();
    },
  );

  it('explains each invalid field, focuses the first one and sends nothing', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(LoginPanel);
    await fixture.whenStable();
    const element: HTMLElement = fixture.nativeElement;
    document.body.appendChild(element);

    element.querySelector('form')!.dispatchEvent(new Event('submit'));
    await fixture.whenStable();

    expect(element.querySelector('#login-email-error')?.textContent).toContain('Email is required.');
    expect(element.querySelector('#login-password-error')?.textContent).toContain('Password is required.');
    expect(document.activeElement?.id).toBe('login-email');
    TestBed.inject(HttpTestingController).verify();
  });
});
