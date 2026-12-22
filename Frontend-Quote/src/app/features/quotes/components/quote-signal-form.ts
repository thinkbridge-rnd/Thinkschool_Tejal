import {
  ChangeDetectionStrategy,
  Component,
  Injector,
  afterNextRender,
  computed,
  inject,
  output,
  signal,
} from '@angular/core';
import {
  FieldTree,
  FormField,
  FormRoot,
  TreeValidationResult,
  ValidationError,
  form,
  schema,
  validate,
} from '@angular/forms/signals';
import { firstValueFrom } from 'rxjs';
import { AuthService } from '../../../core/auth/auth.service';
import { ApiError, toApiError } from '../../../core/http/api-error';
import { CreateQuoteRequest, QUOTE_RULES, Quote } from '../models/quote';
import { QuoteApiService } from '../services/quote-api.service';

/**
 * The form model is exactly the POST body (`author` and `text`, nothing else): derived from
 * CreateQuoteRequest, minus `readonly` because Signal Forms writes the model.
 */
type QuoteModel = { -readonly [K in keyof CreateQuoteRequest]: CreateQuoteRequest[K] };

const EMPTY_QUOTE: QuoteModel = { author: '', text: '' };

/**
 * The characters .NET's string.Trim() removes (char.IsWhiteSpace): U+0009–U+000D, U+0085 and the
 * Unicode space/line/paragraph separators. JavaScript's trim() differs: it keeps U+0085 and removes
 * U+FEFF, so a value of only U+0085 would pass a trim()-based check and then get a 400.
 */
const DOTNET_EDGE_WHITESPACE =
  /^[\u0009-\u000D\u0020\u0085\u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000]+|[\u0009-\u000D\u0020\u0085\u00A0\u1680\u2000-\u200A\u2028\u2029\u202F\u205F\u3000]+$/g;

/** Trims exactly like the backend's string.Trim(). */
export function trimLikeBackend(value: string): string {
  return (value ?? '').replace(DOTNET_EDGE_WHITESPACE, '');
}

/**
 * Mirrors Quote.Validate on the backend: trim first, then "not empty" and "at most max".
 * The built-in `required()` / `maxLength()` are not used: `required()` accepts a whitespace-only
 * string and `maxLength()` measures the untrimmed value, so neither matches the backend.
 */
export function trimmedTextError(
  value: string,
  label: string,
  maxLength: number,
): ValidationError.WithoutFieldTree | undefined {
  const length = trimLikeBackend(value).length;
  if (length === 0) {
    return { kind: 'required', message: `${label} is required.` };
  }
  if (length > maxLength) {
    return { kind: 'maxLength', message: `${label} must be at most ${maxLength} characters.` };
  }
  return undefined;
}

export const quoteSchema = schema<QuoteModel>((quote) => {
  validate(quote.author, ({ value }) => trimmedTextError(value(), 'Author', QUOTE_RULES.authorMaxLength));
  validate(quote.text, ({ value }) => trimmedTextError(value(), 'Text', QUOTE_RULES.textMaxLength));
});

type QuoteFieldName = keyof QuoteModel;

/** DOM order of the fields: focus goes to the first invalid one. */
const FIELD_ORDER: readonly QuoteFieldName[] = ['author', 'text'];

/**
 * Create Quote form built with the Signal Forms preview API (@angular/forms/signals), kept beside
 * the original Reactive Forms QuoteForm for comparison. It posts the same CreateQuoteRequest and
 * uses the same messages and ARIA wiring; known differences from QuoteForm are listed in
 * Week-3/Day14/Piece2/evidence.md (request not cancelled on destroy; backend-exact trimming).
 */
@Component({
  selector: 'app-quote-signal-form',
  imports: [FormRoot, FormField],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <!-- FormRoot sets novalidate, prevents the native submit and calls submit() with the options below. -->
    <form [formRoot]="quoteForm">
      <h2>Add a quote</h2>
      @if (!auth.isAuthenticated()) {
        <p class="muted">Log in with an account that has the <code>quotes.write</code> permission to add quotes.</p>
      }

      <label for="signal-author">Author</label>
      <p id="signal-author-hint" class="field-hint">Required. Up to {{ rules.authorMaxLength }} characters.</p>
      <input
        id="signal-author"
        [formField]="quoteForm.author"
        aria-required="true"
        [attr.aria-invalid]="showError('author') ? 'true' : null"
        [attr.aria-describedby]="describedBy('author')"
      />
      @if (showError('author')) {
        <p id="signal-author-error" class="field-error" data-testid="author-error">{{ errorMessage('author') }}</p>
      }

      <label for="signal-text">Text</label>
      <p id="signal-text-hint" class="field-hint">Required. Up to {{ rules.textMaxLength }} characters.</p>
      <textarea
        id="signal-text"
        [formField]="quoteForm.text"
        rows="3"
        aria-required="true"
        [attr.aria-invalid]="showError('text') ? 'true' : null"
        [attr.aria-describedby]="describedBy('text')"
      ></textarea>
      @if (showError('text')) {
        <p id="signal-text-error" class="field-error" data-testid="text-error">{{ errorMessage('text') }}</p>
      }

      <!-- Persistent live regions, as in QuoteForm: status for progress/success, alert for failures. -->
      <div role="alert" data-testid="form-alert">
        @if (submitError(); as message) {
          <p class="error">{{ message }}</p>
        }
      </div>
      <p role="status" class="visually-hidden" data-testid="form-status">{{ statusMessage() }}</p>

      <p class="muted form-state" data-testid="form-state">
        Form state: {{ quoteForm().dirty() ? 'dirty' : 'pristine' }} ·
        {{ quoteForm().touched() ? 'touched' : 'untouched' }} ·
        {{ quoteForm().valid() ? 'valid' : 'invalid' }}
      </p>

      <button type="submit" [disabled]="submitting()">{{ submitting() ? 'Saving…' : 'Add quote' }}</button>
    </form>
  `,
})
export class QuoteSignalForm {
  private readonly api = inject(QuoteApiService);
  private readonly injector = inject(Injector);
  protected readonly auth = inject(AuthService);

  readonly created = output<Quote>();

  protected readonly rules = QUOTE_RULES;
  private readonly model = signal<QuoteModel>({ ...EMPTY_QUOTE });

  protected readonly quoteForm = form(this.model, quoteSchema, {
    submission: {
      action: () => this.save(),
      onInvalid: () => {
        this.submitError.set(null);
        this.statusMessage.set('');
        this.focusFirstInvalidField();
      },
    },
  });

  /** True while the POST is in flight; submit() itself refuses a second concurrent submit. */
  protected readonly submitting = computed(() => this.quoteForm().submitting());
  protected readonly submitError = signal<string | null>(null);
  /** Text of the polite status region: submitting / success. Empty when there is nothing to say. */
  protected readonly statusMessage = signal('');

  protected showError(name: QuoteFieldName): boolean {
    const state = this.quoteForm[name]();
    return state.touched() && state.invalid();
  }

  protected errorMessage(name: QuoteFieldName): string {
    const label = name === 'author' ? 'Author' : 'Text';
    return this.quoteForm[name]().errors()[0]?.message ?? `${label} is invalid.`;
  }

  /** The error (when shown) comes first, so it is read before the hint. */
  protected describedBy(name: QuoteFieldName): string {
    const id = `signal-${name}`;
    return this.showError(name) ? `${id}-error ${id}-hint` : `${id}-hint`;
  }

  /**
   * The submit action. It must not throw: FormRoot calls submit() without handling a rejected
   * promise, so HTTP failures are caught here and turned into messages / field errors.
   */
  private async save(): Promise<TreeValidationResult> {
    this.submitError.set(null);
    this.statusMessage.set('Submitting quote…');
    const { author, text } = this.model();

    try {
      const quote = await firstValueFrom(
        this.api.create({ author: trimLikeBackend(author), text: trimLikeBackend(text) }),
      );
      this.quoteForm().reset({ ...EMPTY_QUOTE });
      this.statusMessage.set(`Quote by ${quote.author} added.`);
      this.created.emit(quote);
      return undefined;
    } catch (err: unknown) {
      const error = toApiError(err);
      this.statusMessage.set('');
      this.submitError.set(failureMessage(error));

      // Returned errors are attached to the fields and cleared by Signal Forms when the value changes.
      const fieldErrors = this.serverFieldErrors(error);
      if (fieldErrors.length > 0) {
        this.focusFirstInvalidField();
      }
      return fieldErrors;
    }
  }

  private serverFieldErrors(error: ApiError): ValidationError.WithFieldTree[] {
    const errors: ValidationError.WithFieldTree[] = [];
    for (const [key, messages] of Object.entries(error.fieldErrors)) {
      const fieldTree = this.fieldTree(key);
      if (fieldTree) {
        errors.push({ fieldTree, kind: 'server', message: messages.join(' ') });
      }
    }
    return errors;
  }

  private fieldTree(key: string): FieldTree<string> | undefined {
    return key === 'author' ? this.quoteForm.author : key === 'text' ? this.quoteForm.text : undefined;
  }

  /** Focuses after the next render, so the error text and ARIA attributes exist when focus lands. */
  private focusFirstInvalidField(): void {
    afterNextRender(
      () => {
        const name = FIELD_ORDER.find((field) => this.quoteForm[field]().invalid());
        if (name) {
          this.quoteForm[name]().focusBoundControl();
        }
      },
      { injector: this.injector },
    );
  }
}

/** Same messages as QuoteForm.showFailure, so both implementations explain failures identically. */
function failureMessage(error: ApiError): string {
  switch (error.status) {
    case 401:
      return 'Please log in before adding a quote.';
    case 403:
      return 'Your account does not have the quotes.write permission.';
    case 400:
      return 'The server rejected the quote. Fix the highlighted fields.';
    default:
      return error.message;
  }
}
