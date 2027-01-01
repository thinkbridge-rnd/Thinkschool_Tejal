import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  Injector,
  afterNextRender,
  inject,
  output,
  signal,
  viewChild,
} from '@angular/core';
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

type QuoteField = 'author' | 'text';

/** DOM order of the fields: focus goes to the first invalid one. */
const FIELD_ORDER: readonly QuoteField[] = ['author', 'text'];

@Component({
  selector: 'app-quote-form',
  imports: [ReactiveFormsModule],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './quote-form.html',
})
export class QuoteForm {
  private readonly api = inject(QuoteApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly injector = inject(Injector);
  protected readonly auth = inject(AuthService);

  readonly created = output<Quote>();

  protected readonly rules = QUOTE_RULES;
  protected readonly form = inject(NonNullableFormBuilder).group({
    author: ['', trimmedText(QUOTE_RULES.authorMaxLength)],
    text: ['', trimmedText(QUOTE_RULES.textMaxLength)],
  });

  private readonly authorInput = viewChild.required<ElementRef<HTMLInputElement>>('authorInput');
  private readonly textInput = viewChild.required<ElementRef<HTMLTextAreaElement>>('textInput');

  protected readonly submitting = signal(false);
  protected readonly submitError = signal<string | null>(null);
  /** Text of the polite status region: submitting / success. Empty when there is nothing to say. */
  protected readonly statusMessage = signal('');

  /** A field's error message is shown (and the field marked invalid) once it was touched. */
  protected showError(field: QuoteField): boolean {
    const control = this.form.controls[field];
    return control.touched && control.invalid;
  }

  /** The error (when shown) comes first, so it is read before the hint. */
  protected describedBy(field: QuoteField): string {
    return this.showError(field) ? `${field}-error ${field}-hint` : `${field}-hint`;
  }

  protected submit(): void {
    // Guards against double submits (Enter pressed twice, double click) while a POST is in flight.
    if (this.submitting()) {
      return;
    }

    this.form.markAllAsTouched();
    this.submitError.set(null);
    this.statusMessage.set('');

    if (this.form.invalid) {
      // The focused field's aria-describedby carries the error, so no live announcement is needed.
      this.focusFirstInvalidField();
      return;
    }

    const { author, text } = this.form.getRawValue();
    this.submitting.set(true);
    this.statusMessage.set('Submitting quote…');

    this.api
      .create({ author: author.trim(), text: text.trim() })
      .pipe(
        finalize(() => this.submitting.set(false)),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (quote) => {
          this.form.reset();
          this.statusMessage.set(`Quote by ${quote.author} added.`);
          this.created.emit(quote);
        },
        error: (err: unknown) => {
          this.statusMessage.set('');
          this.showFailure(toApiError(err));
        },
      });
  }

  private showFailure(error: ApiError): void {
    let hasFieldError = false;
    for (const [field, messages] of Object.entries(error.fieldErrors)) {
      const control = this.form.get(field);
      control?.setErrors({ server: messages.join(' ') });
      control?.markAsTouched();
      hasFieldError ||= control !== null;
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

    if (hasFieldError) {
      this.focusFirstInvalidField();
    }
  }

  /**
   * Focuses after the next render, so the error element and the field's aria-invalid /
   * aria-describedby already exist when the screen reader reads the focused field.
   */
  private focusFirstInvalidField(): void {
    afterNextRender(
      () => {
        const field = FIELD_ORDER.find((name) => this.form.controls[name].invalid);
        if (field) {
          const element = field === 'author' ? this.authorInput() : this.textInput();
          element.nativeElement.focus();
        }
      },
      { injector: this.injector },
    );
  }
}
