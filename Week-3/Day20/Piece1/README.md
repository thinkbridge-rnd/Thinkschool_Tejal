# Week 3, Day 20 – Piece 1: Transactional Outbox

When a quote is created, its `QuoteCreated` event is now saved in the same database transaction. A background relay then publishes the saved event to Azure Service Bus. If the API stops at the wrong moment, the event is not lost.

The code lives in [`Day3/Piece2`](../../../Day3/Piece2/) (ASP.NET Core, .NET 11). This folder contains only the documentation and screenshots.

> **Status on 30 December 2026:** the outbox works with the API running locally on SQL Server, and the crash-recovery tests shown below ran against SQL Server in Docker. This piece does not include a deployment to Azure.

## 1. The Problem

Before this change, the API did two separate things:

1. Save the quote in the database.
2. Put a publishing task in an in-memory queue.

If the API stopped between the two, or publishing failed, the quote existed but its event was never sent. Nothing recorded that it was missing.

## 2. The Solution

```mermaid
flowchart LR
    C["Client"] -->|"POST /api/quotes"| A["Quotes API"]
    A -->|"one transaction"| D[("Quotes +<br/>OutboxMessages")]
    D -->|"rows where SentAt is NULL"| R["OutboxRelay"]
    R -->|"publish"| T(["Topic<br/>quote-events"])
    R -->|"then set SentAt"| D
    T --> S1(["Subscription<br/>audit"])
    T --> S2(["Subscription<br/>notifications"])
```

1. **Save together.** `QuoteRepositories.AddAsync` adds the quote and the outbox message, then calls `SaveChangesAsync` once. Both are saved, or neither is.
2. **Relay.** `OutboxRelay` looks for pending messages at startup, and again 5 seconds after each check ends. It reads them in batches of 20, oldest first.
3. **Publish, then mark.** `SentAt` is set only after the send succeeds. If sending fails, the row stays pending and is tried again.

### The `OutboxMessages` table

| Column | Meaning |
|---|---|
| `Id` | ID of the outbox row |
| `Type` | Event type: `QuoteCreated` |
| `Payload` | The event as JSON, including its `MessageId` |
| `CreatedAt` | When the event was saved (UTC) |
| `SentAt` | When the event was sent (UTC); `NULL` while it is pending |

The index `IX_OutboxMessages_Unsent` covers only pending rows, so it stays small as sent rows build up.

### Main files

| File in `Day3/Piece2` | Purpose |
|---|---|
| `Outbox/OutboxMessage.cs` | The saved event |
| `Outbox/OutboxConfiguration.cs` | Table mapping and index |
| `Outbox/OutboxRelay.cs` | Publishes pending messages and sets `SentAt` |
| `Outbox/OutboxRelayOptions.cs` | Polling interval and batch size |
| `Commands/CreateQuoteCommandHandler.cs` | Creates the quote and its outbox message |
| `Repositories/QuoteRepositories.cs` | Saves both in one transaction |
| `Quotes.Tests.Integration/OutboxCrashRecoveryTests.cs` | Crash-recovery tests |

## 3. Delivery Guarantee

Delivery is **at least once**: an event is not lost, but it can be sent twice.

| When the relay stops | After a restart |
|---|---|
| Before the event is published | The row is still pending, so the event is sent |
| After publishing, but before `SentAt` is saved | The event is sent again |

A second copy has the same `MessageId` (`quote-created:<quote-id>`). The consumer finds that ID in `ProcessedMessages` and skips the work, so the audit entry and the notification are each created only once.

## 4. Apply the Database Migration

The migration `AddOutboxMessages` creates the table. SQLite is migrated when the API starts. For a local SQL Server database, run this from `Day3\Piece2`:

```powershell
dotnet ef database update `
  --project .\Piece2.Migrations.SqlServer\Piece2.Migrations.SqlServer.csproj `
  --startup-project .\Piece2.Migrations.SqlServer\Piece2.Migrations.SqlServer.csproj `
  -- "Server=localhost\MSSQLSERVER01;Database=ThinkBridgeServiceBusTest;Integrated Security=true;TrustServerCertificate=true"
```

Change the server and database names to match your computer. The migrations project must also be the startup project. With `Piece2.csproj` as the startup project, EF Core looks for the migrations DLL in the wrong folder and reports `File '...Piece2.Migrations.SqlServer.dll' not found`.

## 5. Manual Test

The API ran locally with the SQL Server database `ThinkBridgeServiceBusTest`. Times in the tables are UTC.

### Step 1: Create a quote

`POST /api/quotes` returned `201 Created` for quote `ff731e32-...`.

![Postman shows 201 Created for the first quote](screenshots/01-create-quote-201-created.png)

### Step 2: The event is saved and pending

The outbox row has the same `CreatedAt` as the quote (06:32:52). `SentAt` is `NULL`, so the event is waiting to be sent.

![The outbox row with SentAt NULL and status Pending](screenshots/02-outbox-message-pending.png)

### Step 3: The relay sends the event

The same row now has a `SentAt` value (06:37:36), almost five minutes after the quote was created. The message initially remained pending because Service Bus was disabled when the quote was created. After Service Bus was configured and the application restarted, the outbox relay picked up the pending message, published it, and updated `SentAt`.

![The same outbox row with SentAt filled in](screenshots/03-outbox-message-sent.png)

### Step 4: Create a second quote

A second request returned `201 Created` for quote `0e1fd563-...`.

![Postman shows 201 Created for the second quote](screenshots/04-create-second-quote-201-created.png)

### Step 5: Both events are sent

Each of the two new quotes has its own outbox row with the status `Sent`. The second event was sent about 3 seconds after its quote was created. The two older quotes have no outbox row because they were created before the outbox existed.

![Quotes and outbox messages, both events sent](screenshots/05-quotes-and-outbox-messages-sent.png)

## 6. Crash-Recovery Tests

Two tests interrupt the relay, then start a second copy of the app on the same database. Both run on SQLite and on SQL Server.

| Test | What it proves |
|---|---|
| `RelayStopsBeforePublishing_AfterRestart_PublishesThePendingMessage` | A pending event is sent after a restart |
| `RelayStopsAfterPublishing_BeforeSavingSentAt_RepublishesAndTheConsumerProcessesItOnce` | An event sent twice is processed only once |

The latest run completed successfully: **4 tests in total, 4 passed, 0 failed, 0 skipped** (two tests on two databases).

The screenshot shows the end of that run, with the SQL Server result for the first test:

- **After the interruption:** the event is still pending (`SentAt: NULL`, `accepted sends: 0`).
- **After the restart:** the second app published the event and filled in `SentAt` (`accepted sends: 1`).
- **Summary:** 4 passed, 0 failed, 0 skipped.

`SentAt` shows 09:10:00 because the tests use a fixed clock, not the real time.

![SQL Server crash-recovery test passed, with the final summary of 4 passed tests](screenshots/06-crash-recovery-tests-sql-server.png)

### Duplicate delivery

This screenshot is from an earlier SQL Server run. It shows the second test, where the relay stops after publishing but before `SentAt` is saved:

- **After the interruption:** the event was sent once (`accepted sends: 1`), but `SentAt` is still `NULL`.
- **After the restart:** the event was sent again (`accepted sends: 2`). Both copies have the same `MessageId`.
- **Processed once per subscription:** `audit` and `notifications` both marked the second copy as `duplicate: True`. There are still two `ProcessedMessages` rows (one per subscription), one audit entry and one notification.

![The same event sent twice, with the second copy marked as a duplicate by both subscriptions](screenshots/07-duplicate-delivery-idempotency.png)

To run the crash-recovery tests from `Day3\Piece2` (the SQL Server tests need Docker):

```powershell
dotnet test Quotes.Tests.Integration --filter "FullyQualifiedName~OutboxCrashRecoveryTests" --logger "console;verbosity=detailed"
```

The tests use the real relay, publisher and consumer with a fake Service Bus client. The interruption is simulated inside the test; no process is killed.

## 7. Known Limitations

- **No attempt limit.** A message that can never be sent is tried again in every check.
- **Sent rows are never deleted,** so `OutboxMessages` keeps growing.
- **Several running copies of the API can send the same event.** The consumer skips the duplicates.
- **Without Service Bus settings, events stay pending.** They are all sent once Service Bus is configured.
