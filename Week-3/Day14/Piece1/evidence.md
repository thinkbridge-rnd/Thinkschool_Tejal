# Day 14 – Piece 1: Accessible Create Quote form

| | |
|---|---|
| Branch | `feature/day14-accessible-quote-form` (local, not yet committed) |
| Frontend | `Frontend-Quote/` — Angular 21, standalone components, signals, zoneless, Reactive Forms |
| Backend | `Backend-Quote/` — ASP.NET Core minimal API (unchanged for this task) |
| Component | `Frontend-Quote/src/app/features/quotes/components/quote-form.ts` (existing `QuoteForm`, upgraded in place; no new form or route) |

---

## A. Original brief

Upgrade the existing Create Quote form to a fully accessible reactive form whose validation matches the real backend contract:

- Angular Reactive Forms, validators matching the backend, field-level messages.
- Explicitly associated labels, `aria-invalid`, correctly wired `aria-describedby`.
- Keyboard-operable controls with visible focus indicators.
- Focus moves to the first invalid field on submit (client-side and server-side errors).
- Accessible announcements for submitting, success and server errors.
- Empty, invalid, submitting, success and server-error states.

### API contract (verified in `Backend-Quote` source)

**Endpoint:** `POST /api/quotes` (`Endpoints/QuoteEndpoints.cs`)
**Request DTO:** `CreateQuoteRequest`

| Field | Type | Rule actually enforced |
|---|---|---|
| `author` | string | required; trimmed; 1–200 characters |
| `text` | string | required; trimmed; 1–1000 characters |

- The effective validation is the domain rule `Quote.Validate` (`Models/Quote.cs`): values are trimmed, then checked for empty and maximum length. It returns the first failure only.
- **Authentication:** required. Policy `quotes.write` — the caller must be logged in and hold the `quotes.write` permission.
- The frontend sends **only `author` and `text`**. The creator (`CreatedBy`) is taken by the backend from the validated token, never from the request; `id`, `createdAt`, `tag`, `category` and `isDeleted` are not part of the request.

| Status | When | Body |
|---|---|---|
| **201 Created** | quote saved | the created quote `{ id, author, text, isDeleted, createdAt, tag, category }`; `Location: /api/quotes/{id}` |
| **400 Bad Request** | domain validation failed | `ValidationProblem`: `{ title: "One or more validation errors occurred.", status: 400, errors: { "Author" \| "Text": [message] } }` (PascalCase keys) |
| **401 Unauthorized** | no or invalid token | empty |
| **403 Forbidden** | missing `quotes.write`, or no trusted caller identity | empty |
| **500 Internal Server Error** | unexpected exception | `ProblemDetails`: `{ title, detail, instance, traceId }` |

Server messages for 400: `Author must not be null, empty, or whitespace.`, `Author must contain no more than 200 characters.`, `Text must not be null, empty, or whitespace.`, `Text must contain no more than 1000 characters.`

---

## B. Agent's implementation

The existing `QuoteForm` component with its inline template, as it is in the source. The `trimmedText` validator and `QUOTE_RULES` (200 / 1000) were kept unchanged.

`Frontend-Quote/src/app/features/quotes/components/quote-form.ts`

```ts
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
  template: `
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <h2>Add a quote</h2>
      @if (!auth.isAuthenticated()) {
        <p class="muted">Log in with an account that has the <code>quotes.write</code> permission to add quotes.</p>
      }

      <label for="author">Author</label>
      <p id="author-hint" class="field-hint">Required. Up to {{ rules.authorMaxLength }} characters.</p>
      <input
        #authorInput
        id="author"
        formControlName="author"
        aria-required="true"
        [attr.aria-invalid]="showError('author') ? 'true' : null"
        [attr.aria-describedby]="describedBy('author')"
      />
      @if (showError('author')) {
        <p id="author-error" class="field-error" data-testid="author-error">
          @if (form.controls.author.errors?.['required']) { Author is required. }
          @else if (form.controls.author.errors?.['maxlength']) { Author must be at most {{ rules.authorMaxLength }} characters. }
          @else if (form.controls.author.errors?.['server']) { {{ form.controls.author.errors?.['server'] }} }
          @else { Author is invalid. }
        </p>
      }

      <label for="text">Text</label>
      <p id="text-hint" class="field-hint">Required. Up to {{ rules.textMaxLength }} characters.</p>
      <textarea
        #textInput
        id="text"
        formControlName="text"
        rows="3"
        aria-required="true"
        [attr.aria-invalid]="showError('text') ? 'true' : null"
        [attr.aria-describedby]="describedBy('text')"
      ></textarea>
      @if (showError('text')) {
        <p id="text-error" class="field-error" data-testid="text-error">
          @if (form.controls.text.errors?.['required']) { Text is required. }
          @else if (form.controls.text.errors?.['maxlength']) { Text must be at most {{ rules.textMaxLength }} characters. }
          @else if (form.controls.text.errors?.['server']) { {{ form.controls.text.errors?.['server'] }} }
          @else { Text is invalid. }
        </p>
      }

      <!--
        Two persistent live regions, present (and empty) from the first render so screen readers
        register them before any message arrives. Each message goes to exactly one region:
        progress and success to the polite status region, server failures to the alert region.
      -->
      <div role="alert" data-testid="form-alert">
        @if (submitError(); as message) {
          <p class="error">{{ message }}</p>
        }
      </div>
      <p role="status" class="visually-hidden" data-testid="form-status">{{ statusMessage() }}</p>

      <button type="submit" [disabled]="submitting()">{{ submitting() ? 'Saving…' : 'Add quote' }}</button>
    </form>
  `,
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
```

Supporting changes:

- `Frontend-Quote/src/styles.css` — `:focus-visible` outline (3px `#0969da`) for inputs, textareas, selects, buttons and links; 2px red border on `[aria-invalid='true']` fields (an error message is always shown too, so colour is not the only signal); `.field-hint`; `.visually-hidden` for the status region.
- `Frontend-Quote/src/app/features/quotes/components/quote-list.ts` / `quote-list.html` — duplicate success announcement fix (section D).

| Requirement | How it is met |
|---|---|
| Labels | `<label for="author">` / `<label for="text">` kept |
| `aria-invalid` | `"true"` only while the field's error message is shown (touched + invalid) |
| `aria-describedby` | always the hint (`author-hint` / `text-hint`); `author-error` / `text-error` is added first only while that element is rendered |
| Meaningful referenced text | hints are always rendered; every error branch has text, including an `@else` fallback |
| Focus on invalid submit | `afterNextRender` focuses the first invalid field in DOM order, after the error and ARIA attributes are rendered |
| Focus on server field error | same method after a 400 maps `Author`/`Text` onto the control |
| Announcements | persistent, initially empty regions: `role="status"` (polite) for submitting/success; `role="alert"` for server errors; each message goes to exactly one region |
| Duplicate-submit protection | unchanged `if (this.submitting()) return;` + disabled button |

---

## C. Verification log

### Automated (verified from the project on 2026-12-22)

Command: `npx ng test --watch=false` in `Frontend-Quote/`

```
Test Files  8 passed (8)
     Tests  77 passed (77)
```

Command: `npx ng build --configuration production` — succeeded, no errors or warnings (initial bundle 315.19 kB, 86.54 kB transferred).

Relevant tests (all passing):

| Area | Test (`quote-form.spec.ts` unless noted) |
|---|---|
| Validator | `trimmedText validator` › rejects empty and whitespace-only values; measures length after trimming, like the backend |
| Validation | shows required errors and sends nothing for an empty or whitespace-only form; rejects an author longer than 200 characters |
| Request | POSTs trimmed values, emits the created quote and resets |
| Duplicate submit | ignores duplicate submissions while a request is in flight; announces submitting once even when submit is triggered repeatedly |
| Server errors | shows backend validation errors on the matching field (PascalCase keys); explains HTTP 401; explains HTTP 403 |
| Labels | accessibility › keeps each field explicitly associated with its label |
| `aria-invalid` / `aria-describedby` | starts without aria-invalid and describes each field by its hint only; sets aria-invalid and points aria-describedby at the shown error and the hint; removes aria-invalid and the error reference once the field is fixed |
| Focus | focuses the first invalid field when client-side validation fails; focuses the field named in a server validation error |
| Live regions | renders both live regions empty from the start; does not announce client-side validation failures; announces submitting, then success, in the status region only; announces a server error in the alert region only, clearing the status region; clears a previous server error when the quote is submitted again |
| Duplicate announcement | `quote-list.spec.ts` › shows the created-quote notice without a second live announcement (QuoteForm announces it) |

Note: unit tests run in jsdom. They verify DOM, attributes, focus and live-region content, not actual screen-reader speech.

### UI states

| State | Expected behaviour | Automated evidence | Screenshot |
|---|---|---|---|
| Empty form | Labels, hints "Required. Up to 200/1000 characters.", no `aria-invalid`, empty live regions, **Add quote** enabled | starts without aria-invalid…; renders both live regions empty… | pending (empty form also visible in [07-keyboard-focus.png](screenshots/07-keyboard-focus.png)) |
| Invalid input | Field errors shown, `aria-invalid="true"`, red border, focus on first invalid field, no request sent | shows required errors…; rejects an author longer than 200…; focuses the first invalid field… | [02-invalid-empty-author.png](screenshots/02-invalid-empty-author.png) — Author error on leaving the field |
| Submitting | Button disabled and reads **Saving…**; status region: "Submitting quote…"; further submits ignored | ignores duplicate submissions…; announces submitting… | pending |
| Successful submission | Form resets; status region: "Quote by {author} added."; list shows "Added a quote by {author}. View it" without a second announcement | POSTs trimmed values…; announces … success…; quote-list created-quote notice test | [04-success.png](screenshots/04-success.png) — logged in as creator; form reset; "Added a quote by …" notice; 13 → 14 quotes |
| Server error | 400: field error + focus on the field + alert "The server rejected the quote. Fix the highlighted fields."; 401/403/5xx: message in the alert region | shows backend validation errors…; explains HTTP 401/403; announces a server error in the alert region only… | [05-server-error-401.png](screenshots/05-server-error-401.png) — 401 while logged out: "Please log in before adding a quote." |

### Manual accessibility checks (performed by the submitter)

| Check | Result |
|---|---|
| Keyboard-only navigation | Tested manually — visible focus outline: [07-keyboard-focus.png](screenshots/07-keyboard-focus.png) |
| axe DevTools (axe-core 4.14.1) on `http://localhost:4200/quotes`, WCAG 2.1 AA selected | 0 issues — [06-axe-wcag21aa.png](screenshots/06-axe-wcag21aa.png) (form in empty state) |
| Screen reader (NVDA / JAWS / VoiceOver) | **Not performed** |

Remaining screenshots (empty form on its own, submitting) are listed in `screenshots/README.md`.

---

## D. Bug identified and fixed: duplicate success announcement

**Problem.** After a quote was created, two live regions could announce the same success:

- `QuoteForm` — its new `role="status"` region: "Quote by Ada added."
- `QuoteList` — its existing notice `<p role="status">Added a quote by Ada. View it</p>`, rendered by `onCreated`.

Screen-reader users would hear the success twice.

**Fix.** The list notice stays visible (it carries the "View it" link), but its role is dropped for this one notice, so `QuoteForm` is the only announcer. Delete notices are unchanged and still announced.

```ts
// quote-list.ts
interface Notice {
  readonly kind: 'success' | 'error';
  readonly text: string;
  readonly quoteId?: string;
  /** True when another live region already announced it (QuoteForm announces its own success). */
  readonly silent?: boolean;
}

protected onCreated(quote: Quote): void {
  // The API orders by GUID, so the new quote can land on any page: link to it directly.
  // Visible confirmation with a link; QuoteForm's status region already announced it.
  this.notice.set({ kind: 'success', text: `Added a quote by ${quote.author}.`, quoteId: quote.id, silent: true });
  this.load();
}
```

```html
<!-- quote-list.html -->
<p [class]="n.kind === 'success' ? 'success' : 'error'" [attr.role]="n.silent ? null : 'status'" data-testid="notice">
```

**Regression test** (`Frontend-Quote/src/app/features/quotes/components/quote-list.spec.ts`):

```ts
it('shows the created-quote notice without a second live announcement (QuoteForm announces it)', async () => {
  create();
  await respond(expectPageRequest(1, 10), makePage(1, 10, 0));

  for (const [selector, value] of [['#author', 'Ada'], ['#text', 'Hello']]) {
    const input = el.querySelector(selector) as HTMLInputElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }
  (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
  await fixture.whenStable();

  const createdQuote = makeQuote(1, { author: 'Ada', text: 'Hello' });
  httpMock.expectOne((r) => r.method === 'POST' && r.url === '/api/quotes').flush(createdQuote, { status: 201, statusText: 'Created' });
  await respond(expectPageRequest(1, 10), makePage(1, 10, 1, [createdQuote]));

  const notice = el.querySelector('[data-testid="notice"]')!;
  expect(notice.textContent).toContain('Added a quote by Ada');
  expect(notice.hasAttribute('role')).toBe(false);
  // Exactly one announcement of the success, from the form's status region.
  const announcements = Array.from(el.querySelectorAll('[role="status"]')).map((r) => r.textContent?.trim());
  expect(announcements).toEqual(['Quote by Ada added.']);
});
```

---

## If the API contract changes

| Change | What to update |
|---|---|
| **Field renamed** (e.g. `text` → `body`) | `CreateQuoteRequest` and `Quote` in `models/quote.ts`; form control names, `for`/`id`, hint/error ids and `QuoteField` / `FIELD_ORDER` in `quote-form.ts`; the `create()` body; server-error mapping works automatically only if the backend key camel-cases to the new control name; spec selectors and expected bodies |
| **New required field** | `CreateQuoteRequest` model; new control + validator; label, hint, error element, `aria-invalid`/`aria-describedby` bindings; add it to `FIELD_ORDER` in DOM order; include it in the POST body; add tests for its required/length/focus behaviour |
| **Maximum length tightened** | `QUOTE_RULES` in `models/quote.ts` (hint text, validator and messages all read from it); update the 200/1000 boundary tests |
| **Success response changed** (e.g. 204 or different body) | `QuoteApiService.create()` return type and `normalizeQuote` mapping; `QuoteForm` success handler (`quote.author` in the announcement) and the `created` output; `QuoteList.onCreated` (uses `quote.id` for the "View it" link); tests that flush 201 bodies |
| **Authentication / permission changed** | 401/403 messages in `QuoteForm.showFailure` (they name `quotes.write`); the logged-out hint in the template; `authInterceptor` if the token scheme changes; the 401/403 tests |
