import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, inject, signal, viewChild } from '@angular/core';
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
        <div class="session-user">
          <span><span class="visually-hidden">Signed in as </span><strong>{{ auth.email() }}</strong></span>
          <span class="muted">{{ auth.permissions().length > 0 ? auth.permissions().join(', ') : 'read-only' }}</span>
        </div>
        <button type="button" (click)="logout()" [disabled]="busy()">Log out</button>
      </div>
    } @else {
      @if (error(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      } @else if (auth.sessionMessage(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      }
      <form class="login" [formGroup]="form" (ngSubmit)="login()" novalidate>
        <div class="field">
          <label for="login-email">Email</label>
          <input
            #emailInput
            id="login-email"
            type="email"
            formControlName="email"
            autocomplete="username"
            aria-required="true"
            [attr.aria-invalid]="showError('email') ? 'true' : null"
            [attr.aria-describedby]="showError('email') ? 'login-email-error' : null"
          />
          @if (showError('email')) {
            <p id="login-email-error" class="field-error">
              {{ form.controls.email.hasError('required') ? 'Email is required.' : 'Enter a valid email address.' }}
            </p>
          }
        </div>
        <div class="field">
          <label for="login-password">Password</label>
          <input
            #passwordInput
            id="login-password"
            type="password"
            formControlName="password"
            autocomplete="current-password"
            aria-required="true"
            [attr.aria-invalid]="showError('password') ? 'true' : null"
            [attr.aria-describedby]="showError('password') ? 'login-password-error' : null"
          />
          @if (showError('password')) {
            <p id="login-password-error" class="field-error">Password is required.</p>
          }
        </div>
        <button type="submit" [disabled]="busy()">{{ busy() ? 'Signing in…' : 'Log in' }}</button>
      </form>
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

  private readonly emailInput = viewChild<ElementRef<HTMLInputElement>>('emailInput');
  private readonly passwordInput = viewChild<ElementRef<HTMLInputElement>>('passwordInput');

  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  /** A field's error message is shown (and the field marked invalid) once it was touched. */
  protected showError(field: 'email' | 'password'): boolean {
    const control = this.form.controls[field];
    return control.touched && control.invalid;
  }

  protected login(): void {
    if (this.busy()) {
      return;
    }
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.error.set(null);
      const firstInvalid = this.form.controls.email.invalid ? this.emailInput() : this.passwordInput();
      firstInvalid?.nativeElement.focus();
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
