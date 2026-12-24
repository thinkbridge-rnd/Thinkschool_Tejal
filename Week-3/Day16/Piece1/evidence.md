# Day 16 – Piece 1: Route guard, login redirect, id validation and view transitions

| | |
|---|---|
| Branch | not yet committed (working tree on `main`) |
| Frontend | `Frontend-Quote/` — Angular 21, standalone components, signals, zoneless |
| Backend | `Backend-Quote/` — ASP.NET Core minimal API (unchanged for this task) |

---

## A. What changed

| File | Change |
|---|---|
| `src/app/core/auth/auth.guard.ts` (new) | `authGuard` (`CanActivateFn`). Lets the navigation through when `AuthService.isAuthenticated()` is true. Otherwise it returns a `UrlTree` to `/login?returnUrl=<requested url>`. This guard only improves the UX; it is not security. The backend still decides what each request may do (`GET /api/quotes/{id}` stays public). |
| `src/app/app.routes.ts` | `quotes/:id` now has `canActivate: [authGuard]`. The guard runs before the lazy `loadComponent` chunk is fetched, so a logged-out user never downloads `quote-detail`. A new lazy `login` route was added. |
| `src/app/core/auth/login-page.ts` (new) | `/login` page, which reuses `LoginPanel`. After login it navigates to `returnUrl`. `safeReturnUrl()` accepts only in-app paths: `//evil.example`, `https://…`, `/\…` and `/login` itself all fall back to `/quotes`. |
| `src/app/app.ts` / `app.html` | The header login panel is hidden on `/login`, so the page does not show two identical forms. |
| `src/app/features/quotes/components/quote-detail.ts` | The id is now read from `ActivatedRoute.paramMap`, not the snapshot, so it updates when the router reuses the component for `/quotes/a` → `/quotes/b`. A new `invalid-id` state shows "This link does not contain a valid quote id." and **sends no API request**. |
| `src/app/features/quotes/models/quote.ts` | `isQuoteId()`: a GUID regex that matches the backend's `{id:guid}` route constraint. |
| `src/app/core/view-transitions.ts` (new) + `app.config.ts` | `withViewTransitions({ onViewTransitionCreated: skipUnrelatedViewTransitions })`. Only `/quotes` ↔ `/quotes/:id` animates. All other navigations skip the transition, so they stay instant. |
| `src/styles.css`, `quote-list.html` | Shared `view-transition-name: quote-content` on the list and detail wrappers. The 200 ms morph keeps the header still. `prefers-reduced-motion: reduce` turns the animation off. |
| `*.spec.ts` | New or updated tests: `auth.guard`, `login-page`, `app.routes`, `view-transitions`, `quote-detail`, `quote-list`. `src/testing/auth.ts` is a shared test helper. |

---

## B. Screenshots

All captured on 2026-12-24 at `http://localhost:4200` in a Chrome Incognito window.

| # | File | What it shows |
|---|---|---|
| 1 | [`01-login-redirect-with-returnurl.png`](screenshots/01-login-redirect-with-returnurl.png) | **Guard redirect (10:09).** While logged out, opening `/quotes/06dac256-…` lands on `/login?returnUrl=%2Fquotes%2F06dac256-4ffd-4d8d-8244-33ca7089adc1`. The page shows "Log in to view quote details. You will be taken back to the page you asked for." The header login panel is hidden on this page. |
| 2 | [`02-quote-detail-signed-in.png`](screenshots/02-quote-detail-signed-in.png) | **Detail page when signed in (10:10).** Signed in as `creator@piece2.local` (`quotes.write`), `/quotes/2328649f-…` shows the Grace Hopper quote with its Id, Created date and Tag. |
| 3 | [`03-quote-detail-header-stays.png`](screenshots/03-quote-detail-header-stays.png) | **Same detail page (10:11).** The header and nav stay in place. Only the content area carries the shared `quote-content` view-transition name. |
| 4 | [`04-detail-chunk-lazy-loaded.png`](screenshots/04-detail-chunk-lazy-loaded.png) | **Lazy chunk loaded (10:15).** Signed in, with DevTools → Network → JS open. Opening `/quotes/06dac256-…` (Steve Jobs) requests the `quote-detail` component chunk on demand: **200 OK**. |
| 5 | [`05-detail-chunk-filtered-200.png`](screenshots/05-detail-chunk-filtered-200.png) | **Filtered to `quote-detail` (10:23).** Exactly 1 of 40 requests matches: the `quote-detail.ts` component chunk, `GET` **200 OK**. |
| 6 | [`06-logged-out-no-detail-chunk.png`](screenshots/06-logged-out-no-detail-chunk.png) | **Logged out, chunk not downloaded (10:24).** On `/quotes` while logged out (the header shows the Email/Password form), the `quote-detail` filter matches **0 / 35 requests**. The guard blocks the route before its chunk is fetched. |
| 7 | [`07-invalid-id-message.png`](screenshots/07-invalid-id-message.png) | **Invalid id (10:26).** `/quotes/12354` shows "This link does not contain a valid quote id." With the JS filter, the only `quote-detail` request is the component chunk (initiator `quote-detail.ts:68`). |
| 8 | [`08-invalid-id-no-api-request.png`](screenshots/08-invalid-id-no-api-request.png) | **No API call for an invalid id (10:27).** The same page with the Fetch/XHR filter shows **0 / 37 requests**. `isQuoteId()` rejects the id, so no API request is sent. |

### Behaviour summary

| Scenario | Result | Screenshot |
|---|---|---|
| Logged out → `/quotes/:id` | Redirect to `/login?returnUrl=…` | 1 |
| Logged in → `/quotes/:id` | Detail page renders | 2, 3 |
| `quote-detail` chunk while logged in | Fetched lazily, 200 | 4, 5 |
| `quote-detail` chunk while logged out | Not fetched | 6 |
| Malformed id (`12354`) | "Not a valid quote id" message, no API request | 7, 8 |

## C. How to reproduce

1. Backend: in `Backend-Quote/`, run `dotnet run --launch-profile http` (API on `http://localhost:5103`).
2. Frontend: in `Frontend-Quote/`, run `npm start`. `/api` is proxied to the backend.
3. Screenshot 1: in an Incognito window, open `http://localhost:4200/quotes/<any quote id>` without logging in.
4. Screenshots 2–5: log in as `creator@piece2.local` / `Test@12345`, then open a quote with **View**. In DevTools → Network, filter by `quote-detail`.
5. Screenshot 6: log out, reload `/quotes` and keep the `quote-detail` filter on.
6. Screenshots 7–8: log in again and open `http://localhost:4200/quotes/12354`. Check the JS filter, then the Fetch/XHR filter.
