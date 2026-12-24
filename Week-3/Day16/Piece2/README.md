# Day 16 – Piece 2: Signals-first state management for the Quotes feature

| | |
|---|---|
| Frontend | `Frontend-Quote/`: Angular 21, standalone components, signals, zoneless |
| Backend | `Day3/Piece2` API on `http://localhost:5103`, reached through the dev proxy at `/api`. **Unchanged.** |
| Outcome | A review and verification task. The existing Quotes feature already met every requirement, so **no source files were changed**. |
| State library | None. No NgRx, SignalStore or similar in `package.json`. |

---

## A. Design: who owns which state

| Layer | Responsibility | Where |
|---|---|---|
| `QuoteApiService` | HTTP only, no state. `getPage(page, size)` calls `GET /api/quotes?page=&size=`, and `getById(id)` calls `GET /api/quotes/{id}`. Every quote goes through `normalizeQuote`. | `src/app/features/quotes/services/quote-api.service.ts` |
| `QuoteList` (`/quotes`) | Owns the list state as signals: `quotes`, `totalCount`, `totalPages`, `status` (`loading` / `loaded` / `error`), `loadError`, `page`, `pageSize` and `searchTerm`. | `src/app/features/quotes/components/quote-list.ts` |
| `QuoteBrowser` (`/browse`) | Its own list and detail signals. Requests go through `Subject` + `switchMap`. | `src/app/features/quotes/components/quote-browser.ts` |
| `QuoteDetail` (`/quotes/:id`) | Builds `state` with `toSignal(...switchMap...)`, then derives `selectedQuote` and `errorMessage` with `computed`. | `src/app/features/quotes/components/quote-detail.ts` |
| Interceptors | `authInterceptor` adds the Bearer token; `retryInterceptor` retries GET requests on 0/500/502/503/504 (2 retries). | `src/app/app.config.ts` |

**Why signals, and why no global store:** each route uses its own data. `/quotes` and `/browse` even use different page sizes, so there is nothing to share between them. Component-owned signals are discarded when you leave the route, give fine-grained updates with `OnPush` in a zoneless app, and need no extra library. RxJS is used only where it adds something: cancelling requests and retrying them.

**Derived state (`computed`):**
- `visibleQuotes`: the current page filtered by `searchTerm`.
- `hasPrevious` and `hasNext`, which enable the pager buttons.
- `pageInfo` ("Page 1 of 3" or "No pages") and `rangeInfo` ("Showing 1–10 of 22 quotes").
- `loadFieldErrors`: the field messages from a 400 validation error.

### State flow

1. The user acts, for example `goToPage(n)` or `changePageSize(v)`.
2. The `page` or `pageSize` signal is set, `status` becomes `'loading'`, and the previous request is unsubscribed.
3. `QuoteApiService.getPage()` calls `HttpClient`.
4. The request passes `authInterceptor`, then `retryInterceptor`.
5. It goes to `/api/quotes?page=&size=`, which the dev proxy forwards to `:5103` (Day3/Piece2).
6. `normalizeQuote` adds `Z` to `createdAt` when the value has no zone.
7. On success, `quotes`, `totalCount` and `totalPages` are set and `status` becomes `'loaded'`. On failure, `loadError` is set and `status` becomes `'error'`.
8. The `computed` signals recalculate and the template re-renders.

### Stale-response protection (`QuoteList.load()`)

- `this.loadSubscription?.unsubscribe()` runs before every new request. This cancels the in-flight HTTP call, so an older, slower page can never overwrite a newer one (see screenshot 6).
- `takeUntilDestroyed(this.destroyRef)` cancels the request when you leave the route.
- If a requested page is past the end (for example, after a delete), the component sets `page` to the last real page and loads again.

---

## B. API contract (verified against the running Day3/Piece2)

| Request | Result |
|---|---|
| `GET /api/quotes?page=1&size=10` | `200` with `{ page, size, totalCount, totalPages, items }` |
| `GET /api/quotes/{id}` | `200` with a single quote |
| `GET /api/quotes/00000000-0000-0000-0000-000000000000` | `404` with an empty body; the UI shows "Quote not found" |
| `GET /api/quotes?page=0&size=101` | `400` validation error with `errors.page` and `errors.size` |

Each quote has these fields: `id`, `author`, `text`, `isDeleted`, `createdAt`, `tag`, `category`. `CreatedBy` is `[JsonIgnore]` in `Models/Quote.cs`, so it is never sent. The frontend `Quote` interface matches this exactly.

### Why `normalizeQuote` adds `Z`

- **The write is UTC.** The backend writes `CreatedAt` as UTC (`clock.UtcNow.UtcDateTime`).
- **The read loses the zone.** SQLite stores it as plain text (`2026-06-29 15:06:46.7373720`) and there is no `DateTimeKind` converter, so reads come back as `Unspecified`.
- **So the JSON has no zone.** The API returns `"createdAt":"2026-08-03T13:15:35.42736"`.
- **Without `Z`, the browser guesses wrong.** It parses that value as local time, which is 5h30m off in IST.

Screenshot 1 shows the correct result: Steve Jobs' quote displays **Aug 3, 2026, 6:45:35 PM** in IST, which equals the stored **13:15:35 UTC**.

`normalizeQuote` leaves values that already end in `Z` or a `±hh:mm` offset unchanged, and leaves `null` unchanged.

---

## C. Screenshots

All captured on 2026-12-24 at `http://localhost:4200/quotes`, with Chrome DevTools open and network throttled to 3G.

| # | File | What it shows |
|---|---|---|
| 1 | [`01-quotes-list-200-request-headers.png`](screenshots/01-quotes-list-200-request-headers.png) | **Success (11:27).** `GET http://localhost:4200/api/quotes?page=1&size=10` returns **200 OK**. The remote address is `[::1]:4200`, so the request went through the dev proxy, not straight to :5103. The UI shows "Showing 1–10 of 22 quotes", and `createdAt` appears as 6:45:35 PM IST. |
| 2 | [`02-quotes-list-response-preview.png`](screenshots/02-quotes-list-response-preview.png) | **Response body (11:28).** The real envelope: `{ page: 1, size: 10, totalCount: 22, totalPages: 3, items: [{ id: "06dac256-…", author: … }] }`. These are the same fields the signals are set from. |
| 3 | [`03-loading-state.png`](screenshots/03-loading-state.png) | **Loading (11:47).** While `status()` is `'loading'`, the UI shows "Loading quotes…" and disables First, Previous, Next and Last. |
| 4 | [`04-backend-down-error-state-retried-500.png`](screenshots/04-backend-down-error-state-retried-500.png) | **Error (11:53).** The backend is stopped. The console shows `quotes?page=1&size=10` failing **3 times with 500**: the original request plus 2 retries from `retryInterceptor`. `status()` is `'error'`, so the UI shows "The API is unavailable right now. Make sure the backend is running, then retry." with a **Retry** button, and the pager reads "No pages". The `AbortError: Transition was skipped` in the console is expected: `skipUnrelatedViewTransitions` skips view transitions that are not between `/quotes` and `/quotes/:id`. |
| 5 | [`05-empty-state-no-quotes.png`](screenshots/05-empty-state-no-quotes.png) | **Empty (12:07).** A loaded response with no quotes: `rangeInfo()` shows "0 of 0 quotes", the `@empty` block shows "No quotes yet. Add the first one!", and `pageInfo()` shows "No pages". The network response is not visible in this screenshot. |
| 6 | [`06-page-size-change-cancels-stale-request.png`](screenshots/06-page-size-change-cancels-stale-request.png) | **Cancellation (12:21).** Changing "Per page" several times sent `size=20`, `size=10`, `size=5` and `size=50`, all started from `quote-list.ts:110` (`load()`). **`size=5` is `(canceled)`**: a newer page-size change unsubscribed it before it finished, so its response never reached the signals. The final state matches the last choice: Per page **50**, "Showing 1–22 of 22 quotes". |

### Mapping to the state rules

| State | Signals | Screenshot |
|---|---|---|
| loaded | `status = 'loaded'`, `quotes`, `totalCount`, `totalPages` | 1, 2, 6 |
| loading | `status = 'loading'`, pager disabled | 3 |
| error (retried GET) | `status = 'error'`, `loadError` | 4 |
| empty | `status = 'loaded'`, `quotes = []` | 5 |
| stale request dropped | `loadSubscription.unsubscribe()` | 6 |

---

## D. Verification results

| Check | Command | Result |
|---|---|---|
| Unit tests | `npx ng test --watch=false` | **16 test files, 177/177 passed** |
| Production build | `npx ng build --configuration production` | Succeeded: initial 330.02 kB (90.73 kB transferred). `quote-list`, `quote-browser`, `quote-detail` and `create-quote-page` stay lazy-loaded. |
| TypeScript | `npx tsc -p tsconfig.app.json --noEmit` and `npx tsc -p tsconfig.spec.json --noEmit` | No errors |
| Git | `git status` | No changes under `Frontend-Quote/` |

## E. How to reproduce

1. Backend: in `Day3/Piece2/`, run `dotnet run --launch-profile http` (API on `http://localhost:5103`).
2. Frontend: in `Frontend-Quote/`, run `npm start` and open `http://localhost:4200/quotes`. `/api` is proxied to the backend.
3. In DevTools, open the Network tab and set throttling to 3G, so the loading state and cancellations are easy to see.
4. Screenshots 1–3: reload the page and open the `quotes?page=1&size=10` request.
5. Screenshot 4: stop the backend and reload. You will see 3 failed requests, about 500 ms and 1000 ms apart.
6. Screenshot 6: with the backend running, quickly change "Per page" several times. Any request that was still in flight shows as `(canceled)`.

## F. Remaining notes

- `QuoteList` and `QuoteBrowser` each implement list and pagination separately. If more views need it, it could move into a component-provided state service. That isn't needed for two views.
- The pre-existing seed rows were created by a process that isn't in the repo. The `Z` normalization is proven for quotes created through the API (UTC clock). Seed rows are stored in the same format and are treated the same way.
