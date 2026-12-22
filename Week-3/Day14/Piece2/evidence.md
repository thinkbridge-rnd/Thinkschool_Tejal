# Day 14 – Piece 2: Create Quote form rebuilt with Angular Signal Forms (preview API)

| | |
|---|---|
| Branch | `feature/day15-signal-forms` (not committed yet) |
| Frontend | `Frontend-Quote/` — Angular 21.2.28 (`@angular/forms` 21.2.28), standalone, signals, zoneless |
| Backend | `Backend-Quote/` — unchanged |
| Original (kept as-is) | `Frontend-Quote/src/app/features/quotes/components/quote-form.ts` (Reactive Forms) |
| New | `Frontend-Quote/src/app/features/quotes/components/quote-signal-form.ts` (Signal Forms) |

---

## A. Task brief

Build a second Create Quote form with the Angular Signal Forms preview API (`@angular/forms/signals`), next to the original Reactive Forms `QuoteForm`, which must keep working unchanged. Both forms call the same `POST /api/quotes` through the existing `QuoteApiService`, and both are reachable from the navbar so they can be compared:

- **Original Form (Reactive Forms)** → `/create/reactive`
- **Signal Form (Preview API)** → `/create/signal`

The new form needs: author and text inputs, required + trimmed (whitespace-only rejected) validation, 200 / 1000 maximum lengths, messages, pristine/dirty/touched state, submit, loading, success and failure feedback, and duplicate-submit prevention.

---

## B. Agent implementation

| File | Change |
|---|---|
| `src/app/features/quotes/components/quote-signal-form.ts` | **New.** Signal Forms implementation |
| `src/app/features/quotes/components/create-quote-page.ts` | **New.** Comparison page; renders `QuoteForm` or `QuoteSignalForm` from the route's `variant` data and shows the visible "Added a quote by … View it" notice |
| `src/app/app.routes.ts` | Two routes: `create/reactive`, `create/signal` (lazy, same page component, `data.variant`) |
| `src/app/app.html`, `src/app/app.ts` | Two navbar links; `routerLinkActive="active"` + `ariaCurrentWhenActive="page"` on all four links |
| `src/styles.css` | Form card styling also applied under `.create-page`; `.form-state`; active nav link style (bold, no underline); nav wraps |
| `.../quote-signal-form.spec.ts` | **New.** 27 tests |
| `.../create-quote-page.spec.ts` | **New.** 6 tests (real App shell, navbar and route config) |

Not changed: `quote-form.ts`, its spec, `QuoteApiService`, `models/quote.ts`, `core/`, the `/quotes` page, and the backend (`git diff` on these paths is empty).

**Signal Forms APIs used** (checked in `node_modules/@angular/forms/types/signals.d.ts` and `_structure-chunk.d.ts`, all marked `@experimental 21.0.0`):

| API | Used for |
|---|---|
| `form(model, schema, { submission: { action, onInvalid } })` | Field tree over a `signal<{ author, text }>` model |
| `schema()`, `validate(path, ctx => error \| undefined)` | Trimmed required / max-length rules returning `{ kind, message }` |
| `FormField` directive, `[formField]="quoteForm.author"` | Two-way binding; marks touched on blur, dirty on input |
| `FormRoot` directive, `<form [formRoot]="quoteForm">` | Sets `novalidate`, prevents native submit, calls `submit()` |
| `FieldState`: `value`, `dirty`, `touched`, `valid`, `invalid`, `errors`, `submitting`, `reset(value)`, `focusBoundControl()` | State, messages, loading, reset after success, focus |
| Submission errors (`ValidationError.WithFieldTree` returned by `action`) | Server 400 field errors; Signal Forms clears them when the field's value changes |

How it works:

- **Model = request body.** `QuoteModel` is derived from `CreateQuoteRequest` (`{ -readonly [K in keyof CreateQuoteRequest] }`), so it can only hold `author` and `text`.
- **Validation.** One custom `validate()` per field: trim like the backend, then `required` (empty) or `maxLength` (> 200 / > 1000). The built-in `required()` / `maxLength()` are not used: `required()` accepts a whitespace-only string and `maxLength()` counts untrimmed characters.
- **Errors shown** when the field is `touched && invalid` (same rule as `QuoteForm`). `submit()` marks every field touched.
- **Submission.** `action` posts `{ author, text }` (trimmed) with `firstValueFrom(api.create(...))`. On success: `reset({ author: '', text: '' })`, status "Quote by … added.", emit `created`. On failure: alert message (same texts as `QuoteForm`) and, for 400, server errors attached to the field + focus. The action never throws, because `FormRoot` does not handle a rejected `submit()` promise.
- **Loading / duplicates.** Button disabled and "Saving…" while `quoteForm().submitting()`; `submit()` itself returns `false` for a second call while one is in flight.
- **Accessibility.** Same pattern as Day 14: labels, hints, `aria-invalid`, `aria-describedby` (error + hint), focus on the first invalid field after render, persistent `role="status"` (hidden) and `role="alert"` regions.
- **Form state readout.** "Form state: pristine/dirty · untouched/touched · valid/invalid" under the fields, for comparison. There is no `pristine` signal in this version; pristine is `!dirty()`.

---

## C. Actual API contract (verified in `Backend-Quote`)

`POST /api/quotes` — `Endpoints/QuoteEndpoints.cs`, DTO `CreateQuoteRequest`, rules enforced by `Quote.Validate` (`Models/Quote.cs`).

| Field | Rule |
|---|---|
| `author` | string, required, trimmed (`string.Trim()`), 1–200 characters |
| `text` | string, required, trimmed, 1–1000 characters |

```json
{ "author": "Tejal", "text": "Learning Angular Signal Forms." }
```

Auth: logged in with the `quotes.write` permission. Responses: **201** created quote + `Location`; **400** `ValidationProblem` with PascalCase keys (`errors.Author` / `errors.Text`), first failing rule only; **401** / **403** empty body; **500** `ProblemDetails`. `createdBy` comes from the token, never from the request. Both forms send exactly `{ author, text }` to this endpoint through `QuoteApiService.create()` (tested for both pages).

---

## D. Verification log

Automated: `npx ng test --watch=false` in `Frontend-Quote/` → **10 files, 110 tests passed** (77 existing + 33 new: 27 in `quote-signal-form.spec.ts`, 6 in `create-quote-page.spec.ts`). `npx ng build --configuration production` → succeeded, no warnings. Tests run in jsdom (DOM, attributes, focus, HTTP via `HttpTestingController`); they are not a browser run.

| Test | Expected result | Actual result (automated) | Status |
|---|---|---|---|
| Pristine | Initial "pristine · untouched · invalid", no errors, no `aria-invalid` | As expected | Pass |
| Dirty | After typing: "dirty · untouched", no error yet | As expected | Pass |
| Touched | After focus + blur on Author: "touched", only Author's error shown | As expected | Pass |
| Valid | Both fields filled: "valid" | As expected | Pass |
| Empty author | "Author is required.", `aria-invalid`, no request | As expected | Pass |
| Empty quote text | "Text is required.", no request | As expected | Pass |
| Whitespace-only inputs | Spaces/tabs/newlines and U+0085 → "… is required.", no request | As expected (after the fix in E) | Pass |
| Maximum length | 201 / 1001 → "… must be at most 200 / 1000 characters."; exactly 200 / 1000 after trimming is valid | As expected | Pass |
| Error display | Hidden until touched or submitted; empty submit shows both and focuses Author; error removed when fixed | As expected | Pass |
| Valid submission | One POST to `/api/quotes`, body keys exactly `author`, `text` (trimmed); 201 → reset to pristine, "Quote by Tejal added.", `created` emitted | As expected | Pass |
| Failed submission | 500 → detail in alert; status 0 → "Cannot reach the server…"; 401 / 403 messages; values kept; no success message; no `created` | As expected | Pass |
| Server field error | 400 `errors.Text` → message on Text, focus on Text, cleared on edit | As expected | Pass |
| Server field error without blur | Fields filled with input events only (never blurred): Text untouched before submit, touched right after; after the 400, `errors()` kind `server`, message visible, `aria-invalid="true"`, `aria-describedby="signal-text-error signal-text-hint"`, focus on Text | As expected | Pass |
| Loading state | Button disabled + "Saving…", status "Submitting quote…" | As expected | Pass |
| Duplicate submit | Three submits during one POST → exactly one request | As expected | Pass |
| Navbar | 4 links (Manage, Browse, Original, Signal); only the current one has `active` + `aria-current="page"`; clicking switches pages | As expected | Pass |
| Both pages, same API | Each page POSTs `{ author, text }` and shows one visible notice and one status announcement | As expected | Pass |
| Original form unchanged | Existing `quote-form.spec.ts` / `quote-list.spec.ts` pass; no diff in `quote-form.ts` | As expected | Pass |
| **Manual (Chrome)** `/create/signal` initial state, logged out | Hints shown, no errors, "Form state: pristine · untouched · invalid" | As expected — [01-signal-pristine.png](screenshots/01-signal-pristine.png) | Pass |
| **Manual (Chrome)** Dirty after typing in Author, no blur | "Form state: dirty · untouched · invalid", no error yet, focus outline on Author | As expected — [02-signal-dirty.png](screenshots/02-signal-dirty.png) | Pass |
| **Manual (Chrome)** Valid submission against the running backend, logged in as `creator@piece2.local` | Visible "Added a quote by … View it" notice, form reset to "pristine · untouched · invalid", **Signal Form (Preview API)** nav link highlighted (bold, no underline) | As expected — [03-signal-success.png](screenshots/03-signal-success.png) | Pass |
| **Manual (Chrome)** Empty submit on `/create/signal` | "Author is required." and "Text is required.", red borders, focus on Author (first invalid), "Form state: pristine · touched · invalid" | As expected — [04-signal-touched-invalid.png](screenshots/04-signal-touched-invalid.png) (Chrome's autofill suggestion "Author-1" partly covers the Author message) | Pass |
| **Manual (Chrome)** Failed submission on `/create/signal` (e.g. 401 logged out / 403 reader) | Alert message, values kept, no success notice | Not captured yet | **Pending** |
| **Manual (Chrome)** `/create/reactive` page, switching between the two nav links | Original form works as before; active link follows the page | Not captured yet | **Pending** |
| **Manual** keyboard navigation of the new page | Tab order, focus outline, Enter submits | Not performed | **Pending** |
| **Manual** axe DevTools (WCAG 2.1 AA) on `/create/signal` | 0 violations | Not performed | **Pending** |
| Screen reader | — | Not performed | Not planned |

---

## E. Bug caught and fixed: whitespace-only input could pass client validation

**What I got wrong.** My first validator trimmed with JavaScript's `String.prototype.trim()` and called that "the same as the backend". It is not: the backend uses .NET `string.Trim()`, and the two disagree on which characters are whitespace.

**Why it was wrong.** Running both over every 16-bit character showed exactly two differences:

| Character | .NET `Trim()` | JS `trim()` |
|---|---|---|
| U+0085 (next line, NEL) | removed | **kept** |
| U+FEFF (BOM / zero-width no-break space) | **kept** | removed |

So an author of only U+0085 had trimmed length 1 in the browser → "valid" → POST → backend trims it to empty → **400**. Whitespace-only input bypassed client validation. (U+FEFF was the reverse: rejected by the client although the backend accepts it.)

**How I found it.** Reviewing `trimmedTextError` against `Quote.Validate`, I questioned the "same trimming" assumption and checked instead of assuming: a .NET console program and Node printed `Trim()` results for edge characters, then I posted `{"author":"\u0085","text":"Valid text"}` to an isolated copy of the real backend (own database, port 5199) and got `400 {"errors":{"Author":["Author must not be null, empty, or whitespace."]}}`. Two new unit tests failed against the original code ("expected undefined to be 'required'" for U+0085; U+FEFF reported as required).

**Fix.** `trimLikeBackend()` in `quote-signal-form.ts` removes exactly .NET's whitespace set (`U+0009–000D, U+0020, U+0085, U+00A0, U+1680, U+2000–200A, U+2028, U+2029, U+202F, U+205F, U+3000`). It is used by the validator and for the posted values.

**Verification.** The regex was compared with .NET `Trim()` over all non-surrogate 16-bit characters: identical 25-character lists. Unit tests: U+0085 alone → required; U+0085 around a value is trimmed; U+FEFF alone is accepted. Component test: an author of only U+0085 shows "Author is required." and sends no request; `"\u0085Tejal\u0085"` posts `author: "Tejal"`. Full suite 109/109 at the time of the fix (110/110 now, see D).

**Not fixed (by instruction):** the original `QuoteForm` still uses `trim()` and has the same U+0085 gap. In practice the backend still rejects the value and the form shows the server error on the field. Fixing it means changing `trimmedText` in `quote-form.ts`, which this task kept unchanged.

Also checked and not a bug: switching between the two navbar links creates a fresh page (no stale success notice), covered by a test.

### Follow-up check: are server field errors hidden until blur? — No

**Question.** `showError()` requires `touched() && invalid()`. A 400 arrives for a field the user may never have focused, so would its error stay hidden until blur?

**Findings** (installed `@angular/forms` 21.2.28 source, then the real field state in a test):

- Attaching a server error does **not** mark the field touched: `setSubmissionErrors()` only stores the errors on the field.
- `focusBoundControl()` does **not** mark it touched either; it only calls `element.focus()` (touched is set on blur).
- `submit()` **does**: it runs `markAllAsTouched()` before calling the submission action. Server errors can only reach a field through `submit()`, so the field is already touched when they arrive.

| Step | `text().touched()` | `text().errors()` | Error visible |
|---|---|---|---|
| After typing (no blur) | false | none | no |
| Right after the submit event | **true** | none | no |
| After the 400 for `Text` | true | `server` | **yes** (`aria-invalid="true"`) |

**Result.** Server-side field errors are visible and announced immediately, without blur. **No component code change was needed**; `showError()` is unchanged, so client-side validation timing is also unchanged. A new test ("shows a server field error immediately, with no blur: submit() marks fields touched before the request") pins this behaviour; Signal Forms spec 27/27, full suite 110/110.

---

## F. Reactive Forms vs Signal Forms (this project's two components)

| Area | Reactive Forms (`quote-form.ts`) | Signal Forms (`quote-signal-form.ts`) |
|---|---|---|
| Form definition | `NonNullableFormBuilder.group({ author: ['', trimmedText(200)], … })`; values live inside the `FormGroup` | `form(signal({ author: '', text: '' }), quoteSchema, { submission })`; the signal model is the source of truth |
| Validation | `ValidatorFn` returning `{ required: true }` / `{ maxlength: {...} }` keys | `validate()` returning `{ kind, message }`; message produced with the rule |
| Accessing values | `form.getRawValue()`; `form.controls.author.errors?.['required']` | `model()` / `quoteForm.author().value()`; `quoteForm.author().errors()[0]?.message` |
| Dirty / touched | `control.touched`, `control.dirty` (plain properties) | `field().touched()`, `field().dirty()` signals; no `pristine()` (used `!dirty()`) |
| Error display | Template branches on error keys (`required` / `maxlength` / `server`) to build text | Template prints the error's `message`; one line per field |
| Submission | `(ngSubmit)`, manual `markAllAsTouched()`, own `submitting` signal + guard, `subscribe` with `finalize` + `takeUntilDestroyed`, `setErrors({ server })` | `[formRoot]` + `submission.action` (async); `submit()` marks touched, blocks concurrent submits, exposes `submitting()`, attaches returned server errors and clears them on edit |
| Focus | `viewChild` refs per input | `field().focusBoundControl()` (no element refs) |
| Code size | 219 lines | 256 lines (incl. ~20 lines of backend-exact trimming and the form-state readout) |

**Simpler with Signal Forms:** built-in submit flow (touched marking, concurrent-submit guard, `submitting()` state, server errors routed to fields and auto-cleared on edit); errors carry their own message; no `viewChild` for focus; state is signals, which fits the zoneless/OnPush app.

**Still rough / preview limitations seen here:**
- Everything is `@experimental 21.0.0`; names can still change.
- Built-in `required()` / `maxLength()` do not fit a trimmed contract, so custom `validate()` was needed for both rules.
- `FormRoot` calls `submit()` without handling a rejected promise → the action must catch everything itself.
- `submit()` is Promise-based: the Observable API needed `firstValueFrom`, and there is no `takeUntilDestroyed` equivalent. Verified in a probe test: if the page is left during a POST, the request is **not** cancelled (the Reactive form's is), it completes, and the result is ignored (no error, no unhandled rejection).
- No `pristine` signal; no ARIA attributes from `[formField]` (it sets `name`, `required`, `disabled`, `readonly` and length/min/max attributes only), so `aria-invalid` / `aria-describedby` are still manual.
- Focus after an invalid submit still needs `afterNextRender`, as in the Reactive form.

**Do they behave equivalently?** Same endpoint and body (`{ author, text }`), same messages, same 401/403/400/500 handling, same loading/duplicate protection and accessibility wiring — each shown by tests on both components. Known differences: trimming (Signal form matches .NET; Reactive form keeps the U+0085 gap), request cancellation on leaving the page, and the form-state readout (Signal page only). Not claimed: identical behaviour in real browsers or screen readers (not tested).

**Extra code / workarounds:** derived `QuoteModel` type; custom trimmed validator instead of built-ins; try/catch in the action; `firstValueFrom`; `!dirty()` for pristine; manual ARIA attributes; `afterNextRender` for focus; a duplicated `failureMessage()` (same texts as `QuoteForm.showFailure`, which could not be shared without editing the original).

---

## G. API contract change impact

| Change | What breaks / must change |
|---|---|
| Rename `author` (e.g. `name`) | `CreateQuoteRequest` in `models/quote.ts` → `QuoteModel` follows automatically and TypeScript then flags `quoteForm.author`, `EMPTY_QUOTE`, `FIELD_ORDER`, `fieldTree()`, the `[formField]` bindings and ids. `QuoteForm` needs its control name, `formControlName`, ids and payload changed by hand. Server 400 keys map to fields by camel-casing, so they follow only if the backend key matches. |
| Rename `text` | Same as above for the quote text binding, payload and error mapping in both forms. |
| Length limits change | `QUOTE_RULES` (hints, both validators and messages read it); boundary tests (200/1000); backend `Quote.Validate` and the `[StringLength]` attributes. |
| New required field | Model + schema rule + input/label/hint/error + `FIELD_ORDER` + payload in the Signal form; new control/validator/template/payload in `QuoteForm`; tests for both. |
| Endpoint path changes | `QuoteApiService.quotesUrl` only (both forms use it); `HttpTestingController` URLs in specs. |
| Success response changes (e.g. 204 / different body) | `QuoteApiService.create()` type and `normalizeQuote`; success handlers use `quote.author` (announcement) and the page uses `quote.id` ("View it" link). |
| Error format changes | `toApiError` (PascalCase key mapping, `detail`/`title`); field-error mapping in both forms. |
| Auth / permission changes | 401/403 texts mention `quotes.write` in both forms; logged-out hint; `authInterceptor` if the token scheme changes. |
