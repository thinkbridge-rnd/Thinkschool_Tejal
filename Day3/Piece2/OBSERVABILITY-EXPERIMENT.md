# Observability Experiment: Diagnosing Artificial Latency with OpenTelemetry

**Project:** Day3/Piece2
**Branch:** `feature/azure-application-insights`

## 1. Objective

Check that local OpenTelemetry distributed tracing can find the source of slow responses in the API. A temporary, artificial delay was added to the `GET /api/quotes` request path. The traces were then used to:

- see where the time went inside the request,
- tell application-level delay apart from database time, and
- confirm that the latency was gone after the fix.

## 2. Before the Fix: Trace

| Span | Duration |
|------|----------|
| `GET /api/quotes` (request) | **1.55 s** |
| SQLite query #1 | 7.06 ms |
| SQLite query #2 | 5.88 ms |

The two SQLite spans add up to about 13 ms, a very small part of the 1.55 s request. About 1.5 s of the request was spent outside any database span.

## 3. Diagnosis

The trace showed a long gap inside the request span before the database spans started. Since the SQLite queries were fast, the database was ruled out as the cause.

The cause was a `Thread.Sleep(1500)` call in the request path. It blocked the request thread for 1.5 s at the application level before the database query ran. This matches the roughly 1.5 s gap seen in the trace.

## 4. Fix

Removed the temporary `Thread.Sleep(1500)` from the request path.

## 5. After the Fix: Trace

| Span | Duration |
|------|----------|
| `GET /api/quotes` (request) | **0.26 s** |
| SQLite query #1 | 26.85 ms |
| SQLite query #2 | 8.56 ms |

### Before and after

| Metric | Before | After | Change |
|--------|--------|-------|--------|
| `GET /api/quotes` | 1.55 s | 0.26 s | about 1.29 s faster (about 83% less) |
| SQLite query #1 | 7.06 ms | 26.85 ms | +19.79 ms |
| SQLite query #2 | 5.88 ms | 8.56 ms | +2.68 ms |

The SQLite spans were slightly slower in the after-fix run. These are millisecond-level differences between single runs and do not explain the change in overall request time. The drop of about 1.29 s in request duration comes from removing the 1.5 s blocking sleep.

## 6. Conclusion

Local OpenTelemetry tracing found the artificial application latency and confirmed that it was removed. The trace showed that the delay was in application code, not in the database, which led straight to the `Thread.Sleep(1500)` call. A second trace after the fix showed request duration falling from 1.55 s to 0.26 s.

## 7. Evidence

Screenshots of the before-fix and after-fix traces are kept separately. Attach them to the submission with this report.
