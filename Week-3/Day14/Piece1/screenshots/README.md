# Screenshots to capture – Day 14 accessible quote form

Capture each one below from the running app and save it in this folder with the file name shown. Tick the box only after the file exists.

| # | File name | State | Captured |
|---|---|---|---|
| 1 | `01-empty-form.png` | Empty form | [ ] — also visible in `07-keyboard-focus.png` |
| 2 | `02-invalid-empty-author.png` | Invalid form with validation messages | [x] |
| 3 | `03-submitting.png` | Submitting state (if reproducible) | [ ] |
| 4 | `04-success.png` | Successful quote creation | [x] |
| 5 | `05-server-error-401.png` | Server-error state (if reproducible) | [x] |
| 6 | `06-axe-wcag21aa.png` | axe DevTools WCAG 2.1 AA scan results | [x] |
| 7 | `07-keyboard-focus.png` | Keyboard navigation: visible focus indicator | [x] |

### What the saved screenshots show (captured 2026-12-22)

- **`02-invalid-empty-author.png`** (11:00) — Author left empty after the field was visited: red border and "Author is required." under it. Keyboard focus has moved on to the Text field (blue focus outline). This is field-level validation on leaving a field, not the submit case (after **Add quote**, both fields would show errors and focus would go to Author).
- **`06-axe-wcag21aa.png`** (10:59) — axe DevTools (axe-core 4.14.1) on `http://localhost:4200/quotes`, **WCAG 2.1 AA**, Best Practices off: **Total issues 0** (automatic 0, guided 0, manual 0; critical/serious/moderate/minor 0). Scanned with the form in its empty state.
- **`07-keyboard-focus.png`** (10:59) — Keyboard focus on the "Quotes" header link, showing the visible focus outline. It also shows the empty "Add a quote" form with both hints ("Required. Up to 200 characters." / "Required. Up to 1000 characters.").

- **`05-server-error-401.png`** (11:01) — Valid author and text submitted while logged out. The server answered 401 and the alert region shows "Please log in before adding a quote." in the red error box; the field values are kept.
- **`04-success.png`** (11:02) — Signed in as `creator@piece2.local` (quotes.write). After **Add quote**, the form is reset, the list shows the green "Added a quote by New Quote through angular frontend. View it" notice, and the count went from 13 to 14 quotes. The spoken "Quote by … added." message is in a visually hidden status region, so it does not appear in the image.

In `02`, `06` and `07`, the user is not logged in yet (credentials typed, **Log in** not pressed), so the form shows its "Log in with an account that has the quotes.write permission" hint.

## Setup

1. Backend: in `Backend-Quote/`, run `dotnet run --launch-profile http` (API on `http://localhost:5103`).
2. Frontend: in `Frontend-Quote/`, run `npm start` and open `http://localhost:4200/quotes`. `/api` is proxied to the backend.
3. Log in with the panel in the header: `creator@piece2.local` / `Test@12345` (has `quotes.write`).
4. Capture with **Win + Shift + S** (Snipping Tool), then save the image here as PNG.

## How to reproduce each state

**1. Empty form** — After logging in, reload `/quotes`. Capture the "Add a quote" panel: labels, the "Required. Up to 200 characters." and "Required. Up to 1000 characters." hints, and the **Add quote** button. Optionally press Tab until the Author field is focused, so the blue focus outline is visible.

**2. Invalid form** — Leave both fields empty (or enter only spaces) and press **Add quote**. Both fields show "… is required." with a red border, and focus moves to Author. For a length error, paste more than 200 characters into Author instead. Capture the form with the messages and the focus outline.

**3. Submitting (if reproducible)** — Requests to a local API usually finish too fast to see. In Chrome DevTools → **Network**, set throttling to **Slow 3G** (or a custom profile with high latency). Fill both fields and press **Add quote**, then capture while the button reads **Saving…** and is disabled. Set throttling back to **No throttling** afterwards. If it still cannot be caught, leave this unchecked and say so in the submission.

**4. Successful creation** — With no throttling, enter a valid author and text and press **Add quote**. The form clears and the list shows the green "Added a quote by {author}. View it" notice. Capture the notice and the reset form together.

**5. Server error (if reproducible)** — Any one of these real cases:
- **403:** log out, log in as `reader@piece2.local` / `Test@12345` (no `quotes.write`), and submit a valid quote. Expected message: "Your account does not have the quotes.write permission."
- **401:** log out and submit a valid quote. Expected message: "Please log in before adding a quote."
- **API unavailable:** stop the backend (Ctrl+C) with the frontend still running, and submit. Expected message: "The API is unavailable right now. Make sure the backend is running, then retry."

Capture the red message under the fields and write which case you used in the file name or the submission (e.g. `05-server-error-403.png`).

**6. axe DevTools scan** — Install the axe DevTools browser extension. Open `http://localhost:4200/quotes`, logged in. Open DevTools → **axe DevTools**, choose **WCAG 2.1 AA** in the settings, and run a full-page scan. Capture the results panel showing the violation count. A second scan in the invalid state (step 2) is useful too, because error messages and `aria-invalid` only appear then.
