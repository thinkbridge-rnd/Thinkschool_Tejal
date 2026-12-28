# Day 18 – Piece 1: Background Processing in .NET

This piece adds an in-memory background queue to the Quotes API. After a quote is created, the API hands an audit log entry to a background worker instead of writing it inside the request.

The code lives in [`Day3/Piece2`](../../../Day3/Piece2/) (ASP.NET Core, .NET 11). This folder contains only the documentation.

---

## 1. Overview

**Background processing** means running work outside the HTTP request that triggered it. The request does the essential part, hands over the rest, and responds. A separate worker completes the remaining work.

Some work is slow but not needed for the response, such as sending an email, calling a third-party service, or generating a report. Doing it inside the request causes three problems:

- **Slow responses:** the client waits for work whose result it does not need.
- **Unnecessary failures:** a broken email server could make a successful save look like a failure.
- **Tied-up resources:** the request keeps its connection and scoped services, such as the `DbContext`, for longer.

A simple rule: **if the client needs the result, keep the work in the request. If not, it is a candidate for the background.** Saving the quote stays in the request; the audit log entry does not.

> Writing one log entry is already fast. It is used here as a small, safe example of the pattern, not because it was a performance problem.

---

## 2. What Was Implemented

| Part | What it does | File |
|---|---|---|
| `IBackgroundTaskQueue` | Defines `EnqueueAsync` and `DequeueAsync` | [`IBackgroundTaskQueue.cs`](../../../Day3/Piece2/Services/IBackgroundTaskQueue.cs) |
| `BackgroundTaskQueue` | First-in, first-out queue built on `System.Threading.Channels`, with a capacity of 100 | [`BackgroundTaskQueue.cs`](../../../Day3/Piece2/Services/BackgroundTaskQueue.cs) |
| `BackgroundTaskWorker` | Inherits from `BackgroundService`; runs queued tasks one at a time | [`BackgroundTaskWorker.cs`](../../../Day3/Piece2/Services/BackgroundTaskWorker.cs) |
| Dependency injection | Registers the queue and the worker | [`InfrastuctureExtensions.cs`](../../../Day3/Piece2/Extensions/InfrastuctureExtensions.cs) |
| Audit logging | `POST /api/quotes` enqueues an audit task after a successful save | [`QuoteEndpoints.cs`](../../../Day3/Piece2/Endpoints/QuoteEndpoints.cs) |

**The queue is bounded.** An unbounded queue could keep growing until the process runs out of memory. This one holds at most 100 waiting tasks. When it is full, `BoundedChannelFullMode.Wait` makes the caller wait for space, so no task is dropped.

**A task is a delegate** that receives what it needs when it runs:

```csharp
Func<IServiceProvider, CancellationToken, Task>
```

**Registration:**

```csharp
services.AddSingleton<IBackgroundTaskQueue, BackgroundTaskQueue>();
services.AddHostedService<BackgroundTaskWorker>();
```

The queue is a singleton because every request and the worker must share the same instance.

---

## 3. Architecture and Execution Flow

```mermaid
sequenceDiagram
    participant C as Client
    participant A as POST /api/quotes
    participant D as Database
    participant Q as BackgroundTaskQueue
    participant W as BackgroundTaskWorker

    C->>A: Create quote
    A->>D: Save quote (awaited)
    D-->>A: Saved
    A->>Q: Enqueue audit task
    A-->>C: 201 Created
    W->>Q: Dequeue
    Q-->>W: Audit task
    W->>W: Create scope, log audit entry, dispose scope
```

The worker runs independently, so it may write the audit entry just before or just after the client receives the response.

1. **Save.** The API validates and saves the quote within the request. "Synchronously" here means the request waits for the save; the code itself uses `async`/`await`.
2. **Enqueue.** Only after a successful save is the audit task queued. Rejected requests (400, 401, 403) and failed saves (500) enqueue nothing.
3. **Respond.** The API returns the same `201 Created` response as before, with the quote and its `Location` header.
4. **Dequeue and run.** The worker takes the next task and runs it.
5. **Log.** The task logs the quote ID and author:

   ```text
   Audit: quote {QuoteId} was created with author {Author}
   ```

### Details that matter

- **Each task gets its own DI scope.** The request's scoped services may already be disposed when the task runs. The worker therefore creates a new scope for each task and disposes it afterwards.
- **Tasks capture plain values only.** The audit task captures the quote ID and author, not the `HttpContext` or `DbContext`.
- **The request's token is not used to enqueue.** The quote is already saved, so a client disconnecting at that moment must not lose the audit task. The endpoint passes `CancellationToken.None`.
- **One failed task does not stop the worker.** The exception is logged, and the worker continues with the next task. The failed task is not retried.

---

## 4. Graceful Shutdown

A `CancellationToken` is a *request* to stop. It does not forcibly end code; the running code must observe it. When the application shuts down, .NET cancels the `stoppingToken` passed to the worker's `ExecuteAsync`.

| Worker state at shutdown | What happens |
|---|---|
| **Waiting for a task** | `DequeueAsync(stoppingToken)` throws `OperationCanceledException`. The worker treats this as a normal stop and exits. |
| **Running a task** | The task receives the same token. If it observes the token, it stops early and the worker exits. If it ignores the token, the worker waits for it to finish, up to the host's shutdown timeout (30 seconds by default). |

- **Scope disposal:** the scope is created with `await using`, so it is disposed whether the task completes, fails, or is cancelled.
- **Cancellation that is not a shutdown:** a task can be cancelled for its own reasons, such as an HTTP timeout. The worker logs that as a task failure and keeps running.
- **The audit task** ignores its token because it only writes one log entry and finishes immediately.

> **Pending tasks may be lost.** The queue is in memory and is not drained on shutdown. "Graceful" here means the worker stops cleanly, not that all queued work is completed.

---

## 5. IHostedService vs BackgroundService vs Hangfire

| | `IHostedService` | `BackgroundService` | Hangfire |
|---|---|---|---|
| **What it is** | Application lifecycle interface | Base class that implements `IHostedService` | Third-party job framework |
| **What you write** | `StartAsync` and `StopAsync` | `ExecuteAsync` | Methods that Hangfire calls as jobs |
| **Best for** | Work at startup or shutdown | Long-running loops, such as reading a queue | Jobs that must be reliable or scheduled |
| **Survives a restart** | Not built in | Not built in | Yes, with persistent storage |
| **Retries** | Write your own | Write your own | Built in |
| **Scheduling** | Write your own | Write your own | Delayed and recurring jobs |
| **Monitoring** | Your own logs and metrics | Your own logs and metrics | Built-in dashboard |
| **Extra setup** | None | None | NuGet packages and job storage, such as SQL Server |

`BackgroundService` suits this piece: the worker is one long-running loop, and losing an audit log entry is acceptable for this exercise.

**Hangfire is preferable when:**

- jobs must survive restarts, crashes, or deployments;
- failed jobs should be retried automatically;
- jobs run later or on a schedule, such as a nightly report;
- several application instances should share the work;
- people need to see job status and re-run failures.

Hangfire can run a job more than once, for example after a crash partway through, so its jobs should be safe to repeat.

---

## 6. Testing and Verification

### Results

| Test project or class | Result |
|---|---|
| `Quotes.Tests.Unit` | 152 passed |
| `Tests.Integration` (SQLite), full suite, run 1 | 151 passed, 0 failed, 0 skipped |
| `Tests.Integration` (SQLite), full suite, run 2 | 151 passed, 0 failed, 0 skipped |
| `Tests.Domain` | 47 passed |
| `Post_RealQueueAndWorker_WritesAuditEntry`, run alone | 1 passed |
| `Quotes.Tests.Integration` (SQL Server) | 86 passed, 0 failed, 0 skipped |
| `ClockEndpointTests` | Passed |

These counts should not be added together, because coverage may overlap. The 151 `Tests.Integration` tests already include the 7 in `QuoteCreatedAuditTaskTests`.

### Test interference: cause and fix

`Post_RealQueueAndWorker_WritesAuditEntry` originally passed alone but timed out in the full suite.

- **Cause:** parallel test hosts shared Serilog's global logger (`Log.Logger`). When another host started or stopped, it replaced or closed that logger, so the audit entry never reached the test that was waiting for it. The queue and worker were not at fault.
- **Fix:** the test's host now uses its own isolated logger factory, which writes directly to the test's recorder. Production code, assertions and the timeout did not change.
- **What the test covers:** it uses the real endpoint, queue and worker. It does not verify the global Serilog pipeline.

### What the background-processing tests cover

- **Queue:** task order, waiting when full, no lost tasks with concurrent writers, and cancellation.
- **Worker:** a separate scope per task, continuing after a failure, and clean shutdown while waiting or running.
- **Registration:** one singleton queue and one hosted worker.
- **Endpoint:** the task is enqueued only after a successful save, the 201 response is correct, and the audit entry contains the quote ID and author.

### Running the tests

From `Day3/Piece2`:

```bash
dotnet test Quotes.Tests.Unit
dotnet test Tests.Domain
dotnet test Tests.Integration

# Needs Docker running: starts a SQL Server container
dotnet test Quotes.Tests.Integration

# A console program, not a dotnet test project; prints PASS on success
dotnet run --project Tests
```

---

## 7. Limitations and Future Improvements

| Limitation | Possible improvement |
|---|---|
| In-memory tasks are lost if the process stops | Use Hangfire, a durable message queue, or a database-backed queue |
| The quote could be saved but its audit task lost if the process stops in between | Save the task in the same database transaction as the quote (the outbox pattern) |
| Failed tasks are logged but not retried | Add a retry policy, or use Hangfire |
| Tasks run one at a time, so one slow task delays the rest | Allow a limited number of tasks to run in parallel |
| When the queue is full, `POST /api/quotes` waits for space, even if the client disconnects | Monitor queue length; add a time limit or a fallback |
| Each application instance has its own queue | Use shared storage or a message broker |
| There is no view of queue length or failures beyond the logs | Add metrics and a health check |
| The audit entry is only a log message, not a permanent audit record | Store audit records in a database table |
| The audit test does not verify the global Serilog pipeline | Add a separate test for the logging configuration |
