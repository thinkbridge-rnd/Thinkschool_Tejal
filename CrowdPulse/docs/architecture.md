# CrowdPulse: Architecture on One Page

## 1. Product and problem

CrowdPulse is an event discovery, ticketing and crowd management platform. Organizers with limited capacity lose money and trust when simultaneous buyers oversell an event, unpaid reservations block real buyers, or one ticket is used twice at the door. This design covers the slice from **booking to payment to check-in**. The [README](../README.md) lists what is built so far.

## 2. Architecture style

A **modular monolith**: one ASP.NET Core application and one database, divided into modules with enforced boundaries. Inside each module, dependencies point inwards (Clean Architecture). One team and one product do not justify the network failures, distributed transactions and deployment cost of microservices. The boundaries keep later extraction possible.

## 3. Bounded contexts

| Context | Owns |
|---|---|
| **Events** | Event details, venue, total capacity, publishing, rescheduling, cancelling |
| **Ticketing** | Ticket types, prices, availability, ticket holds |
| **Bookings** (core) | Booking lifecycle and reservation expiry |
| **Payments** | Payment and refund status, payment provider port |
| **CheckIn** | QR tickets, entry, attendance |
| **Notifications** | Customer messages |

```mermaid
flowchart LR
    Bookings == "reserve (synchronous)" ==> Ticketing
    Events -. "EventPublished, EventCancelled" .-> Ticketing
    Events -. EventCancelled .-> Bookings
    Bookings -. "BookingPlaced, RefundRequested" .-> Payments
    Payments -. "PaymentSucceeded, PaymentFailed" .-> Bookings
    Bookings -. BookingClosed .-> Ticketing
    Bookings -. "BookingConfirmed, BookingClosed" .-> CheckIn
    CheckIn -. TicketsIssued .-> Notifications
    Bookings -. BookingClosed .-> Notifications
```

Dotted arrows are asynchronous integration events.

## 4. Core aggregate: Booking

`Booking` is the aggregate root because status, expiry and payment must change together. It contains `BookingLine` entities and the value objects `Money` and `Customer`. Ticket capacity is deliberately outside it: capacity is shared by many bookings.

```mermaid
stateDiagram-v2
    [*] --> PendingPayment
    PendingPayment --> Confirmed: paid before expiry
    PendingPayment --> Expired: 10 minutes pass
    PendingPayment --> PaymentFailed
    PendingPayment --> Cancelled
    Confirmed --> Cancelled: refund requested
```

## 5. Invariants

1. Only a successful payment made before expiry can confirm a booking.
2. A booking is confirmed once. Repeating the same payment message changes nothing.
3. Expired, PaymentFailed and Cancelled are final.
4. A late or second payment never confirms a booking; it is refunded.
5. A booking has at least one ticket and uses one currency.

Entry is protected by CheckIn: it issues tickets only for confirmed bookings and voids them when the booking closes.

**Overselling** is prevented in Ticketing, by the database. One SQL statement checks and takes capacity:

```sql
UPDATE ticketing_TicketTypes SET Reserved = Reserved + @qty
WHERE Id = @id AND Capacity - Reserved >= @qty   -- 0 rows updated = sold out
```

A check constraint backs this up, and all lines of a booking share one transaction.

## 6. Domain and integration events

- **Domain events** stay inside a module. `Booking` raises Placed, Confirmed, Expired, PaymentFailed, Cancelled and RefundRequired.
- **Integration events** are the public contract in a module's `Contracts` project. Expired, failed and cancelled bookings all become one `BookingClosed` event with a reason, so other modules do not depend on the booking's internal states.

## 7. Flows

| Flow | Synchronous (caller waits) | Asynchronous (events) |
|---|---|---|
| **A. Book and pay** | Reserve tickets, save booking | `BookingPlaced` → start payment → `PaymentSucceeded` → confirm → `BookingConfirmed` → issue QR tickets → `TicketsIssued` → notify |
| **B. Failure or expiry** | None | `PaymentFailed` or expiry job → `BookingClosed` → release tickets, notify |
| **C. Event cancelled** | Mark event cancelled | `EventCancelled` → stop sales, cancel each booking → `BookingClosed` and `RefundRequested` → void tickets, refund, notify |
| **D. Check-in** | Validate QR, reject duplicates, record entry, update attendance | None |

In flow C, the booking search runs again after the 10-minute reservation window, to catch bookings that were being placed during the cancellation.

## 8. Module rules

- A module may reference another module only through its `Contracts` project.
- Reserving tickets is the only synchronous call between modules, because the customer needs an immediate answer.
- No module reads or writes another module's tables.
- Architecture tests fail when a project reference or layer rule is broken.

## 9. Persistence and transactions

Each module has its own `DbContext` and table prefix in one SQLite database. A transaction never spans modules. Planned **outbox**: integration events are saved in the same transaction as the change that caused them, then delivered by a background worker. Delivery is at-least-once, so consumers must be idempotent.

## 10. Decisions and trade-offs

| Decision | Cost accepted |
|---|---|
| Events between modules | Other modules lag briefly; a just-cancelled ticket could still scan |
| Reserve first, then save the booking | A crash in between leaves an unused hold; a planned job releases it |
| Full layer projects only for Bookings and Ticketing | Simpler modules rely on tests, not the compiler, for layering |
| SQLite for local development | One writer at a time; a busy production system needs a server database |
