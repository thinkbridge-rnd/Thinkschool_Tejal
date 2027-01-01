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
  templateUrl: './login-panel.html',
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
