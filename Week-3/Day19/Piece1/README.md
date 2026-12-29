# Week 3, Day 19 – Piece 1: Pub/Sub with Azure Service Bus

When a quote is created, the Quotes API publishes an event to an Azure Service Bus topic. Two independent subscribers each receive a copy: one writes an audit record, the other stores a simulated notification.

The code lives in [`Day3/Piece2`](../../../Day3/Piece2/) (ASP.NET Core, .NET 11). This folder contains only the documentation.

> **Status on 29 December 2026:** the code is written and tested, and the Azure resources and database tables are in place. The API, **running locally**, has sent and processed a quote event through the **real Azure Service Bus** ([evidence](#local-api-with-the-real-azure-service-bus)) and dead-lettered a poison message there ([evidence](#poison-message-with-the-real-azure-service-bus)). **The new code is not deployed to Azure yet, so the Container App and its Managed Identity are still untested.** See [Section 11](#11-completed-and-pending-work).

## Contents

1. [Task Overview](#1-task-overview)
2. [Azure Service Bus Setup](#2-azure-service-bus-setup)
3. [Managed Identity Authentication](#3-managed-identity-authentication)
4. [Publisher](#4-publisher)
5. [Subscribers](#5-subscribers)
6. [Idempotency](#6-idempotency)
7. [Retries and Dead-Letter Handling](#7-retries-and-dead-letter-handling)
8. [Azure SQL Changes](#8-azure-sql-changes)
9. [Testing](#9-testing)
10. [Deployment and Verification](#10-deployment-and-verification)
11. [Completed and Pending Work](#11-completed-and-pending-work)
12. [Known Limitations](#12-known-limitations)

---

## 1. Task Overview

### What we implemented

- A **publisher** that sends one event for each new quote.
- A **topic** with two **subscriptions**, `audit` and `notifications`.
- **Competing consumers** that share the work of each subscription.
- **Idempotent handlers**, so receiving a message twice has only one effect.
- **Dead-letter handling** for messages that cannot be processed.
- **Managed Identity** sign-in, so there is no Service Bus password or key.

### Why use Pub/Sub?

Without messaging, the code that creates a quote would have to call the audit and notification code directly. Every new reaction to a quote would mean changing that code.

With **publish/subscribe (Pub/Sub)**, the publisher only announces "a quote was created". It does not know who is listening. A new subscriber can be added without changing the publisher, and a failure in one subscriber does not affect the other.

### Key terms

| Term | Meaning |
|---|---|
| **Broker** | The service that stores and delivers messages: Azure Service Bus |
| **Namespace** | The container for topics, with its own host name |
| **Topic** | Where the publisher sends messages |
| **Subscription** | A subscriber's own copy of the topic's messages |
| **Consumer** | Code that receives and handles messages |
| **Dead-letter queue (DLQ)** | Where a subscription keeps messages that could not be processed |

### Architecture

```mermaid
flowchart LR
    C["Client"] -->|"POST /api/quotes"| A["Quotes API"]
    A -->|"1. save quote"| D[("Azure SQL")]
    A -->|"2. add task"| Q["BackgroundTaskQueue<br/>(in memory)"]
    Q --> P["QuoteEventPublisher"]
    P -->|"3. publish"| T(["Topic<br/>quote-events"])
    T --> S1(["Subscription<br/>audit"])
    T --> S2(["Subscription<br/>notifications"])
    S1 --> H1["AuditQuoteCreatedHandler"]
    S2 --> H2["NotificationQuoteCreatedHandler"]
    H1 -->|"QuoteAuditEntries"| D
    H2 -->|"QuoteNotifications"| D
    S1 -. "cannot be processed" .-> X1(["audit DLQ"])
    S2 -. "cannot be processed" .-> X2(["notifications DLQ"])
```

The publisher and both consumers run inside the same application, the `quotes-api` Container App. The diagram shows the design. So far it has run only with the API on a development computer, not in the Container App.

---

## 2. Azure Service Bus Setup

**Status: completed.** The settings below were confirmed with read-only Azure CLI queries on 29 December 2026.

| Resource | Name | Settings |
|---|---|---|
| Resource group | `rg-thinkschool` | Existing |
| Namespace | `thinkschool-quotes-bus` | Standard tier, Central India |
| Topic | `quote-events` | Messages expire after 14 days; broker duplicate detection off |
| Subscriptions | `audit`, `notifications` | Max delivery count 3, lock duration 1 minute |

The commands below show how to create the same setup. They are a reference, not a record of how the existing resources were created. **You do not need to run them again.** They are written for PowerShell; sign in first with `az login`.

### Step 1: Create the Standard namespace

```powershell
az servicebus namespace create --resource-group rg-thinkschool --name thinkschool-quotes-bus --location centralindia --sku Standard
```

**Why Standard?** The cheaper Basic tier supports queues but not topics, and Pub/Sub needs a topic. Namespace names must be unique across Azure.

### Step 2: Create the topic

```powershell
az servicebus topic create --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --name quote-events --default-message-time-to-live P14D
```

**Why a topic, not a queue?** Each queue message goes to one consumer. A topic gives every subscription its own copy.

### Step 3: Create the two subscriptions

```powershell
az servicebus topic subscription create --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --topic-name quote-events --name audit --max-delivery-count 3 --lock-duration PT1M

az servicebus topic subscription create --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --topic-name quote-events --name notifications --max-delivery-count 3 --lock-duration PT1M
```

| Setting | What it does | Why this value |
|---|---|---|
| **Max delivery count: 3** | After 3 failed deliveries, the message moves to the DLQ | Allows for a brief failure without retrying a bad message forever |
| **Lock duration: 1 minute** (`PT1M`) | Hides a message from other consumers while one handles it | Handling is normally quick; if a consumer crashes, the message becomes available again within a minute |

For slower work, the consumer renews the lock for up to 2 minutes.

### Step 4: Check the result

```powershell
az servicebus topic subscription list --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --topic-name quote-events --query "[].{name:name, maxDelivery:maxDeliveryCount, lock:lockDuration}" --output table
```

---

## 3. Managed Identity Authentication

**Status: identity, roles and code completed. Sign-in with the Container App's managed identity is not yet tested.**

### Why not a connection string or SAS key?

A Service Bus connection string normally contains a SAS (shared access signature) key, which works like a password: anyone who has it can use it.

| | Connection string / SAS key | Managed Identity |
|---|---|---|
| Secret to store | Yes | **None** |
| Can leak through code or logs | Yes | No key to leak |
| Rotation | You must do it | Azure does it |
| Permissions | Belong to whoever holds the key | Belong to one application |

### Step 1: Give the Container App an identity

A **system-assigned managed identity** is an account that Azure creates for one resource and deletes with it. `quotes-api` already has one.

```powershell
az containerapp identity assign --resource-group rg-thinkschool --name quotes-api --system-assigned
```

### Step 2: Give the identity two roles

An identity has no Service Bus access until it receives a role. Both of these roles are already assigned:

| Role | Needed by |
|---|---|
| **Azure Service Bus Data Sender** | Publisher |
| **Azure Service Bus Data Receiver** | Consumers |

```powershell
$principalId = az containerapp show --resource-group rg-thinkschool --name quotes-api --query identity.principalId --output tsv
$topicId = az servicebus topic show --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --name quote-events --query id --output tsv

az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal --role "Azure Service Bus Data Sender" --scope $topicId
az role assignment create --assignee-object-id $principalId --assignee-principal-type ServicePrincipal --role "Azure Service Bus Data Receiver" --scope $topicId
```

**Why assign them on the topic?** This is *least privilege*: the app can use `quote-events` and nothing else in the namespace. New role assignments can take a few minutes to work.

### Step 3: Use the identity in code

From [`InfrastuctureExtensions.cs`](../../../Day3/Piece2/Extensions/InfrastuctureExtensions.cs):

```csharp
services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential());
services.AddSingleton(provider => new ServiceBusClient(
    provider.GetRequiredService<IOptions<ServiceBusOptions>>().Value.FullyQualifiedNamespace,
    provider.GetRequiredService<TokenCredential>()));
```

`DefaultAzureCredential` tries several sign-in methods. In the Container App it uses the managed identity; on a developer's computer it can use `az login` or Visual Studio. The same code therefore works in both places.

The publisher and the consumers share one `ServiceBusClient`, so they also share one connection.

### Step 4: Configure the namespace

| Setting | Environment variable | Default |
|---|---|---|
| `ServiceBus:FullyQualifiedNamespace` | `ServiceBus__FullyQualifiedNamespace` | Empty: messaging is off |
| `ServiceBus:TopicName` | `ServiceBus__TopicName` | `quote-events` |

- **Messaging is off by default.** Without a namespace, no publisher or consumer is registered, so local development and tests need no broker.
- **Use only the host name**, without `sb://`, a port or a path. Any other value stops the API at startup. The error does not repeat the value, in case someone pasted a connection string by mistake.

---

## 4. Publisher

**Status: implemented, and tested from a local API with the real Azure Service Bus. Not yet deployed.**

### How creating a quote publishes an event

1. `POST /api/quotes` validates and **saves** the quote.
2. Only after a successful save, the endpoint adds a publish task to the background queue. A rejected or failed request publishes nothing.
3. The API returns `201 Created` without waiting for Service Bus.
4. `BackgroundTaskWorker` runs the task, and `QuoteEventPublisher` sends the message.

From [`QuoteEndpoints.cs`](../../../Day3/Piece2/Endpoints/QuoteEndpoints.cs):

```csharp
if (eventPublisher is not null)
    await backgroundTasks.EnqueueAsync(
        CreatePublishTask(quote.Id, quote.Author), CancellationToken.None);
```

`eventPublisher` is `null` when messaging is off.

### Why use the background queue?

It is the queue built on [Day 18](../../../Week-3/Day18/Piece1/README.md). A slow or unavailable broker does not delay the response, as long as the queue has space. If publishing fails, the worker logs the error and continues with the next task.

### Message structure

The body is JSON:

```json
{
  "MessageId": "quote-created:3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "QuoteId": "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
  "Author": "Example Author"
}
```

The values above are examples. `Author` is the author at the time of creation, because the quote can be edited later.

### Deterministic MessageId

```csharp
new($"quote-created:{quoteId}", quoteId, author)
```

**Deterministic** means the same quote always produces the same ID. If the event is published twice, both messages have the same ID, and the consumers can recognise the duplicate. A random ID would make them look like two different events.

The ID is also set on the Service Bus message itself.

---

## 5. Subscribers

**Status: implemented, and tested from a local API with the real Azure Service Bus. Not yet deployed.**

| Subscription | Handler | Saves to |
|---|---|---|
| `audit` | [`AuditQuoteCreatedHandler`](../../../Day3/Piece2/ServiceBus/Messaging/AuditQuoteCreatedHandler.cs) | `QuoteAuditEntries` |
| `notifications` | [`NotificationQuoteCreatedHandler`](../../../Day3/Piece2/ServiceBus/Messaging/NotificationQuoteCreatedHandler.cs) | `QuoteNotifications` |

The notification is **simulated**: the text `New quote by {author}` is stored, but nothing is sent. The subscriptions have no custom filters, so each receives every event.

### Processing and completion

[`QuoteEventConsumer`](../../../Day3/Piece2/ServiceBus/Messaging/QuoteEventConsumer.cs) is a hosted service, so it starts and stops with the API. For each message it:

1. checks that the content is valid;
2. creates a new dependency-injection scope, and so a new `DbContext`;
3. runs the handler, which saves to the database;
4. **completes** the message, which removes it from the subscription.

```csharp
new ServiceBusProcessorOptions
{
    AutoCompleteMessages = false,
    MaxConcurrentCalls = MaxConcurrentCalls,          // 2
    MaxAutoLockRenewalDuration = MaxLockRenewal       // 2 minutes
}
```

**Why complete last?** If the API stops before saving, the message is still in Service Bus and will be delivered again. Completing it first could lose the work. `AutoCompleteMessages = false` keeps this step under our control.

### Competing consumers

Consumers of the **same** subscription compete: each message goes to one of them at a time. **Different** subscriptions do not compete, because each has its own copy.

Each running copy (replica) of the API handles up to 2 messages at once per subscription:

| Replicas | Per subscription | Both subscriptions |
|---|---|---|
| 1 (current minimum) | 2 | 4 |
| 3 (current maximum) | 6 | 12 |

Adding replicas therefore increases throughput without code changes. Because messages are handled in parallel, their order is not guaranteed.

---

## 6. Idempotency

**Status: implemented and tested locally, including on SQL Server.**

### Why it is needed

Service Bus delivers a message **at least once**, so duplicates can happen. For example, the API could save its work and then crash before completing the message. Service Bus would deliver that message again.

An **idempotent** handler gives the same result whether it handles a message once or several times.

### The `ProcessedMessages` table

This table remembers what has been handled. Its primary key is **`(Subscription, MessageId)`**.

Both parts are needed because both subscriptions receive the same `MessageId`. With `MessageId` alone, the first subscription to finish would make the other skip its work.

### How a message is processed

From [`IdempotentMessageProcessor.cs`](../../../Day3/Piece2/ServiceBus/Messaging/IdempotentMessageProcessor.cs):

1. **Check** whether `(Subscription, MessageId)` already exists. If it does, save nothing.
2. **Add** the `ProcessedMessages` row and the audit or notification row.
3. **Save both** with one `SaveChangesAsync`, which is one database transaction.

| Situation | Result |
|---|---|
| New message | Both rows are saved and the message is completed |
| Duplicate | Nothing is saved and the message is completed |
| Save fails | Neither row is saved, so a retry can start again safely |
| Two copies at the same moment | The primary key rejects the second save; it is recognised as a duplicate |

**Why one transaction?** With two separate saves, a crash between them could mark a message as handled without its work, or do the work without recording it.

---

## 7. Retries and Dead-Letter Handling

**Status: implemented. Invalid messages are tested with the emulator and with the real Azure Service Bus. Retries (3 failed deliveries) are tested only with the emulator.**

| What happens | Result |
|---|---|
| Handler succeeds | Message is completed |
| Message is a duplicate | Completed without a second effect |
| Handler throws an error | Message is released and delivered again |
| 3 deliveries have failed | Service Bus moves the message to the DLQ |
| Message is invalid | Consumer moves it to the DLQ immediately |

### Retries

When a handler throws, the consumer lets the error continue to the Service Bus SDK. The SDK **abandons** the message, which makes it available again without a delay. The **max delivery count** of 3 stops this from repeating forever.

### Invalid messages

Retrying cannot fix bad content, so invalid messages are not retried. A message is invalid when:

- its body is not valid JSON for this message type;
- `MessageId`, `QuoteId` or `Author` is missing;
- the `MessageId` in the body differs from the one on the Service Bus message.

These go to the DLQ with the reason `InvalidMessage`.

### Poison-message demonstration (emulator)

> **This is local test evidence, not proof from Azure.** It was carried out on 29 December 2026 with the Azure Service Bus **emulator**, running in Docker on a development computer.

A **poison message** is one that can never be processed successfully. Two cases were tested:

| | Invalid message | Handler that always fails |
|---|---|---|
| Test | `QuoteId` was not a GUID | Valid message, but the `audit` handler always threw an error |
| Deliveries | 1 | 3 |
| DLQ reason | `InvalidMessage` | `MaxDeliveryCountExceeded` |
| Result for `notifications` | Its own copy also went to its DLQ | Handled normally |

The invalid demo message had the ID `poison-demo-20261229-113357-9ca00acc` and appeared in both DLQs.

The emulator, its test file and the demo messages were later removed, so this demonstration cannot be repeated from the current code.

The invalid-message case was later repeated with the real Azure Service Bus: see [Section 9](#poison-message-with-the-real-azure-service-bus).

---

## 8. Azure SQL Changes

**Status: completed. The migration was applied manually to Azure SQL and verified on 29 December 2026.**

### The three new tables

All columns are `NOT NULL`.

| Table | Columns | Primary key |
|---|---|---|
| `ProcessedMessages` | `Subscription nvarchar(50)`, `MessageId nvarchar(128)`, `ProcessedAt datetime2` | `Subscription`, `MessageId` |
| `QuoteAuditEntries` | `Id uniqueidentifier`, `QuoteId uniqueidentifier`, `Author nvarchar(200)`, `CreatedAt datetime2` | `Id` |
| `QuoteNotifications` | `Id uniqueidentifier`, `QuoteId uniqueidentifier`, `Text nvarchar(300)`, `CreatedAt datetime2` | `Id` |

`QuoteId` is deliberately not a foreign key: these rows are a separate history.

### Migration details

| Database | Migration | How it is applied |
|---|---|---|
| Azure SQL / SQL Server | [`20261229045623_AddMessageProcessing`](../../../Day3/Piece2/Piece2.Migrations.SqlServer/Migrations/20261229045623_AddMessageProcessing.cs) | Manually |
| SQLite (local default) | [`20261229045612_AddMessageProcessing`](../../../Day3/Piece2/Migrations/20261229045612_AddMessageProcessing.cs) | Automatically when the API starts |

- **Why manually?** Startup migration is off by default for SQL Server, so a deployment cannot change the shared database unexpectedly.
- **Is existing data affected?** No. The migration only creates three tables and adds one row to `__EFMigrationsHistory`.
- **Why before deployment?** Without these tables, every message would fail 3 times and go to the DLQ.

The full SQL script is [`azure-sql-schema.sql`](../../../Day3/Piece2/Piece2.Migrations.SqlServer/Scripts/azure-sql-schema.sql). It skips migrations that are already recorded.

### Check the tables (read-only)

```sql
SELECT [MigrationId] FROM [__EFMigrationsHistory] ORDER BY [MigrationId];

SELECT [name] FROM sys.tables
WHERE [name] IN (N'ProcessedMessages', N'QuoteAuditEntries', N'QuoteNotifications');
```

Expect `20261229045623_AddMessageProcessing` in the first result and three tables in the second.

---

## 9. Testing

### Local test results (29 December 2026)

| Test project | What it covers | Result |
|---|---|---|
| `Quotes.Tests.Unit` | Publisher, consumer, configuration and other units | **192 passed** |
| `Tests.Integration` | The API with SQLite | **158 passed** |
| `Quotes.Tests.Integration` | The API and handlers with SQL Server in Docker | **100 passed** |
| `Tests.Domain` | Business rules | **47 passed** |
| `Tests` | Clock endpoint check | **Passed** |

No tests failed or were skipped.

**These results are from after the emulator cleanup.** All five projects were rerun once the emulator files had been removed and the Service Bus code had been moved into `Day3/Piece2/ServiceBus/`. The 5 emulator tests are not included: they had passed earlier against the emulator and were removed with it.

### Run the tests

From the repository root:

```powershell
dotnet test Day3/Piece2/Quotes.Tests.Unit
dotnet test Day3/Piece2/Tests.Integration
dotnet test Day3/Piece2/Quotes.Tests.Integration   # Docker must be running
dotnet test Day3/Piece2/Tests.Domain
dotnet run --project Day3/Piece2/Tests             # Clock endpoint check
```

### Local API with the real Azure Service Bus

**Result: successful, 29 December 2026.** One quote was sent through the whole flow, with the API running on a development computer and connected to the real Azure Service Bus.

| Part | Used in this test |
|---|---|
| API | Running locally at `http://localhost:5103` |
| Service Bus | Real Azure namespace, set with `ServiceBus__FullyQualifiedNamespace=thinkschool-quotes-bus.servicebus.windows.net` |
| Database | Local SQL Server database `ThinkBridgeServiceBusTest`, not Azure SQL |

**1. The quote was created.** `POST /api/quotes` returned `201 Created` with the quote ID `45db46d4-f960-4d0b-b3bb-48b9da1187ff`.

![Postman showing 201 Created for the new quote](screenshots/01-create-quote-201-created.png)

**2. The quote was saved** in the `Quotes` table with the same ID.

![The new quote in the Quotes table](screenshots/02-quotes-table-new-quote.png)

**3. Both subscriptions processed the event.** `ProcessedMessages` has one `audit` row and one `notifications` row. Both have the same message ID, `quote-created:45db46d4-f960-4d0b-b3bb-48b9da1187ff`.

![Audit and notifications rows with the same message ID](screenshots/03-processed-messages-both-subscriptions.png)

**4. The audit record was created** in `QuoteAuditEntries`.

![The audit record for the quote](screenshots/04-quote-audit-entry.png)

**5. The notification record was created** in `QuoteNotifications`, with the text `New quote by test-admin`.

![The notification record for the quote](screenshots/05-quote-notification.png)

**Timing:** the saved timestamps show that both handlers processed the event about 1.6 seconds after the quote was created.

| Event | Time (UTC) |
|---|---|
| Quote created | 10:11:01.056 |
| `notifications` processed | 10:11:02.616 |
| `audit` processed | 10:11:02.618 |

**What this test does not prove:**

- **The Container App's Managed Identity works.** A local API cannot use that identity, so it signs in another way.
- **The deployed app works.** The new code has not been deployed.
- **Retries, dead-lettering and duplicates work with the real Azure Service Bus.** This test sent one valid message. Dead-lettering an invalid message is covered by the next test.

The screenshots show the API response and the database rows. They do not show the Service Bus setting itself.

### Poison message with the real Azure Service Bus

**Result: successful, 29 December 2026.** An invalid message was sent to the real `quote-events` topic. The consumers moved both copies to the dead-letter queues.

**1. An invalid message was sent** from Service Bus Explorer in the Azure portal. Its body was `{ invalid json message`, which is not valid JSON.

![Sending an invalid message to the quote-events topic](screenshots/06-send-poison-message.png)

**2. The `audit` copy went to the `audit` DLQ.**

![The poison message in the audit dead-letter queue](screenshots/07-audit-dead-letter-queue.png)

**3. The `notifications` copy went to the `notifications` DLQ.**

![The poison message in the notifications dead-letter queue](screenshots/08-notifications-dead-letter-queue.png)

| Detail | `audit` | `notifications` |
|---|---|---|
| Message ID | `poison-dlq-evidence-001` | `poison-dlq-evidence-001` |
| Dead-letter reason | `InvalidMessage` | `InvalidMessage` |
| Delivery count shown | 0 | 0 |
| Messages waiting in the subscription | 0 | 0 |

- **Why this shows our code worked:** `InvalidMessage` is the reason set by `QuoteEventConsumer`. If Service Bus had moved the message after 3 failed deliveries, the reason would be `MaxDeliveryCountExceeded`.
- **Why the delivery count is 0:** it counts only failed deliveries. The consumer rejected the message during its first delivery, so there were no retries.

**What this test does not prove:** the 3-delivery retry limit, or the deployed Container App. The new code was not deployed when this test was run.

### What the evidence proves

| Behaviour | Automated tests (no broker) | Local emulator | Local API + real Azure Service Bus | Deployed Container App |
|---|---|---|---|---|
| Quote creation publishes an event | Yes, with a fake publisher | Yes | **Yes** | Pending |
| Both subscriptions receive the event | – | Yes | **Yes** | Pending |
| Audit and notification rows are saved | Yes | Yes | **Yes** | Pending |
| Duplicates have one effect | Yes | – | Pending | Pending |
| Invalid message goes to the DLQ | Yes, with a fake broker | Yes | **Yes** | Pending |
| 3 failures move a message to the DLQ | – | Yes | Pending | Pending |
| Managed Identity can send and receive | – | – | Not possible locally | Pending |

The automated tests use fakes in place of Service Bus. The emulator tests ran before the switch to Managed Identity and used the emulator's own local sign-in. The tests with the real Azure Service Bus ran the API locally. **None of these results prove that the Azure deployment works.**

---

## 10. Deployment and Verification

> **Status: pending.** The new code has not been deployed. The [local tests with the real Azure Service Bus](#local-api-with-the-real-azure-service-bus) do not replace these steps. The Container App still runs the earlier image `quotes-api:9eaa13a`, without this feature, and `ServiceBus__FullyQualifiedNamespace` is not set.

Run the commands in PowerShell from the repository root. Replace values in `<angle brackets>`.

### Step 1: Commit the code and run the tests

The code is not committed yet. Commit it first so that the image can be traced to an exact version, then run the tests in [Section 9](#9-testing).

### Step 2: Confirm the database is ready

Run the read-only check in [Section 8](#8-azure-sql-changes).

### Step 3: Build and push the image

```powershell
$tag = git rev-parse --short HEAD
az acr login --name thinkschoolacr2026
dotnet publish Day3/Piece2/Piece2.csproj -c Release -t:PublishContainer -p:ContainerRegistry=thinkschoolacr2026.azurecr.io -p:ContainerImageTag=$tag
```

**Why?** The Container App runs images from this registry. The .NET SDK builds the image, so no Dockerfile is needed. `az acr login` needs Docker to be running.

### Step 4: Deploy the image and turn messaging on

The new setting is:

```text
ServiceBus__FullyQualifiedNamespace=thinkschool-quotes-bus.servicebus.windows.net
```

```powershell
az containerapp update --resource-group rg-thinkschool --name quotes-api --image "thinkschoolacr2026.azurecr.io/quotes-api:$tag" --revision-suffix "bus-$tag" --set-env-vars "ServiceBus__FullyQualifiedNamespace=thinkschool-quotes-bus.servicebus.windows.net"
```

The two underscores (`__`) mean a nested setting in .NET. The value is a host name, not a secret. Existing settings are kept.

This creates a new **revision**, which is a version of the app with its own image and settings.

### Step 5: Check the new revision

```powershell
az containerapp revision list --resource-group rg-thinkschool --name quotes-api --query "[].{name:name, active:properties.active, health:properties.healthState, traffic:properties.trafficWeight}" --output table

$fqdn = az containerapp revision show --resource-group rg-thinkschool --name quotes-api --revision "quotes-api--bus-$tag" --query properties.fqdn --output tsv
Invoke-RestMethod "https://$fqdn/health"
```

`/health` should return `Healthy`. It does not check Service Bus, so continue with the steps below.

### Step 6: Send traffic to the new revision

All traffic is currently fixed to the revision `quotes-api--entra-9eaa13a`, so a new revision receives **no requests** until you switch:

```powershell
az containerapp ingress traffic set --resource-group rg-thinkschool --name quotes-api --revision-weight "quotes-api--bus-$tag=100"
```

> **Traffic affects only HTTP requests.** The new revision's consumers start receiving messages as soon as it runs, even with 0% traffic. This is why the database must be ready first.

**To go back**, send traffic to the earlier revision:

```powershell
az containerapp ingress traffic set --resource-group rg-thinkschool --name quotes-api --revision-weight "quotes-api--entra-9eaa13a=100"
```

The earlier revision publishes no events. Any messages already waiting are still handled by the new revision while it is active.

### Step 7: Watch the logs

In a second terminal:

```powershell
$tag = git rev-parse --short HEAD
az containerapp logs show --resource-group rg-thinkschool --name quotes-api --revision "quotes-api--bus-$tag" --type console --format text --tail 100 --follow
```

At startup, look for `Quote event consumer started`. This shows that the consumer started, **not** that it connected.

This command shows one replica. If several are running, choose one with `--replica`; list them with `az containerapp replica list`.

### Step 8: Create one quote

This needs an access token with the `quotes.write` permission. Never save the token in a file or commit it.

```powershell
$appFqdn = az containerapp show --resource-group rg-thinkschool --name quotes-api --query properties.configuration.ingress.fqdn --output tsv
$body = @{ author = "Service Bus Test"; text = "Checking the Day 19 deployment." } | ConvertTo-Json

Invoke-RestMethod "https://$appFqdn/api/quotes" -Method Post -ContentType "application/json" -Headers @{ Authorization = "Bearer $accessToken" } -Body $body
```

Set `$accessToken` in the same window first. This creates a real quote in Azure SQL.

### Step 9: Confirm that it was processed

**In the logs**, expect one line per subscription. This is the expected format, not captured output:

```text
Completed message quote-created:<quote-id> from audit (duplicate: False)
Completed message quote-created:<quote-id> from notifications (duplicate: False)
```

| If you see | Likely cause |
|---|---|
| `Service Bus processor error` with `Unauthorized` | A role is missing or has not taken effect yet |
| `Background task failed` | Publishing failed; read the exception that follows |
| `was not completed on delivery` | The handler failed, for example because of a database problem |
| `Dead-lettered message` | The message content was invalid |
| Nothing about messages | The request reached another revision, or the setting is missing |

**In Azure SQL**, expect 2, 1 and 1:

```sql
DECLARE @QuoteId uniqueidentifier = '<quote-id>';

SELECT
    (SELECT COUNT(*) FROM [ProcessedMessages]
     WHERE [MessageId] = CONCAT('quote-created:', LOWER(CONVERT(char(36), @QuoteId)))) AS [Processed],
    (SELECT COUNT(*) FROM [QuoteAuditEntries]  WHERE [QuoteId] = @QuoteId) AS [Audit],
    (SELECT COUNT(*) FROM [QuoteNotifications] WHERE [QuoteId] = @QuoteId) AS [Notifications];
```

**In Service Bus**, both counts should be 0 for each subscription:

```powershell
az servicebus topic subscription list --resource-group rg-thinkschool --namespace-name thinkschool-quotes-bus --topic-name quote-events --query "[].{name:name, waiting:countDetails.activeMessageCount, deadLettered:countDetails.deadLetterMessageCount}" --output table
```

The deployment is verified only when all three checks succeed.

---

## 11. Completed and Pending Work

### Completed

- [x] Publisher, consumers, idempotent handlers and dead-letter handling written
- [x] Local automated tests passed
- [x] Retries and poison messages demonstrated with the local emulator
- [x] Emulator containers, files and tests removed
- [x] Azure namespace, topic and subscriptions created
- [x] Managed identity and both roles assigned
- [x] Code switched to `DefaultAzureCredential`, with no connection string
- [x] Azure SQL migration applied manually and verified (29 December 2026)
- [x] One quote event sent and processed by both subscriptions, using a local API and the real Azure Service Bus
- [x] One invalid (poison) message moved to both DLQs in the real Azure Service Bus

### Pending

- [ ] Commit the code
- [ ] Build and push the new image
- [ ] Set `ServiceBus__FullyQualifiedNamespace` and deploy the new revision
- [ ] Switch traffic to the new revision
- [ ] Verify the Container App's Managed Identity sign-in to Service Bus
- [ ] Verify one quote end to end with the deployed app: logs, Azure SQL and subscriptions
- [ ] Test that 3 failed deliveries move a message to the DLQ with the real Azure Service Bus
- [ ] Test a duplicate message with the real Azure Service Bus

---

## 12. Known Limitations

- **An event can be lost.** The quote and its event are not saved together, and the background queue is in memory. If the API stops before publishing, or publishing fails, the quote exists but its event is never sent. A *transactional outbox*, which saves the event in the database with the quote, would solve this.
- **Retries have no delay.** A short database outage could use all 3 deliveries and send a valid message to the DLQ.
- **Nobody is alerted about the DLQ.** Messages there must be found and handled manually.
- **A long Service Bus outage can slow quote creation.** The background queue holds 100 tasks. When it is full, new requests wait.
- **`ProcessedMessages` is never cleaned up**, so it keeps growing.

For more technical detail, see Section 17 of the [`Day3/Piece2` README](../../../Day3/Piece2/README.md#17-service-bus-messaging).
