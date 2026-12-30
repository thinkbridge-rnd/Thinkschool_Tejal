import { ChangeDetectionStrategy, Component, effect, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { map } from 'rxjs';
import { AuthService } from './auth.service';
import { LoginPanel } from './login-panel';

const DEFAULT_RETURN_URL = '/quotes';

/**
 * Accepts only an in-app path ("/quotes/..."), so ?returnUrl= cannot send the user to another
 * site ("//evil.example", "https://...") or back to /login itself.
 */
export function safeReturnUrl(value: string | null): string {
  if (!value || !value.startsWith('/') || value.startsWith('//') || value.startsWith('/\\')) {
    return DEFAULT_RETURN_URL;
  }
  return /^\/login(?:[/?#]|$)/.test(value) ? DEFAULT_RETURN_URL : value;
}

/** Route: /login?returnUrl=... Where authGuard sends users who are not logged in. */
@Component({
  selector: 'app-login-page',
  imports: [LoginPanel, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section class="login-page">
      <p class="brand">Quotes Manager</p>
      <div class="login-card">
        <div class="login-intro">
          <h1>Welcome back</h1>
          <p class="muted">Log in to view quote details and manage your quotes.</p>
        </div>
        <app-login-panel />
      </div>
      <a routerLink="/quotes">Continue without logging in</a>
    </section>
  `,
})
export class LoginPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  private readonly returnUrl = toSignal(
    inject(ActivatedRoute).queryParamMap.pipe(map((params) => safeReturnUrl(params.get('returnUrl')))),
    { requireSync: true },
  );

  constructor() {
    // Side effect on a state change: as soon as a session exists (just logged in, or already
    // logged in when /login was opened), continue to the requested page.
    effect(() => {
      if (this.auth.isAuthenticated()) {
        void this.router.navigateByUrl(this.returnUrl());
      }
    });
  }
}
