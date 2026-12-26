# AngularQuotes: Angular 21, signals-first, zoneless

A standalone Angular 21 frontend for the existing ASP.NET Core Quotes API in `Day3/Piece2/`.
There are no NgModules and no zone.js. State is held in signals, dependencies come from `inject()`,
and templates use the built-in control flow (`@if`, `@for`, `@switch`).

| | |
|---|---|
| Angular | 21.2.28 (CLI 21.2.34), TypeScript 5.9 |
| Tests | Vitest 4 through `ng test` (`@angular/build:unit-test`, jsdom) |
| Backend | `Day3/Piece2` (.NET 11, SQLite), `http://localhost:5103` |

## Running locally

### 1. Start the backend (`Day3/Piece2`)

The backend will not start without a JWT signing key. It is a Base64 string of exactly 32 bytes, read from
`Jwt__SecretKey` (or from user-secrets). **Never commit it.** In PowerShell:

```powershell
$bytes = New-Object byte[] 32
[System.Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
$env:Jwt__SecretKey = [Convert]::ToBase64String($bytes)

cd Day3/Piece2
dotnet run --launch-profile http     # http://localhost:5103, Development environment
```

On startup in Development the backend applies its migrations and seeds these accounts. They share one password,
which is defined in `Day3/Piece2/Data/DevelopmentUserSeeder.cs` and is not repeated here:

| Account | Permissions | Can do |
|---|---|---|
| `reader@piece2.local` | none | browse only (create and delete return 403) |
| `creator@piece2.local` | `quotes.write` | create quotes, delete **own** quotes |
| `admin@piece2.local` | `quotes.write`, `quotes.admin` | create, delete **any** quote |

### 2. Start the frontend

```bash
cd Week-3/Day12/Piece1
npm install
npm start          # ng serve → http://localhost:4200
```

### Configuration

- The API base URL (`apiBaseUrl`) lives only in `src/environments/`:
  - **Development** (`environment.development.ts`): `/api`. `ng serve` and the unit tests use this file in place of
    `environment.ts`.
  - **Production** (`environment.production.ts`, re-exported by `environment.ts`):
    `https://func-thinkschool-quotes-proxy.azurewebsites.net/api`.
- The base URL is exposed through the `API_BASE_URL` injection token (`core/http/api-base-url.ts`), and services build
  every request URL from it.
- `proxy.conf.json` makes `ng serve` forward `/api/*` to `http://localhost:5103`. **Why a proxy:**
  the backend has no CORS policy. With the proxy, the browser sees the API on its own origin (`localhost:4200`),
  so no CORS is needed and the backend stays unchanged. To use a different backend port, change `target`.
- In production the browser calls the Azure Function proxy (`Day3/Piece2/QuotesProxy`) directly, and the Function calls
  the backend. The site and the Function have different origins, so the Function App's CORS settings allow the deployed
  Static Web App (`https://brave-sky-0108af000.6.azurestaticapps.net`). **A new frontend domain must be added there too**,
  or the browser blocks its API calls.
- No secrets live in the frontend. Login tokens are kept **in memory only** (a signal in `AuthService`) and are never
  put in `localStorage`. Reloading the page logs you out.

### Commands

```bash
npm start                     # dev server with proxy
npx ng build                  # production build → dist/
npx ng test --watch=false     # unit tests (Vitest)
```

## Backend contract used (discovered from `Day3/Piece2`)

| Operation | Request | Success | Failures handled |
|---|---|---|---|
| List | `GET /api/quotes?page={≥1}&size={1..100}` (public) | `200 { page, size, totalCount, totalPages, items: Quote[] }` | 400 ValidationProblem |
| View | `GET /api/quotes/{guid}` (public) | `200 Quote` | 404 (missing, soft-deleted, or not a GUID) |
| Create | `POST /api/quotes` `{ author, text }` + Bearer (`quotes.write`) | `201 Quote` | 400 `{ errors: { Author: [...] } }`, 401, 403 |
| Delete | `DELETE /api/quotes/{guid}` + Bearer (`quotes.write`, owner or `quotes.admin`) | `204` (soft delete) | 401, 403, 404 |
| Login | `POST /api/auth/login` `{ email, password }` | `200 { access_token, refresh_token, expires_in }` | 400 `{ message }`, 401 |
| Logout | `POST /api/auth/logout` `{ refreshToken }` | `204` | (ignored; the local session is cleared anyway) |

`Quote` = `{ id: GUID string, author, text, isDeleted, createdAt: string|null, tag: string|null, category: string|null }`.
Validation (`Quote.Validate`): author 1–200 and text 1–1000 characters, **measured after trimming**. The
`[StringLength]` attributes on the request DTO are not enforced, because the app never calls `AddValidation()`.
`PUT /api/quotes/{id}` exists but is deliberately out of scope here.

## Architecture

```
src/app/
  app.config.ts                     providers: zoneless CD, router (input binding), HttpClient + interceptor
  app.routes.ts                     /quotes (manage), /quotes/:id (detail), /browse (list + detail), all lazy-loaded
  app.ts / app.html                 shell: header + login panel + <router-outlet>
  core/
    auth/auth.service.ts            in-memory session (signals), login/logout
    auth/auth.interceptor.ts        adds the Bearer token to API calls; a 401 clears the session
    auth/login-panel.ts             login form / signed-in status
    http/api-base-url.ts            API_BASE_URL token ← environment
    http/api-error.ts               HttpErrorResponse → { status, message, fieldErrors, retryable }
  features/quotes/
    models/quote.ts                 API contracts + backend validation limits
    services/quote-api.service.ts   GET page, GET by id, POST, DELETE (+ createdAt UTC normalization)
    components/quote-list.ts/.html  list page: paging, filter, delete-with-confirm, create form
    components/quote-form.ts        reactive create form, mirrors backend validation
    components/quote-detail.ts      single quote (selected via route id)
    components/quote-browser.ts     read-only list + detail side by side; switchMap drops stale responses
src/environments/                   apiBaseUrl per build: environment.production.ts, environment.development.ts
src/testing/quotes.ts               test data shaped like the real API JSON
```

### Signals in this app

- **`signal()`** holds state:
  - `quotes`, `totalCount`, `totalPages`, `status`, `loadError`, `page`, `pageSize`, `searchTerm`,
    `confirmingDeleteId`, `deletingId` and `notice` in the list
  - `submitting` and `submitError` in the form
  - `session` in `AuthService`
  - `attempt` (retry) in the detail page
- **`computed()`** derives state:
  - `visibleQuotes` comes from two independent signals, `quotes` and `searchTerm`. Changing either recomputes it:
    typing a search term filters the current page, and loading another page reapplies the same term.
  - Also derived: `hasPrevious`, `hasNext`, `pageInfo`, `rangeInfo`, and in `AuthService` `isAuthenticated`,
    `email`, `permissions` and `canWrite`.
- **`effect()`** is used for exactly one side effect: saving the chosen page size to `localStorage`. Nothing derived is
  computed in an effect, and no state is copied between signals by an effect.
- The detail page turns its `id` input signal into a request stream: `toObservable` → `switchMap(getById)` →
  `toSignal`. So a changed id or a Retry triggers a new fetch, and a stale response is discarded.

## Zoneless change detection

**What zone.js did.** It monkey-patched every async browser API (`setTimeout`, promises, `addEventListener`, XHR,
fetch, and others). After any async callback finished, it told Angular "something may have changed", and Angular
then checked the whole component tree. That worked without effort but cost bundle size and startup time.
It also ran change detection far more often than needed, and made stack traces harder to read.

**Zoneless** means zone.js is not loaded at all (here it is not even installed). Nothing is patched, so Angular no longer
learns about async work by magic. Components have to *tell* Angular when their UI needs updating.
`provideZonelessChangeDetection()` in `app.config.ts` selects this mode. It is the default for new Angular 21 apps,
and is declared explicitly so the intent is visible.

**How Angular knows when to update.** Change detection is scheduled when one of these happens:
1. **A signal read by a template changes.** The template is a reactive consumer of every signal it reads.
   Setting one marks that component (and only the components that read it) for refresh.
2. **A template event listener fires** (`(click)`, `(input)`, `(ngSubmit)`). Angular marks the component dirty itself.
3. `markForCheck()` is called explicitly, or the `async` pipe receives a value, or an input changes through `setInput`.

**Why signals fit.** A signal knows exactly who reads it, so Angular updates precisely the views that depend on a
changed value. That needs no global "something happened" hook, which is exactly what zoneless mode removes.
Every component here also uses `OnPush`, which is natural with signals.

- `signal()` is writable state. `set()` and `update()` notify readers.
- `computed()` is derived, read-only state. It is lazy and memoized, and recomputes only when a dependency changed.
- `effect()` runs a side effect whenever the signals it reads change. It is for syncing with the *outside* world
  (storage, logging, imperative DOM or third-party APIs), not for deriving state.

**When an ordinary (non-signal) property changes.** Say `this.count++` runs in an HTTP callback or `setTimeout`.
Nothing tells Angular, so **the screen does not update** until something else triggers change detection for that
component. With zone.js it would have "just worked". If the same change happens inside a template event handler,
it does show up, because the event itself schedules change detection. That is why all async results here go into signals.

**Events, HttpClient and signals together.**
- A click schedules change detection directly.
- An `HttpClient` response does **not** trigger change detection by itself in zoneless mode. The `subscribe` callback
  writes to signals (`quotes.set(...)`, `status.set('loaded')`), and *that* schedules the update.
- Reactive-forms state (`form.invalid`, `setErrors`) is not signal-based. It renders correctly because it changes
  inside DOM events (typing, submit), or alongside a signal write that refreshes the same component
  (for example `submitting.set(false)` in `finalize`).

## Verification Log

The Angular application was tested against the actual ASP.NET Core .NET 11 Quotes API in `Day3/Piece2`, running locally at `http://localhost:5103`.

### 1. API integration verified

The frontend uses the following real backend endpoints:

| Endpoint | Verification |
|---|---|
| `GET /api/quotes?page={page}&size={size}` | Loaded paginated quotes and displayed `author`, `text`, and pagination information. |
| `GET /api/quotes/{guid}` | Used for retrieving an individual quote. |
| `POST /api/quotes` | Verified quote creation with a user having `quotes.write` permission. |
| `DELETE /api/quotes/{guid}` | Verified deletion and the backend's ownership/permission enforcement. |
| `POST /api/auth/login` | Verified login using the actual `{ email, password }` request and token response. |

The frontend uses the actual quote fields: `id`, `author`, `text`, `isDeleted`, `createdAt`, `tag`, and `category`.

### 2. States and edge cases exercised

| Scenario | What I checked | Result |
|---|---|---|
| Initial loading | Quotes load from the running backend. | Passed |
| Normal list | Quote author and text render correctly. | Passed |
| Search by author | Matching quotes are displayed. | Passed |
| Search by quote text | Matching quote text is found. | Passed |
| Computed signal: `searchTerm` | Changing the search signal recalculates `visibleQuotes`. | Passed |
| Computed signal: `quotes` | Updating the quote collection recalculates `visibleQuotes`. | Passed |
| No search matches | Empty state is displayed when no quotes match. | Passed |
| Clear search | Clearing the search restores the list. | Passed |
| Pagination | Moving between pages loads the correct results. | Passed |
| Backend unavailable | Stopping the backend displays an API-unavailable message and Retry option. | Passed |
| Backend recovery | Restarting the backend and selecting Retry loads quotes again. | Passed |
| Create authorization | Unauthenticated creation is rejected; a user with `quotes.write` can create a quote. | Passed |
| Delete | A deleted quote disappears after the list reloads. | Passed |

### 3. Concrete bug caught and fixed

**SQLite timestamp timezone assumption**

Some timestamps returned by the backend did not include an explicit timezone suffix. Treating these values directly as JavaScript dates could produce inconsistent time interpretation.

I corrected this in `QuoteApiService` using `normalizeQuote()`, which appends `Z` when a timestamp has no timezone information. This makes the frontend interpret those timestamps consistently as UTC.

Two additional edge cases were handled:

- The development proxy can return an empty 500 response when the backend is unavailable. The frontend now displays an API-unavailable state and provides a Retry action.
- If deleting the last quote on a later page leaves that page empty, the list moves back to the last valid page.

### 4. Build and unit test results

| Check | Result |
|---|---|
| Production build (`npm run build`) | Successful |
| Unit tests (`npm test -- --watch=false`) | 7 test files passed |
| Total unit tests | 52 passed, 0 failed |
| Zoneless configuration | `provideZonelessChangeDetection()` verified |
| Zone.js dependency | Not installed |
| Browser integration checks | Passed against the running backend |

### 5. API contract change impact

The frontend depends on the backend's JSON response structure and field names.

Examples of changes that would require frontend updates:

- **`author` renamed to `authorName`:** Update the TypeScript model, search logic, and template bindings.
- **`text` renamed to `content`:** Quote display and text search would stop working until updated.
- **`id` changed or removed:** `track quote.id`, quote identification, detail routing, and delete operations could break.
- **Pagination envelope changes:** Renaming `items`, `totalCount`, or `totalPages` would affect list loading and pagination.
- **Endpoint path changes:** API requests would fail until the service URL or environment configuration is updated.
- **Login response changes:** Renaming `access_token` would break Bearer-token authentication for protected operations.
- **Validation rule changes:** Client-side validation limits would need to be synchronized with backend validation.

The unit tests use fixtures shaped like the real API response. They verify frontend behavior but do not independently detect changes in the running backend contract. Real-API verification is therefore important.

### Verification conclusion

The application was exercised against the real Quotes API, including list loading, search reactivity, pagination, empty results, backend failure and recovery, authentication, and protected operations. The production build succeeded and all 52 unit tests passed.

## What would break if the backend contract changed

| Backend change | Effect on this app |
|---|---|
| Rename a quote field (e.g. `text` → `content`) | It compiles fine (the interfaces describe the JSON; there is no runtime validation), but `quote.text` becomes `undefined`. Cards render empty quotes, and once a search term is typed the filter throws `TypeError` on `.toLowerCase()`. Update `models/quote.ts`, then let the compiler find every use. |
| Rename an envelope field (`items`, `totalPages`) | `result.items.map` throws in `QuoteApiService.getPage`, so the list shows the error state. A missing `totalPages` would disable Next forever. |
| Change an endpoint path (e.g. `/api/quotes` → `/api/v2/quotes`) | Every call returns 404. The list shows the error state, and **every detail page says "Quote not found"**, which is misleading. Fix in one place: `quotesUrl` in `QuoteApiService` (or `apiBaseUrl` for a prefix change). |
| Move or change the port | Only `proxy.conf.json` (dev) or `apiBaseUrl` changes. |
| Change validation limits | The client rejects valid input, or lets invalid input through to a 400. The 400 is still shown on the right field, because server field errors are mapped generically. Keep `QUOTE_RULES` in sync. |
| Change the login response (`access_token`) | Login "succeeds" with an `undefined` token. Every write then gets 401, and the interceptor logs the user out again. |
| Change the ProblemDetails key casing | Field errors fall back to the generic alert (keys are normalized to camelCase). |

Unit tests use fixtures shaped like the real JSON. They would **not** catch a backend rename, because they mock HTTP.
Only the real-API verification (or contract tests on the backend) would.

## Known limitations

- **Session lifetime.** The access token lasts 15 minutes. The refresh token is kept but **not used**:
  when a request gets 401, the session is cleared and the user logs in again. Silent refresh through
  `POST /api/auth/refresh` would be the next step.
- **Ordering.** The API orders quotes by GUID, which is effectively random, so a newly created quote can land on
  any page. After creating, the app shows a "View it" link to the new quote.
- **Filtering.** The search box filters **only the current page** (client-side). The API has no search parameter.
- **Delete button visibility.** Delete is shown to everyone. Permission and ownership are enforced by the API (401/403),
  and the UI explains the failure.
