import { ChangeDetectionStrategy, Component, DestroyRef, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { AbstractControl, NonNullableFormBuilder, ReactiveFormsModule, ValidationErrors, ValidatorFn } from '@angular/forms';
import { finalize } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { ApiError, toApiError } from '../../../core/http/api-error';
import { QUOTE_RULES, Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';

/** Mirrors Quote.Validate on the backend: the value is trimmed before both checks. */
export function trimmedText(maxLength: number): ValidatorFn {
  return (control: AbstractControl<string>): ValidationErrors | null => {
    const length = (control.value ?? '').trim().length;
    if (length === 0) {
      return { required: true };
    }
    return length > maxLength ? { maxlength: { requiredLength: maxLength, actualLength: length } } : null;
  };
}

@Component({
  selector: 'app-quote-form',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <h2>Add a quote</h2>
      @if (!auth.isAuthenticated()) {
        <p class="muted">Log in with an account that has the <code>quotes.write</code> permission to add quotes.</p>
      }

      <label for="author">Author</label>
      <input id="author" formControlName="author" />
      @if (form.controls.author.touched && form.controls.author.errors; as errors) {
        <p class="field-error" data-testid="author-error">
          @if (errors['required']) { Author is required. }
          @else if (errors['maxlength']) { Author must be at most {{ rules.authorMaxLength }} characters. }
          @else if (errors['server']) { {{ errors['server'] }} }
        </p>
      }

      <label for="text">Text</label>
      <textarea id="text" formControlName="text" rows="3"></textarea>
      @if (form.controls.text.touched && form.controls.text.errors; as errors) {
        <p class="field-error" data-testid="text-error">
          @if (errors['required']) { Text is required. }
          @else if (errors['maxlength']) { Text must be at most {{ rules.textMaxLength }} characters. }
          @else if (errors['server']) { {{ errors['server'] }} }
        </p>
      }

      @if (submitError(); as message) {
        <p class="error" role="alert">{{ message }}</p>
      }

      <button type="submit" [disabled]="submitting()">{{ submitting() ? 'Saving…' : 'Add quote' }}</button>
    </form>
  `,
})
export class QuoteForm {
  private readonly api = inject(QuoteApiService);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly auth = inject(AuthService);

  readonly created = output<Quote>();

  protected readonly rules = QUOTE_RULES;
  protected readonly form = inject(NonNullableFormBuilder).group({
    author: ['', trimmedText(QUOTE_RULES.authorMaxLength)],
    text: ['', trimmedText(QUOTE_RULES.textMaxLength)],
  });

  protected readonly submitting = signal(false);
  protected readonly submitError = signal<string | null>(null);

  protected submit(): void {
    // Guards against double submits (Enter pressed twice, double click) while a POST is in flight.
    if (this.submitting()) {
      return;
    }

    this.form.markAllAsTouched();
    if (this.form.invalid) {
      return;
    }

    const { author, text } = this.form.getRawValue();
    this.submitting.set(true);
    this.submitError.set(null);

    this.api
      .create({ author: author.trim(), text: text.trim() })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (quote) => {
          this.form.reset();
          this.created.emit(quote);
        },
        error: (err: unknown) => this.showFailure(toApiError(err)),
      });
  }

  private showFailure(error: ApiError): void {
    for (const [field, messages] of Object.entries(error.fieldErrors)) {
      const control = this.form.get(field);
      control?.setErrors({ server: messages.join(' ') });
      control?.markAsTouched();
    }

    switch (error.status) {
      case 401:
        this.submitError.set('Please log in before adding a quote.');
        break;
      case 403:
        this.submitError.set('Your account does not have the quotes.write permission.');
        break;
      case 400:
        this.submitError.set('The server rejected the quote. Fix the highlighted fields.');
        break;
      default:
        this.submitError.set(error.message);
    }
  }
}
