# Day 15 – Piece 1: Angular HTTP error handling and retry

| | |
|---|---|
| Branch | `feature/day15-angular-http` (local, not yet committed) |
| Frontend | `Frontend-Quote/` — Angular 21, standalone components, signals, zoneless |
| Backend | `Backend-Quote/` — ASP.NET Core minimal API (unchanged for this task) |

---

## A. What changed

| File | Change |
|---|---|
| `src/app/core/http/api-error.ts` | `toApiError()` maps any failure to one `ApiError` shape: `kind`, `status`, `message`, camelCase `fieldErrors`, `retryable`, optional `traceId`. 5xx never shows server text: a ProblemDetails 500 gives "The server could not process your request."; 502/503/504, or a 5xx with no ProblemDetails (the dev proxy's empty `text/plain` 500 when the backend is down), give "The API is unavailable right now. Make sure the backend is running, then retry." |
| `src/app/core/http/retry.interceptor.ts` (new) | Retries **GET only**, on statuses 0, 500, 502, 503, 504. Up to 2 retries with backoff 500 ms then 1000 ms. 4xx and writes (POST/PUT/PATCH/DELETE) are never retried. |
| `src/app/app.config.ts` | `withInterceptors([authInterceptor, retryInterceptor])`: auth is outermost, so the token is added once and the retried request is the same authorized GET. |
| `quote-list.html` / `quote-list.ts`, `quote-browser.ts` | Load-error box also lists backend field messages (`fieldErrorMessages()`), e.g. for a 400 on bad `page`/`size`. |
| `src/app/features/quotes/services/quote-api.contract.spec.ts` (new) | Contract tests using response bodies captured from the running backend on 2026-12-23. |
| `*.spec.ts` | Tests for `api-error`, `retry.interceptor`, quote list, quote browser and quote detail. |

---

## B. Screenshots

All captured on 2026-12-23 at `http://localhost:4200/quotes` with Chrome DevTools → Network open.

| # | File | What it shows |
|---|---|---|
| 1 | [`01-quotes-loaded-200.png`](screenshots/01-quotes-loaded-200.png) | **Success state (19:26).** Signed in as `creator@piece2.local` (`quotes.write`). The list shows "Showing 1–10 of 21 quotes", first quote by Steve Jobs. The `quotes` document request is **200 OK**. |
| 2 | [`02-login-401-invalid-credentials.png`](screenshots/02-login-401-invalid-credentials.png) | **Login rejected (19:29).** A wrong password for `creator@piece2.local` → `POST /api/auth/login` returns **401 Unauthorized** with `Content-Length: 0`. The UI shows "Invalid email or password." The quote list (a public GET) still loaded. |
| 3 | [`03-backend-down-retried-500.png`](screenshots/03-backend-down-retried-500.png) | **Backend stopped (19:30).** `GET /api/quotes?page=1&size=10` appears **3 times** in red: the original request and 2 retries from `retryInterceptor`. Each is **500 Internal Server Error** with `Content-Type: text/plain`, sent by the dev-server proxy, not the API. Because the 500 has no ProblemDetails body, the UI shows "The API is unavailable right now. Make sure the backend is running, then retry." and a **Retry** button. Pagination shows "No pages". |

### Mapping to the error rules

| Status | Retried? | Message in the UI | Screenshot |
|---|---|---|---|
| 200 | — | list rendered | 1 |
| 401 (login) | no (POST, 4xx) | "Invalid email or password." | 2 |
| 500 from the proxy (empty, `text/plain`) | yes, 2× (GET) | "The API is unavailable right now…" | 3 |

## C. How to reproduce

1. Backend: in `Backend-Quote/`, run `dotnet run --launch-profile http` (API on `http://localhost:5103`).
2. Frontend: in `Frontend-Quote/`, run `npm start` and open `http://localhost:4200/quotes`. `/api` is proxied to the backend.
3. Screenshot 1: log in as `creator@piece2.local` / `Test@12345`.
4. Screenshot 2: log out, then log in with a wrong password.
5. Screenshot 3: stop the backend, then reload the page. In Network, there are 3 failed `quotes?page=1&size=10` requests about 500 ms and 1000 ms apart.
