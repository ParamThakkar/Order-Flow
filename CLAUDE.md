# OrderFlow — Phase 1: Ordering Service

## Project Overview

OrderFlow is a distributed, event-driven order management platform built with .NET 10. Phase 1 focuses on building the **Ordering Service** end-to-end with clean architecture, DDD, CQRS, and the transactional outbox pattern.

The full project vision is documented in `aws-side-project-guide.md`.

---

## Solution Structure

```
src/
├── OrderFlow.SharedKernel/                 # Shared base classes (no business logic)
│   ├── AggregateRoot<TId>.cs
│   ├── Entity<TId>.cs
│   ├── ValueObject.cs
│   ├── StronglyTypedId<T>.cs
│   ├── IDomainEvent.cs
│   ├── Result<T>.cs                        # Railway-oriented error handling
│   └── IUnitOfWork.cs
│
├── OrderFlow.Ordering.Domain/              # Zero external dependencies, pure C#
│   ├── Aggregates/Order.cs                 # Aggregate root with all behavior
│   ├── Entities/OrderLine.cs
│   ├── ValueObjects/
│   │   ├── Money.cs
│   │   ├── Address.cs
│   │   └── OrderStatus.cs
│   ├── Events/                             # Domain events as immutable records
│   │   ├── OrderConfirmedEvent.cs
│   │   ├── OrderCancelledEvent.cs
│   │   └── OrderShippedEvent.cs
│   ├── Errors/OrderErrors.cs               # Typed domain error catalog
│   └── Repositories/IOrderRepository.cs    # Interface only
│
├── OrderFlow.Ordering.Application/         # Use cases — depends on Domain only
│   ├── Commands/
│   │   ├── PlaceOrder/
│   │   ├── ConfirmOrder/
│   │   └── CancelOrder/
│   ├── Queries/
│   │   ├── GetOrderById/
│   │   ├── GetOrdersByCustomer/
│   │   └── GetOrderDashboard/
│   ├── EventHandlers/
│   └── Abstractions/
│       ├── IEventBus.cs
│       └── ICacheService.cs
│
├── OrderFlow.Ordering.Infrastructure/      # Implements all interfaces
│   ├── Persistence/
│   │   ├── OrderDbContext.cs
│   │   ├── Configurations/OrderConfiguration.cs
│   │   ├── Repositories/OrderRepository.cs
│   │   ├── Outbox/
│   │   │   ├── OutboxMessage.cs
│   │   │   ├── OutboxProcessor.cs
│   │   │   └── IdempotencyCheck.cs
│   │   └── Migrations/
│   ├── Messaging/SnsEventBus.cs
│   └── DependencyInjection.cs
│
└── OrderFlow.Ordering.API/                 # Thin HTTP layer
    ├── Endpoints/
    │   ├── OrderEndpoints.cs               # Minimal API route groups
    │   └── HealthEndpoints.cs
    ├── Middleware/
    │   ├── ExceptionHandlingMiddleware.cs
    │   ├── CorrelationIdMiddleware.cs
    │   └── RequestLoggingMiddleware.cs
    └── Program.cs

tests/
├── OrderFlow.Ordering.UnitTests/           # Fast, no I/O
│   ├── Domain/
│   │   ├── OrderTests.cs
│   │   └── MoneyTests.cs
│   └── Application/
│       └── PlaceOrderHandlerTests.cs
├── OrderFlow.Ordering.IntegrationTests/    # Real DB via Testcontainers
│   ├── Fixtures/IntegrationTestFactory.cs
│   ├── Persistence/OrderRepositoryTests.cs
│   └── Api/OrderEndpointTests.cs
└── OrderFlow.Ordering.ArchTests/
    └── LayerDependencyTests.cs             # NetArchTest enforcement
```

---

## Architecture Rules

### Layer Dependencies (strictly enforced via NetArchTest)

- **Domain** has ZERO references to Application, Infrastructure, or API. Pure C# only.
- **Application** depends on Domain only. Never references Infrastructure.
- **Infrastructure** implements interfaces defined in Domain and Application.
- **API** is a thin composition root. No business logic lives here.

### Domain-Driven Design Principles

- **Make invalid states unrepresentable.** No public setters on aggregates. All state changes go through behavior methods that enforce invariants.
- **Strongly typed IDs** everywhere — `OrderId`, `CustomerId`, `ProductId` wrapping `Guid`. No primitive obsession.
- **Value objects** (`Money`, `Address`) with proper equality, immutability, and validation in constructors.
- **Domain events** are immutable records, collected on the aggregate, dispatched after persistence.
- **Typed error catalog** — `OrderErrors` with static members returning `Result<T>` failures. No throwing exceptions for business rule violations.

### Order Aggregate State Machine

```
Draft → Confirmed → Reserving → Reserved → Fulfilled → Shipped → Delivered
  ↓        ↓           ↓
Cancelled Cancelled  Cancelled (triggers inventory restock)
```

Every transition is guarded by a behavior method on the `Order` aggregate root. Each method validates preconditions and raises a domain event on success.

---

## CQRS Pattern

- **Write side (commands)**: MediatR command handlers → load aggregate → call domain method → save via EF Core → outbox message in same transaction.
- **Read side (queries)**: MediatR query handlers → Dapper with raw SQL → return lightweight DTOs. Bypasses EF change tracking entirely.
- Commands and queries use `FluentValidation` via a MediatR pipeline behavior.

---

## Transactional Outbox Pattern

All domain event publishing goes through the outbox to guarantee at-least-once delivery:

1. Within a single DB transaction: save the aggregate AND insert an `OutboxMessage` row.
2. `OutboxProcessor` (background service) polls the outbox table periodically.
3. For each unpublished message: publish to SNS → mark as published.
4. Consumers use an idempotency table to handle duplicate deliveries.

Never publish events directly from command handlers. Always go through the outbox.

---

## API Conventions

- **.NET Minimal APIs** with endpoint route groups.
- All responses use RFC 7807 **Problem Details** for errors.
- **Correlation ID** propagated via `X-Correlation-Id` header (generated if absent).
- Health checks: `/health/live` (liveness) and `/health/ready` (readiness — checks DB connectivity).
- OpenAPI/Swagger documentation on all endpoints.

---

## Testing Strategy

### Unit Tests
- Every valid and invalid state transition on the Order aggregate.
- Value object equality, arithmetic (e.g., `Money` cross-currency addition should fail).
- Command handlers with mocked repositories.

### Integration Tests (Testcontainers)
- Spin up SQL Server in Docker via Testcontainers.
- Test full request → DB → outbox flow.
- API endpoint tests via `WebApplicationFactory`.

### Architecture Tests (NetArchTest)
- Domain must not reference Infrastructure or Application.
- Application must not reference Infrastructure.
- All command handlers must live in the Commands namespace.

---

## Tech Stack

| Concern | Technology |
|---|---|
| Runtime | .NET 10 |
| Domain persistence (write) | EF Core with SQL Server |
| Read queries | Dapper |
| CQRS/Mediator | MediatR |
| Validation | FluentValidation |
| Testing | xUnit, FluentAssertions, NSubstitute, Testcontainers, NetArchTest |
| API style | Minimal APIs |
| Messaging (future) | SNS/SQS via outbox |
| Logging | Serilog (structured JSON) |

---

## Code Style & Conventions

- Use `record` types for domain events, value objects, commands, and queries where appropriate.
- Use `sealed` on classes that are not designed for inheritance.
- Prefer `Result<T>` over exceptions for domain/application-level failures.
- Namespace structure mirrors folder structure exactly.
- One class per file. File name matches class name.
- Tests follow `MethodName_Scenario_ExpectedResult` naming.

---

## Phase 1 Deliverables Checklist

- [ ] SharedKernel: `AggregateRoot<TId>`, `Entity<TId>`, `ValueObject`, `StronglyTypedId<T>`, `IDomainEvent`, `Result<T>`
- [ ] Domain layer: Order aggregate with full state machine, OrderLine, Money, Address, OrderStatus, domain events, error catalog
- [ ] Application layer: PlaceOrder, ConfirmOrder, CancelOrder commands + GetOrderById, GetOrdersByCustomer, GetOrderDashboard queries
- [ ] Infrastructure: EF Core persistence, OrderDbContext, fluent configurations, OrderRepository, transactional outbox
- [ ] API: Minimal API endpoints, exception handling middleware, correlation ID middleware, health checks
- [ ] Unit tests: 80%+ coverage on domain layer
- [ ] Integration tests: Testcontainers with SQL Server
- [ ] Architecture tests: Layer boundary enforcement
