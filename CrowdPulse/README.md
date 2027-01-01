# CrowdPulse

An event discovery, ticketing and crowd management platform. It is designed to prevent overselling, release unpaid reservations, and stop a ticket from being used twice.

This is an **architecture scaffold**, not a finished product. The design is in [docs/architecture.md](docs/architecture.md).

## Architecture

A modular monolith: six modules in one ASP.NET Core application. Modules use each other only through `Contracts` projects, and dependencies inside a module point inwards.

**Stack:** C#, .NET 11, ASP.NET Core, Entity Framework Core, SQLite, xUnit.

## Solution structure

```text
CrowdPulse/
├── src/
│   ├── CrowdPulse.Api/                  The single host
│   ├── BuildingBlocks/                  Base types for aggregates and events
│   └── Modules/
│       ├── Bookings/                    Contracts, Domain, Application, Infrastructure
│       ├── Ticketing/                   Contracts, Domain, Application, Infrastructure
│       ├── Events/                      Contracts + one module project
│       ├── Payments/                    Contracts + one module project
│       ├── CheckIn/                     Contracts + one module project
│       └── Notifications/               One module project
├── tests/
│   ├── CrowdPulse.UnitTests/            Booking and ticket rules
│   ├── CrowdPulse.IntegrationTests/     Real host and SQLite, including parallel bookings
│   └── CrowdPulse.ArchitectureTests/    Module and layer boundaries
└── docs/architecture.md
```

Bookings and Ticketing hold the complex rules, so the compiler enforces their layers through separate projects. Events, Payments and CheckIn are simpler: each is one project with layers as folders, checked by tests. Notifications has no business rules and publishes nothing, so it needs neither layers nor contracts.

## Build, test and run

Requires the .NET 11 SDK. From this folder:

```powershell
dotnet build
dotnet test
dotnet run --project src/CrowdPulse.Api   # http://localhost:5180/health
```

## Status

| Area | Implemented | Planned |
|---|---|---|
| Bookings | Aggregate, place-booking handler, payment-succeeded handler, persistence | Payment-failed and event-cancelled handlers, expiry job |
| Ticketing | Atomic reserve and release, persistence | Creating ticket types, stopping sales, releasing unused holds |
| Events | `Event` entity, contracts | Use cases, persistence |
| Payments | Provider interface, contracts | Payment entity, simulated provider, refunds |
| CheckIn | `AdmissionTicket` rules, contracts | Issuing tickets, QR images, persistence, attendance |
| Notifications | Booking-closed message, written to the log | Other messages, email |
| Host | References every module, registers Bookings, Ticketing and Notifications, `/health` | Business endpoints, database migrations, authentication |
| Event delivery | Event contracts and handler interface | Outbox and background dispatcher |

Integration events are **not delivered at runtime yet**. The integration tests call the handlers directly.

## Planned phases

1. Migrations, outbox and dispatcher.
2. Booking endpoints, simulated payments and the expiry job (flows A and B).
3. Event management and cancellation with refunds (flow C).
4. Ticket issue, check-in and attendance (flow D).
5. Authentication and a production database.
