import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { finalize } from 'rxjs';
import { toApiError } from '../http/api-error';
import { AuthService } from './auth.service';

@Component({
  selector: 'app-login-panel',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (auth.isAuthenticated()) {
      <div class="session">
        <span>
          Signed in as <strong>{{ auth.email() }}</strong>
          @if (auth.permissions().length > 0) {
            <span class="muted">({{ auth.permissions().join(', ') }})</span>
          } @else {
            <span class="muted">(read-only)</span>
          }
        </span>
        <button type="button" (click)="logout()" [disabled]="busy()">Log out</button>
      </div>
    } @else {
      <form class="login" [formGroup]="form" (ngSubmit)="login()" novalidate>
        <input type="email" formControlName="email" placeholder="Email" autocomplete="username" aria-label="Email" />
        <input type="password" formControlName="password" placeholder="Password" autocomplete="current-password" aria-label="Password" />
        <button type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Log in' }}</button>
      </form>
      @if (error(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      } @else if (auth.sessionMessage(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      }
    }
  `,
})
export class LoginPanel {
  protected readonly auth = inject(AuthService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected login(): void {
    if (this.busy()) {
      return;
    }
    if (this.form.invalid) {
      this.error.set('Enter a valid email and a password.');
      return;
    }

    const { email, password } = this.form.getRawValue();
    this.busy.set(true);
    this.error.set(null);

    this.auth
      .login(email, password)
      .pipe(
        finalize(() => this.busy.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: () => this.form.reset(),
        error: (err: unknown) => {
          const apiError = toApiError(err);
          this.error.set(apiError.status === 401 ? 'Invalid email or password.' : apiError.message);
        },
      });
  }

  protected logout(): void {
    // Not tied to this component: opening /login destroys it, which would cancel the request.
    this.auth.logout().subscribe();
    // Guards run only on navigation, so an open protected page would otherwise stay visible.
    void this.router.navigateByUrl('/login');
  }
}
