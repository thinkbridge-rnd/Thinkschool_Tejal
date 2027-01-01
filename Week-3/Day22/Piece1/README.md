# Day 22: Polly Resilience for an Outbound Dependency

## 1. Problem being solved

The Quotes API (`Day3/Piece2`) calls Microsoft Entra over HTTP to download the metadata and signing keys it needs to validate tokens. That dependency can fail briefly, stay down, respond slowly, or receive too many calls at once.

Without protection, a short outage fails user requests, and slow calls pile up inside the API. Four Polly mechanisms limit the damage:

| Problem | Mechanism | Effect |
|---|---|---|
| Brief failure | Retry with exponential backoff | Tries again after a growing delay |
| Sustained failure | Circuit breaker | Stops calling for a while |
| Slow response | Timeout | Cancels the call |
| Too many simultaneous calls | Bulkhead | Rejects the excess |

## 2. Where the code is

| File | Role |
|---|---|
| [`EntraBackchannelExtensions.cs`](../../../Day3/Piece2/Extensions/EntraBackchannelExtensions.cs) | Pipeline configuration and logging |
| [`EntraBackchannelResilienceTests.cs`](../../../Day3/Piece2/Quotes.Tests.Unit/Resilience/EntraBackchannelResilienceTests.cs) | Tests |

The pipeline already existed, built with `AddStandardResilienceHandler()` from `Microsoft.Extensions.Http.Resilience`. This task added the unsafe-method rule, made the break duration and concurrency limit explicit, and added logging for the circuit, timeouts and bulkhead. `Program.cs` and the NuGet packages did not change.

## 3. Pipeline and configuration

A request passes through the strategies in this order:

```text
Bulkhead -> Total timeout -> Retry -> Circuit breaker -> Attempt timeout -> Entra
```

| Mechanism | Setting | Value |
|---|---|---|
| Bulkhead | Concurrent requests | 1,000 |
| | Queue | 0 |
| Total timeout | Whole request, including retries | 10 s |
| Retry | Retries | 3, so at most 4 attempts |
| | Backoff | Exponential from 500 ms, with jitter |
| | Methods excluded | POST, PUT, PATCH, DELETE, CONNECT |
| Circuit breaker | Failure ratio | 50% |
| | Sampling window | 30 s |
| | Minimum throughput | 4 attempts |
| | Break duration | 5 s |
| Attempt timeout | Each attempt | 3 s |

## 4. The four mechanisms

**Retry.** Connection failures, attempt timeouts and HTTP 408, 429 and 5xx responses are retried. Without jitter, the delays are 500, 1,000 and 2,000 ms. Jitter randomises them so that many clients do not all retry at the same moment.

**Circuit breaker.** When at least half of the attempts in the window fail, and there were at least 4, calls are blocked for 5 seconds. The breaker sits inside the retry, so each retry counts as an attempt: one GET that fails all 4 attempts can open the circuit.

**Timeout.** The attempt timeout cancels a single slow try, which may then be retried. The total timeout limits how long the caller waits overall, even if retries remain.

**Bulkhead.** At most 1,000 requests run at once. With no queue, the next one is rejected immediately with `RateLimiterRejectedException`.

## 5. Why retry is limited to safe methods

A timeout does not show whether the server already did the work. Repeating a GET only reads again, but repeating a POST could create a second record.

`DisableForUnsafeHttpMethods()` also excludes PUT and DELETE. HTTP defines those as idempotent, so this is stricter than necessary, but it does not rely on every server implementing them that way. Entra metadata and keys are fetched with GET, so the existing behaviour is unchanged.

## 6. Circuit breaker lifecycle

```text
Closed --(50% of 4+ attempts fail)--> Open --(5 s pass)--> Half-Open --(probe succeeds)--> Closed
                                       ^                       |
                                       +----(probe fails)------+
```

- **Closed:** requests flow normally.
- **Open:** requests fail immediately with `BrokenCircuitException` and never reach Entra.
- **Half-Open:** one probe request is allowed through, and its result decides the next state. Polly enters this state when the first request arrives after the break, not on a background timer.

## 7. Evidence

All files are unedited `dotnet test` output.

| File | Shows |
|---|---|
| [`01-all-resilience-tests.txt`](evidence/01-all-resilience-tests.txt) | All 13 resilience tests passing |
| [`02-retry.txt`](evidence/02-retry.txt) | GET retried with growing delays; unsafe methods sent once |
| [`03-circuit-breaker.txt`](evidence/03-circuit-breaker.txt) | Full lifecycle, fail-fast, and reopening |
| [`04-timeout.txt`](evidence/04-timeout.txt) | Attempt and total timeouts |
| [`05-bulkhead.txt`](evidence/05-bulkhead.txt) | Third concurrent request rejected at a limit of 2 |
| [`06-full-unit-suite.txt`](evidence/06-full-unit-suite.txt) | Full unit test project: 246 passed, 0 failed |

Closed → Open → Half-Open → Closed, from `03-circuit-breaker.txt` (Polly's own duplicate log lines are left out here):

```text
POST -> 503; backend calls: 1
POST -> 503; backend calls: 2
POST -> 503; backend calls: 3
T+0.000s [Warning] Piece2.Resilience.EntraBackchannel: Entra backchannel circuit OPENED for 5 s. HTTP status: ServiceUnavailable
POST -> 503; backend calls: 4
GET -> BrokenCircuitException; backend calls: 4
GET -> BrokenCircuitException; backend calls: 4
T+5.000s [Information] Piece2.Resilience.EntraBackchannel: Entra backchannel circuit HALF-OPEN. Sending one probe request
T+5.000s [Information] Piece2.Resilience.EntraBackchannel: Entra backchannel circuit CLOSED. Normal traffic resumed
GET -> 200; backend calls: 5
GET -> 200; backend calls: 6
```

The circuit starts closed: the first requests reach the backend. While it is open, the backend call count stays at 4, which proves that the rejected requests never left the API.

Screenshots of the circuit breaker tests:

![Circuit opens, fails fast, half-opens, then closes after a successful probe](screenshots/01-circuit-opens-half-opens-closes.png)

![Circuit reopens when the half-open probe fails](screenshots/02-circuit-reopens-when-probe-fails.png)

## 8. How the tests work

- They run the production configuration. Only the network handler is replaced, so Entra is never contacted.
- `T+` is **simulated time**. Most tests use a clock that moves only when told to, so the real 3, 5 and 10 second settings are tested without waiting.
- Tests that check exact delays turn jitter off.
- The bulkhead test lowers the limit to 2 for itself only. Another test checks that the application's limit is still 1,000.

## 9. Running the tests

From the repository root:

```powershell
# Resilience tests, with logs
dotnet test Day3/Piece2/Quotes.Tests.Unit --filter "FullyQualifiedName~EntraBackchannelResilienceTests" --logger "console;verbosity=detailed"

# Full unit test project
dotnet test Day3/Piece2/Quotes.Tests.Unit
```

Neither command needs Docker, Azure or credentials.

## 10. Limitations

- Failures are simulated in memory. The pipeline was not tested against a real Entra outage.
- The circuit and bulkhead are held in memory, so each running copy of the API has its own.
