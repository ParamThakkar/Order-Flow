# OrderFlow — AI-Powered Order Management Platform
## Complete Learning Guide (AWS Edition)

---

## What You're Building

**"OrderFlow"** — a distributed, event-driven order management platform with an AI-powered assistant. Operations staff can manage orders, detect anomalies, and ask natural language questions about their business data.

The project is designed to exercise: distributed architecture, event-driven design, AI/RAG integration, AWS cloud deployment, observability, security, infrastructure as code, domain modeling, and working effectively with coding agents — all in .NET 8+.

---

## Architecture at a Glance

```
                        ┌──────────────────────┐
                        │   AWS API Gateway     │
                        │   (HTTP API / REST)   │
                        └──────────┬───────────┘
                                   │
              ┌────────────────────┼────────────────────┐
              │                    │                     │
    ┌─────────▼──────┐  ┌────────▼────────┐  ┌────────▼────────┐
    │  Catalog API   │  │  Ordering API   │  │  AI Assistant   │
    │  (.NET 8)      │  │  (.NET 8 CQRS)  │  │  (.NET 8 + SK)  │
    │  ECS Fargate   │  │  ECS Fargate    │  │  ECS Fargate    │
    └───────┬────────┘  └───────┬─────────┘  └────────┬────────┘
            │                   │                      │
            │           ┌──────▼───────┐               │
            │           │ Fulfillment  │               │
            │           │ API (.NET 8) │               │
            │           │ ECS Fargate  │               │
            │           └──────┬───────┘               │
            │                  │                       │
    ┌───────▼──────────────────▼───────────────────────▼──────┐
    │                    Amazon SNS + SQS                      │
    │         (Event Bus — fan-out pub/sub pattern)            │
    └─────────────────────────────────────────────────────────┘
            │                  │                       │
    ┌───────▼──────┐  ┌──────▼───────┐  ┌────────────▼───────┐
    │ RDS Postgres │  │ RDS SQL Srv  │  │ OpenSearch Service  │
    │ (Catalog)    │  │ (Ordering)   │  │ (Vector Store/RAG)  │
    └──────────────┘  └──────────────┘  └────────────────────┘
            │                  │                       │
    ┌───────▼──────┐  ┌──────▼───────┐  ┌────────────▼───────┐
    │ ElastiCache  │  │ DynamoDB     │  │ Amazon Bedrock     │
    │ Redis        │  │ (Fulfillment)│  │ (LLM - Claude)     │
    └──────────────┘  └──────────────┘  └────────────────────┘

    ┌─────────────────────────────────────────────────────────┐
    │                   Observability                          │
    │  AWS X-Ray ─ CloudWatch ─ OpenTelemetry ─ Grafana Cloud │
    └─────────────────────────────────────────────────────────┘

    ┌─────────────────────────────────────────────────────────┐
    │                   CI/CD                                  │
    │  GitHub Actions → ECR → CodeDeploy → ECS Fargate        │
    └─────────────────────────────────────────────────────────┘

    ┌─────────────────────────────────────────────────────────┐
    │                   IaC                                    │
    │  Terraform (modules per service + shared infra)          │
    └─────────────────────────────────────────────────────────┘
```

---

## Phase 0: Foundation — Domain Modeling & System Design (Week 1–2)

### Why This Phase Matters
This is where you practice the skills agents genuinely cannot replace: understanding a business domain, making architectural tradeoff decisions, and documenting why.

---

### Step 0.1 — Define Bounded Contexts (Domain-Driven Design)

Break the system into four bounded contexts. Each becomes its own deployable service with its own data store.

| Bounded Context | Responsibility | Key Aggregates | Data Store |
|---|---|---|---|
| **Catalog** | Product info, pricing, inventory levels | Product, Category | RDS PostgreSQL |
| **Ordering** | Order lifecycle, validation, state machine | Order, OrderLine | RDS SQL Server |
| **Fulfillment** | Picking, packing, shipping, tracking | Shipment, FulfillmentTask | DynamoDB |
| **AI Assistant** | NL queries, anomaly detection, insights | Conversation, Insight | OpenSearch Serverless |

### Step 0.2 — Ubiquitous Language Glossary

Create a markdown file defining every domain term precisely. This prevents ambiguity when writing code, prompting agents, and talking to stakeholders.

Examples:
- **Order**: A confirmed customer request to purchase one or more products. Has a lifecycle from Draft through Delivered or Cancelled.
- **Fulfillment Task**: A unit of work assigned to warehouse operations for picking and packing a shipment.
- **Anomaly**: A statistically unusual pattern (e.g., cancellation rate 3x the 7-day moving average) detected by the AI module and surfaced to operations staff.
- **Reservation**: A temporary hold on inventory quantity, created when an order is confirmed, released if the order is cancelled.

### Step 0.3 — High-Level Design (HLD)

Create C4 model diagrams at three levels:

**Level 1 — System Context**: OrderFlow platform, external actors (customers, warehouse staff, operations managers), external systems (payment provider, shipping carrier API).

**Level 2 — Container Diagram**: The architecture diagram shown above. Document:
- Why SNS+SQS over direct service calls (decoupling, retry, fan-out)
- Why polyglot persistence (each service owns its data in the store that fits best)
- Why ECS Fargate over EKS (simpler for this scale, lower operational overhead)
- Why API Gateway over a self-hosted reverse proxy

**Level 3 — Component Diagram**: Zoom into the Ordering service showing internal layers (API → Application → Domain → Infrastructure).

### Step 0.4 — Low-Level Design (LLD) for the Ordering Service

Design the Order aggregate root in detail:

```
Order (Aggregate Root)
├── OrderId : StronglyTypedId (wraps Guid)
├── CustomerId : StronglyTypedId
├── Status : OrderStatus
│   State Machine:
│   Draft → Confirmed → Reserving → Fulfilled → Shipped → Delivered
│     ↓        ↓           ↓
│   Cancelled Cancelled  Cancelled (triggers inventory restock)
├── OrderLines : List<OrderLine>
│   ├── ProductId : StronglyTypedId
│   ├── Quantity : PositiveInt (value object, must be > 0)
│   ├── UnitPrice : Money (value object: amount + currency)
│   └── LineTotal : Money (computed)
├── ShippingAddress : Address (value object)
├── TotalAmount : Money (computed from lines)
├── PlacedAt : DateTimeOffset
├── DomainEvents : List<IDomainEvent> (collected, dispatched after save)
│
└── Behavior Methods (enforce all invariants):
    ├── AddLine(productId, qty, price)
    │   → Validates: order is in Draft status, qty > 0, no duplicate product
    │   → Raises: OrderLineAddedEvent
    ├── RemoveLine(productId)
    │   → Validates: order is in Draft, line exists
    │   → Raises: OrderLineRemovedEvent
    ├── Confirm()
    │   → Validates: at least one line, valid address
    │   → Raises: OrderConfirmedEvent (triggers inventory reservation)
    ├── MarkReserved()
    │   → Validates: status is Reserving
    │   → Raises: OrderReservedEvent
    ├── MarkFulfilled()
    │   → Validates: status is Reserved
    │   → Raises: OrderFulfilledEvent
    ├── MarkShipped(trackingNumber)
    │   → Validates: status is Fulfilled
    │   → Raises: OrderShippedEvent
    ├── MarkDelivered()
    │   → Validates: status is Shipped
    │   → Raises: OrderDeliveredEvent
    └── Cancel(reason)
        → Validates: not already Shipped/Delivered
        → Raises: OrderCancelledEvent (triggers compensation if needed)
```

### Step 0.5 — Architecture Decision Records (ADRs)

Write at least 4 ADRs using this format:

```markdown
## ADR-001: SNS+SQS for Inter-Service Communication
**Status:** Accepted  
**Date:** YYYY-MM-DD

**Context:**  
Services need to communicate when domain events occur (order placed, inventory 
reserved, etc.). Options: synchronous HTTP, shared database, SNS+SQS, 
Amazon EventBridge, MSK (Kafka).

**Decision:**  
Use SNS for publishing events (fan-out) with SQS queues per consumer. Each 
service publishes to its own SNS topic. Consuming services subscribe with 
dedicated SQS queues.

**Consequences:**  
+ Loose coupling — publishers don't know about consumers
+ Built-in retry with DLQ for failed messages  
+ Per-consumer backpressure via SQS queue depth
+ No infrastructure to manage (fully serverless)
- Eventual consistency (not suitable for sync workflows)
- Message ordering not guaranteed (use FIFO queues where order matters)
- Max message size 256KB (use S3 for large payloads via Extended Client Library)
```

Write ADRs for:
- **ADR-001**: SNS+SQS for inter-service messaging (vs EventBridge, vs Kafka)
- **ADR-002**: Polyglot persistence — why different databases per service
- **ADR-003**: CQRS in the Ordering service — separate read/write models
- **ADR-004**: ECS Fargate vs EKS vs Lambda for service hosting
- **ADR-005**: Terraform vs CDK vs CloudFormation for IaC

### Phase 0 Deliverables
- [ ] Bounded context map diagram
- [ ] Ubiquitous language glossary (markdown)
- [ ] C4 diagrams (Context, Container, Component)
- [ ] LLD for Order aggregate with state machine
- [ ] 4–5 ADRs with genuine tradeoff analysis
- [ ] Data flow diagram showing event choreography

---

## Phase 1: Core Service — Build the Ordering Service (Week 3–4)

### Goal
Build the first service end-to-end with clean architecture, DDD, CQRS, and the transactional outbox pattern.

---

### Step 1.1 — Solution Structure

```
src/
├── OrderFlow.SharedKernel/                 # Shared base classes
│   ├── AggregateRoot<TId>.cs
│   ├── Entity<TId>.cs
│   ├── ValueObject.cs
│   ├── StronglyTypedId<T>.cs
│   ├── IDomainEvent.cs
│   ├── Result<T>.cs                        # Railway-oriented error handling
│   └── IUnitOfWork.cs
│
├── OrderFlow.Ordering.Domain/              # Zero dependencies, pure C#
│   ├── Aggregates/
│   │   └── Order.cs                        # Aggregate root with behavior
│   ├── Entities/
│   │   └── OrderLine.cs
│   ├── ValueObjects/
│   │   ├── Money.cs
│   │   ├── Address.cs
│   │   └── OrderStatus.cs
│   ├── Events/
│   │   ├── OrderConfirmedEvent.cs
│   │   ├── OrderCancelledEvent.cs
│   │   └── OrderShippedEvent.cs
│   ├── Errors/
│   │   └── OrderErrors.cs                  # Typed domain errors
│   └── Repositories/
│       └── IOrderRepository.cs             # Interface only
│
├── OrderFlow.Ordering.Application/         # Use cases, depends on Domain only
│   ├── Commands/
│   │   ├── PlaceOrder/
│   │   │   ├── PlaceOrderCommand.cs
│   │   │   ├── PlaceOrderHandler.cs
│   │   │   └── PlaceOrderValidator.cs      # FluentValidation
│   │   ├── CancelOrder/
│   │   └── ConfirmOrder/
│   ├── Queries/
│   │   ├── GetOrderById/
│   │   ├── GetOrdersByCustomer/
│   │   └── GetOrderDashboard/
│   ├── EventHandlers/
│   │   └── OrderConfirmedPublishHandler.cs  # Publishes to outbox
│   └── Abstractions/
│       ├── IEventBus.cs
│       └── ICacheService.cs
│
├── OrderFlow.Ordering.Infrastructure/      # Implements interfaces
│   ├── Persistence/
│   │   ├── OrderDbContext.cs
│   │   ├── Configurations/
│   │   │   └── OrderConfiguration.cs       # EF Core fluent config
│   │   ├── Repositories/
│   │   │   └── OrderRepository.cs
│   │   ├── Outbox/
│   │   │   ├── OutboxMessage.cs
│   │   │   ├── OutboxProcessor.cs          # Background service
│   │   │   └── IdempotencyCheck.cs
│   │   └── Migrations/
│   ├── Messaging/
│   │   └── SnsEventBus.cs                  # Publishes to SNS
│   └── DependencyInjection.cs
│
├── OrderFlow.Ordering.API/                 # Thin HTTP layer
│   ├── Endpoints/
│   │   ├── OrderEndpoints.cs               # Minimal API route groups
│   │   └── HealthEndpoints.cs
│   ├── Middleware/
│   │   ├── ExceptionHandlingMiddleware.cs
│   │   ├── CorrelationIdMiddleware.cs
│   │   └── RequestLoggingMiddleware.cs
│   └── Program.cs
│
tests/
├── OrderFlow.Ordering.UnitTests/           # Fast, no I/O
│   ├── Domain/
│   │   ├── OrderTests.cs                   # State transitions, invariants
│   │   └── MoneyTests.cs                   # Value object equality, math
│   └── Application/
│       └── PlaceOrderHandlerTests.cs
├── OrderFlow.Ordering.IntegrationTests/    # Real DB + message bus
│   ├── Fixtures/
│   │   └── IntegrationTestFactory.cs       # Testcontainers setup
│   ├── Persistence/
│   │   └── OrderRepositoryTests.cs
│   └── Api/
│       └── OrderEndpointTests.cs           # Full HTTP tests
└── OrderFlow.Ordering.ArchTests/
    └── LayerDependencyTests.cs             # NetArchTest: Domain has no infra refs
```

### Step 1.2 — Domain Layer Implementation

Key principles to follow:

**Make invalid states unrepresentable.** The `Order` class should reject bad transitions at compile time or runtime before they happen. Never expose setters.

```csharp
// Example: Order.Confirm() enforces invariants
public Result Confirm()
{
    if (Status != OrderStatus.Draft)
        return Result.Failure(OrderErrors.CannotConfirmNonDraft);
    if (!OrderLines.Any())
        return Result.Failure(OrderErrors.CannotConfirmEmptyOrder);
    if (ShippingAddress is null)
        return Result.Failure(OrderErrors.MissingShippingAddress);
        
    Status = OrderStatus.Confirmed;
    RaiseDomainEvent(new OrderConfirmedEvent(Id, CustomerId, TotalAmount));
    return Result.Success();
}
```

Build these:
- `Order` aggregate root with all behavior methods from the LLD
- Value objects (`Money`, `Address`) with proper equality and immutability
- Strongly typed IDs (avoid primitive obsession — `OrderId` not `Guid`)
- Domain events as immutable records
- Typed error catalog (`OrderErrors` with static members)

### Step 1.3 — Application Layer (CQRS with MediatR)

**Write side (commands):**
- `PlaceOrderCommand` → creates order, saves, publishes `OrderPlaced` via outbox
- `ConfirmOrderCommand` → validates, transitions state, publishes `OrderConfirmed`
- `CancelOrderCommand` → guards state, publishes `OrderCancelled`

Each command handler: validate → load aggregate → call domain method → save → return Result<T>.

**Read side (queries):**
- `GetOrderByIdQuery` → read model via Dapper (bypasses EF change tracking)
- `GetOrdersByCustomerQuery` → paginated, filterable, Dapper
- `GetOrderDashboardQuery` → aggregated stats (orders/day, revenue, cancellation rate)

The key learning: writes go through the domain model (EF Core), reads go through lightweight DTOs (Dapper or raw SQL). Different paths, different optimizations.

### Step 1.4 — Transactional Outbox Pattern

This is critical for reliable event publishing. Without it, you risk saving an order but failing to publish the event (or vice versa).

How it works:
1. Within the same DB transaction: save the aggregate AND insert an `OutboxMessage` row
2. A background service (`OutboxProcessor`) polls the outbox table every few seconds
3. For each unpublished message: publish to SNS → mark as published
4. If publishing fails, the message stays and retries on next poll
5. Consumers use an idempotency table to handle duplicate deliveries

```csharp
// In the command handler — single transaction
await using var transaction = await _dbContext.Database.BeginTransactionAsync();
_dbContext.Orders.Add(order);
_dbContext.OutboxMessages.Add(new OutboxMessage
{
    Id = Guid.NewGuid(),
    Type = nameof(OrderConfirmedEvent),
    Payload = JsonSerializer.Serialize(domainEvent),
    OccurredAt = DateTime.UtcNow,
    Published = false
});
await _dbContext.SaveChangesAsync();
await transaction.CommitAsync();
```

### Step 1.5 — API Layer

Use .NET Minimal APIs:
- Endpoint route groups for clean organization
- FluentValidation for request validation (via MediatR pipeline behavior)
- Global exception handling middleware returning RFC 7807 Problem Details
- Correlation ID middleware (generates or propagates `X-Correlation-Id` header)
- Health checks: `/health/live` (liveness) and `/health/ready` (readiness — checks DB + SNS connectivity)
- OpenAPI/Swagger docs

### Step 1.6 — Testing Strategy

**Unit tests (domain + application):**
- Order state machine: every valid transition, every invalid transition
- Value object equality, arithmetic (`Money` addition across currencies should throw)
- Command handlers with mocked repositories

**Integration tests (Testcontainers):**
- Spin up SQL Server + LocalStack (for SNS/SQS) in Docker
- Test full request → DB → outbox → publish flow
- Test API endpoints end-to-end via `WebApplicationFactory`

**Architecture tests (NetArchTest):**
- Domain project must not reference Infrastructure or Application
- Application project must not reference Infrastructure
- All command handlers must live in the Commands namespace

### Phase 1 Deliverables
- [ ] Ordering API running locally with full CRUD + state machine
- [ ] CQRS with separate read (Dapper) and write (EF Core) paths
- [ ] Transactional outbox pattern publishing events to SNS
- [ ] 80%+ code coverage on domain layer
- [ ] Integration tests with Testcontainers
- [ ] Architecture tests enforcing layer boundaries

---

## Phase 2: Multi-Service + Event Choreography (Week 5–6)

### Goal
Build the Catalog and Fulfillment services, wire up the full event-driven order flow.

---

### Step 2.1 — Catalog Service

Simpler than Ordering — straightforward CRUD with caching:
- **Data store**: RDS PostgreSQL (EF Core with Npgsql)
- **Caching**: ElastiCache Redis for product lookups (cache-aside pattern)
- **Publishes**: `ProductPriceChangedEvent`, `InventoryUpdatedEvent`
- **Subscribes**: `InventoryReserveRequestedEvent` → decrements stock, publishes `InventoryReservedEvent` or `InventoryReservationFailedEvent`

### Step 2.2 — Fulfillment Service

- **Data store**: DynamoDB (different data access pattern — practice with a document store)
- **Subscribes**: `OrderConfirmedEvent` → creates a FulfillmentTask
- **Publishes**: `OrderShippedEvent`, `DeliveryCompletedEvent`
- Single-table design in DynamoDB: PK = `TASK#{taskId}`, SK for different entity types

### Step 2.3 — SNS + SQS Event Bus Setup

Architecture:
```
Ordering Service publishes to → "ordering-events" SNS Topic
    ├── SQS: fulfillment-order-confirmed-queue (filtered: OrderConfirmedEvent)
    ├── SQS: catalog-inventory-reserve-queue (filtered: OrderConfirmedEvent)
    └── SQS: ai-assistant-events-queue (all events — for RAG ingestion)

Catalog Service publishes to → "catalog-events" SNS Topic
    └── SQS: ordering-inventory-reserved-queue (filtered: InventoryReserved*)

Fulfillment Service publishes to → "fulfillment-events" SNS Topic
    └── SQS: ordering-shipment-queue (filtered: OrderShippedEvent)
```

Use SNS message filtering policies to route events. Each SQS queue has a dead-letter queue (DLQ) for failed messages after 3 retries.

### Step 2.4 — Full Order Flow (Choreography)

```
1. Customer places order
   → Ordering: creates Order (Draft), returns 201

2. Customer confirms order
   → Ordering: Order.Confirm() → publishes OrderConfirmedEvent via outbox

3. Catalog receives OrderConfirmedEvent
   → Attempts inventory reservation
   → SUCCESS: publishes InventoryReservedEvent
   → FAILURE: publishes InventoryReservationFailedEvent

4. Ordering receives InventoryReservedEvent
   → Order.MarkReserved() → status becomes Reserved

   OR Ordering receives InventoryReservationFailedEvent
   → Order.Cancel("Insufficient inventory") → publishes OrderCancelledEvent
   (This is the compensating transaction)

5. Fulfillment receives OrderReservedEvent
   → Creates FulfillmentTask, warehouse staff picks/packs
   → Publishes OrderShippedEvent with tracking number

6. Ordering receives OrderShippedEvent
   → Order.MarkShipped(trackingNumber)
```

### Step 2.5 — SQS Consumer Pattern in .NET

Build a reusable `SqsConsumerBackgroundService` base class:
- Polls SQS with long polling (20 seconds)
- Deserializes messages based on event type
- Routes to the correct handler
- Acknowledges (deletes) on success
- Checks idempotency table before processing
- Sends to DLQ after max retries
- Includes OpenTelemetry trace propagation via message attributes

### Step 2.6 — API Gateway

Use AWS API Gateway (HTTP API) as the front door:
- Route `/api/catalog/*` → Catalog Service (via ALB/Cloud Map)
- Route `/api/orders/*` → Ordering Service
- Route `/api/fulfillment/*` → Fulfillment Service
- Route `/api/assistant/*` → AI Assistant Service
- Throttling and request validation at the gateway level
- JWT authorizer (Cognito or custom Lambda authorizer)

### Phase 2 Deliverables
- [ ] Catalog and Fulfillment services running
- [ ] SNS topics + SQS queues configured with message filtering
- [ ] End-to-end order flow working via events (including failure path)
- [ ] DLQ handling for failed messages
- [ ] API Gateway routing to all services
- [ ] docker-compose.yml using LocalStack for SNS/SQS/DynamoDB locally
- [ ] Idempotent consumers with deduplication

---

## Phase 3: AI Assistant Service (Week 7–8)

### Goal
Build the AI-powered service using Semantic Kernel, Amazon Bedrock (Claude), and RAG with OpenSearch.

---

### Step 3.1 — Amazon Bedrock + Semantic Kernel Setup

```csharp
// Use Amazon Bedrock with Claude as the LLM
var builder = Kernel.CreateBuilder();

// Semantic Kernel has a Bedrock connector
builder.AddBedrockChatCompletionService(
    modelId: "anthropic.claude-sonnet-4-20250514-v1:0",
    bedrockRuntime: new AmazonBedrockRuntimeClient(RegionEndpoint.USEast1));

// Register plugins — these are "tools" the AI can call
builder.Plugins.AddFromType<OrderQueryPlugin>();      // Queries order data
builder.Plugins.AddFromType<InventoryPlugin>();        // Checks stock levels
builder.Plugins.AddFromType<AnomalyPlugin>();          // Gets anomaly reports
builder.Plugins.AddFromType<FulfillmentPlugin>();      // Gets shipping status
```

Each plugin method becomes a function the LLM can call. Example:

```csharp
public class OrderQueryPlugin
{
    [KernelFunction, Description("Get orders by status and date range")]
    public async Task<string> GetOrdersByStatus(
        [Description("Order status: Draft, Confirmed, Shipped, Cancelled")] string status,
        [Description("Start date in ISO 8601 format")] string fromDate,
        [Description("End date in ISO 8601 format")] string toDate)
    {
        // Calls the Ordering service API, returns formatted data
    }
}
```

### Step 3.2 — RAG Pipeline (Retrieval-Augmented Generation)

Build a pipeline so the AI can answer questions grounded in actual business data:

**Ingestion (event-driven):**
1. AI Assistant subscribes to ALL domain events from every service via SQS
2. Each event is transformed into a natural language document:
   - `OrderConfirmedEvent` → "Order ORD-1234 confirmed by customer CUST-567 on Jan 15, 2026 for $487.50. Contains: 2x Widget Pro ($150 each), 1x Cable Pack ($187.50). Shipping to Seattle, WA."
3. Generate vector embeddings via Amazon Bedrock Embeddings (Titan Embeddings model)
4. Store vectors + metadata in OpenSearch Serverless (vector search collection)

**Retrieval (query-time):**
1. User asks: "Why did we have so many cancellations last week?"
2. Embed the question using the same Titan model
3. k-NN search in OpenSearch for the top 20 most relevant event documents
4. Pass retrieved context + question to Claude via Bedrock

**Generation:**
```
System prompt:
You are an operations assistant for OrderFlow. Answer questions using ONLY 
the provided context from business events. If you cannot answer from the 
context, say so. Always cite specific order IDs and dates.

Context: [retrieved documents]

User: Why did we have so many cancellations last week?
```

### Step 3.3 — Anomaly Detection Background Service

Build a hosted service that runs hourly:
1. Query the Ordering read model for metrics: order count, avg value, cancellation rate, by hour
2. Calculate z-scores against a 7-day rolling window
3. If z-score > 2.5 for any metric → flag as anomaly
4. Publish `AnomalyDetectedEvent` (picked up by RAG pipeline for context)
5. Store anomaly record in DynamoDB for the AI to query via plugin

More advanced (stretch goal): Use Amazon SageMaker for time-series anomaly detection with the Random Cut Forest algorithm instead of simple z-scores.

### Step 3.4 — Conversational API

```
POST /api/assistant/chat
{
  "conversationId": "conv-abc-123",
  "message": "Show me orders over $500 that haven't shipped in 3+ days"
}

Response:
{
  "response": "I found 12 orders over $500 that have been pending shipment for 
               more than 3 days. The largest is ORD-4521 ($2,340) placed 5 days ago, 
               currently stuck in 'Reserving' status — this may indicate an inventory 
               hold issue. Here's the breakdown by status...",
  "sources": ["order-events-index", "fulfillment-events-index"],
  "suggestedActions": [
    "Investigate inventory hold on ORD-4521",
    "Review fulfillment queue capacity"
  ],
  "tokensUsed": 1847
}
```

Conversation management:
- Store conversation history in DynamoDB (per session)
- Implement sliding window: keep last 10 messages, summarize older ones
- Token budget tracking per conversation and per day

### Step 3.5 — Production Prompt Engineering

- Build a prompt template system with versioned templates stored in S3
- Input guardrails: validate queries, reject prompt injection attempts
- Output guardrails: validate the AI response is grounded in retrieved context
- Evaluation logging: log every (prompt, context, response, latency, token_count) to S3 for quality review
- A/B test different system prompts using feature flags

### Phase 3 Deliverables
- [ ] Semantic Kernel integrated with Amazon Bedrock (Claude)
- [ ] RAG pipeline: event ingestion → embedding → OpenSearch → retrieval → generation
- [ ] Anomaly detection running as a background service
- [ ] Conversational API with session management and token tracking
- [ ] Prompt templates with versioning in S3
- [ ] Guardrails for input validation and output grounding

---

## Phase 4: Security Hardening (Week 9)

### Goal
Implement production-grade security across all services.

---

### Step 4.1 — Authentication & Authorization

**Amazon Cognito** for identity:
- User Pool for operations staff authentication
- JWT tokens validated at API Gateway
- Custom claims for roles: `operations-admin`, `order-manager`, `analyst`, `warehouse-staff`

**Policy-based authorization in ASP.NET Core:**
```csharp
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CanManageOrders", policy =>
        policy.RequireClaim("cognito:groups", "operations-admin", "order-manager"));
    options.AddPolicy("CanViewReports", policy =>
        policy.RequireClaim("cognito:groups", "operations-admin", "analyst"));
    options.AddPolicy("CanUseChatAssistant", policy =>
        policy.RequireClaim("cognito:groups", "operations-admin", "analyst", "order-manager"));
});
```

**Service-to-service auth:**
- IAM roles for ECS tasks (each service gets its own task role)
- No hardcoded credentials anywhere — services authenticate to AWS via task role
- VPC internal communication — services are not publicly accessible

### Step 4.2 — Secrets Management

- **AWS Secrets Manager** for database connection strings, API keys
- **AWS Systems Manager Parameter Store** for non-sensitive config
- .NET integration: `builder.Configuration.AddSecretsManager()` and `AddSystemsManager()`
- Automatic rotation for RDS credentials via Secrets Manager rotation Lambda
- Local development: User Secrets + docker-compose environment variables

### Step 4.3 — Network Security

- All services run in **private subnets** (no public IPs)
- API Gateway is the only public entry point
- **Security groups**: each service can only reach its own database and the SNS/SQS endpoints
- **VPC endpoints** for AWS services (SNS, SQS, Secrets Manager, Bedrock) — traffic never leaves the VPC
- **WAF** on API Gateway: rate limiting, SQL injection protection, geo-blocking

### Step 4.4 — Application Security Checklist

- [ ] Input validation on every endpoint (FluentValidation)
- [ ] Parameterized queries everywhere (audit EF Core generated SQL)
- [ ] CORS configured restrictively (only your frontend domain)
- [ ] Security headers middleware (X-Content-Type-Options, X-Frame-Options, Strict-Transport-Security, CSP)
- [ ] Rate limiting per client at API Gateway + per-endpoint in ASP.NET Core
- [ ] No secrets in source control (use `gitleaks` in CI pipeline)
- [ ] Dependency scanning (Snyk or `dotnet list package --vulnerable`)
- [ ] Container image scanning (ECR image scanning + Trivy in CI)
- [ ] HTTPS everywhere (TLS termination at ALB)

### Step 4.5 — Threat Model

Write a STRIDE threat model for the Ordering service:

| Threat | Category | Mitigation |
|---|---|---|
| Attacker forges JWT to impersonate admin | Spoofing | Cognito JWT validation with issuer + audience checks |
| Attacker modifies order total in transit | Tampering | TLS in transit, server-side price calculation |
| User denies placing an order | Repudiation | Audit log of all state transitions with timestamps |
| Attacker reads other customer's orders | Info Disclosure | Authorization policy checks CustomerId ownership |
| Flood of order creation requests | DoS | API Gateway throttling + WAF rate rules |
| Warehouse staff accesses admin functions | Elevation of Privilege | Role-based access with Cognito groups |

### Phase 4 Deliverables
- [ ] Cognito User Pool with role-based groups
- [ ] JWT validation at API Gateway + service level
- [ ] Secrets Manager for all sensitive config
- [ ] VPC with private subnets, security groups, VPC endpoints
- [ ] WAF rules on API Gateway
- [ ] STRIDE threat model document
- [ ] Security headers and rate limiting configured

---

## Phase 5: Infrastructure as Code & CI/CD (Week 10–11)

### Goal
Deploy everything to AWS using Terraform and automated GitHub Actions pipelines.

---

### Step 5.1 — Terraform Structure

```
infra/
├── modules/
│   ├── networking/
│   │   ├── main.tf          # VPC, subnets, NAT gateway, route tables
│   │   ├── variables.tf
│   │   └── outputs.tf       # VPC ID, subnet IDs, security group IDs
│   ├── ecs-cluster/
│   │   ├── main.tf          # ECS cluster, capacity providers
│   │   └── outputs.tf
│   ├── ecs-service/          # Reusable module per microservice
│   │   ├── main.tf          # Task definition, service, ALB target group
│   │   ├── variables.tf     # Image URI, env vars, CPU/memory, port
│   │   └── outputs.tf
│   ├── rds/
│   │   ├── main.tf          # RDS instance (supports Postgres + SQL Server)
│   │   └── variables.tf
│   ├── dynamodb/
│   │   ├── main.tf          # DynamoDB table with GSIs
│   │   └── variables.tf
│   ├── messaging/
│   │   ├── main.tf          # SNS topics, SQS queues, subscriptions, DLQs
│   │   └── variables.tf
│   ├── opensearch/
│   │   ├── main.tf          # OpenSearch Serverless collection
│   │   └── variables.tf
│   ├── cognito/
│   │   └── main.tf          # User pool, groups, app client
│   ├── api-gateway/
│   │   └── main.tf          # HTTP API, routes, JWT authorizer, WAF
│   ├── observability/
│   │   └── main.tf          # CloudWatch log groups, X-Ray, alarms
│   └── secrets/
│       └── main.tf          # Secrets Manager entries, parameter store
│
├── environments/
│   ├── dev/
│   │   ├── main.tf          # Composes modules with dev-sized resources
│   │   ├── terraform.tfvars
│   │   └── backend.tf       # S3 backend for state
│   ├── staging/
│   │   ├── main.tf
│   │   └── terraform.tfvars
│   └── prod/
│       ├── main.tf          # Same modules, production sizing + multi-AZ
│       └── terraform.tfvars
```

Key module design decisions:
- The `ecs-service` module is reusable — instantiate it 4 times (one per microservice) with different variables
- State stored in S3 with DynamoDB locking
- Environment promotion: same modules, different variables (dev = small instances, prod = multi-AZ, larger)

### Step 5.2 — Containerization

Multi-stage Dockerfile per service:

```dockerfile
# Build stage
FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY ["src/OrderFlow.SharedKernel/", "OrderFlow.SharedKernel/"]
COPY ["src/OrderFlow.Ordering.Domain/", "OrderFlow.Ordering.Domain/"]
COPY ["src/OrderFlow.Ordering.Application/", "OrderFlow.Ordering.Application/"]
COPY ["src/OrderFlow.Ordering.Infrastructure/", "OrderFlow.Ordering.Infrastructure/"]
COPY ["src/OrderFlow.Ordering.API/", "OrderFlow.Ordering.API/"]
RUN dotnet restore "OrderFlow.Ordering.API/OrderFlow.Ordering.API.csproj"
RUN dotnet publish "OrderFlow.Ordering.API" -c Release -o /app/publish --no-restore

# Runtime stage
FROM mcr.microsoft.com/dotnet/aspnet:8.0-alpine AS runtime
RUN addgroup -S appgroup && adduser -S appuser -G appgroup
WORKDIR /app
COPY --from=build /app/publish .
USER appuser
EXPOSE 8080
HEALTHCHECK CMD wget --quiet --tries=1 --spider http://localhost:8080/health/live || exit 1
ENTRYPOINT ["dotnet", "OrderFlow.Ordering.API.dll"]
```

Optimizations: Alpine base image for smaller size, non-root user, health check built into the image.

### Step 5.3 — CI/CD with GitHub Actions

```
.github/workflows/
├── ordering-service.yml      # Triggered by changes in src/OrderFlow.Ordering.**
├── catalog-service.yml
├── fulfillment-service.yml
├── ai-assistant-service.yml
├── infrastructure.yml        # Triggered by changes in infra/
└── shared-libs.yml           # Triggered by changes in SharedKernel
```

Pipeline stages for each service:

```
┌─────────────────────────────────────────────────────────────────────┐
│ 1. BUILD & TEST                                                     │
│    ├── Restore + build                                              │
│    ├── Run unit tests                                               │
│    ├── Run architecture tests                                       │
│    ├── Run integration tests (Testcontainers in CI)                 │
│    ├── Code coverage check (fail if < 80% on domain)                │
│    ├── Security scan (dotnet list package --vulnerable)              │
│    └── Lint (dotnet format --verify-no-changes)                     │
│                                                                     │
│ 2. CONTAINER                                                        │
│    ├── Build Docker image                                           │
│    ├── Trivy container scan (fail on HIGH/CRITICAL)                 │
│    ├── Push to ECR with git SHA tag + "latest"                      │
│    └── Sign image with cosign (supply chain security — stretch)     │
│                                                                     │
│ 3. DEPLOY TO STAGING                                                │
│    ├── Update ECS task definition with new image tag                │
│    ├── ECS rolling deployment (min healthy 100%, max 200%)          │
│    ├── Wait for service stability                                   │
│    ├── Run smoke tests against staging                              │
│    └── Run integration tests against staging                        │
│                                                                     │
│ 4. DEPLOY TO PRODUCTION (manual approval gate)                      │
│    ├── Require manual approval via GitHub Environments               │
│    ├── ECS rolling deployment                                       │
│    ├── CloudWatch alarm check (error rate, latency)                 │
│    ├── Auto-rollback if alarms fire within 5 minutes                │
│    └── Slack notification on success/failure                        │
└─────────────────────────────────────────────────────────────────────┘
```

**Infrastructure pipeline** (separate workflow):
- Triggered by changes in `infra/`
- `terraform plan` on PR → posts plan as PR comment
- `terraform apply` on merge to main → deploys to dev
- Manual promotion to staging and prod

### Step 5.4 — Local Development with Docker Compose

```yaml
# docker-compose.yml
services:
  # ── Application Services ──
  ordering-api:
    build:
      context: .
      dockerfile: src/OrderFlow.Ordering.API/Dockerfile
    ports: ["5001:8080"]
    environment:
      - ConnectionStrings__OrderDb=Server=sqlserver;Database=OrderFlow;User=sa;Password=...
      - AWS__ServiceURL=http://localstack:4566
      - OTEL_EXPORTER_OTLP_ENDPOINT=http://otel-collector:4317
    depends_on: [sqlserver, localstack, otel-collector]

  catalog-api:
    build:
      context: .
      dockerfile: src/OrderFlow.Catalog.API/Dockerfile
    ports: ["5002:8080"]
    depends_on: [postgres, localstack, redis]

  fulfillment-api:
    build:
      context: .
      dockerfile: src/OrderFlow.Fulfillment.API/Dockerfile
    ports: ["5003:8080"]
    depends_on: [localstack]

  ai-assistant-api:
    build:
      context: .
      dockerfile: src/OrderFlow.AIAssistant.API/Dockerfile
    ports: ["5004:8080"]
    depends_on: [localstack, opensearch]

  # ── Infrastructure ──
  sqlserver:
    image: mcr.microsoft.com/mssql/server:2022-latest
    ports: ["1433:1433"]

  postgres:
    image: postgres:16
    ports: ["5432:5432"]

  redis:
    image: redis:7-alpine
    ports: ["6379:6379"]

  opensearch:
    image: opensearchproject/opensearch:2.11.0
    ports: ["9200:9200"]
    environment:
      - discovery.type=single-node
      - plugins.security.disabled=true

  # LocalStack replaces: SNS, SQS, DynamoDB, S3, Secrets Manager
  localstack:
    image: localstack/localstack:3.0
    ports: ["4566:4566"]
    environment:
      - SERVICES=sns,sqs,dynamodb,s3,secretsmanager
    volumes:
      - ./infra/localstack-init:/etc/localstack/init/ready.d  # Bootstrap script

  # ── Observability ──
  otel-collector:
    image: otel/opentelemetry-collector-contrib:latest
    ports: ["4317:4317"]
    volumes:
      - ./infra/otel-config.yaml:/etc/otelcol-contrib/config.yaml

  jaeger:
    image: jaegertracing/all-in-one:latest
    ports: ["16686:16686"]   # Jaeger UI

  grafana:
    image: grafana/grafana:latest
    ports: ["3000:3000"]
    volumes:
      - ./infra/grafana-dashboards:/var/lib/grafana/dashboards

  seq:
    image: datalust/seq:latest
    ports: ["5341:80"]       # Structured log viewer
```

LocalStack bootstrap script (`localstack-init/setup.sh`):
- Creates SNS topics, SQS queues, subscriptions
- Creates DynamoDB tables
- Loads seed data

### Phase 5 Deliverables
- [ ] Terraform modules deploying full AWS infrastructure
- [ ] Multi-stage Dockerfiles for all services
- [ ] GitHub Actions CI/CD pipeline per service
- [ ] Infrastructure pipeline with plan-on-PR, apply-on-merge
- [ ] docker-compose for complete local development
- [ ] Environment promotion: dev → staging → prod
- [ ] Container image scanning in CI

---

## Phase 6: Observability & Production Readiness (Week 12–13)

### Goal
Implement comprehensive observability so you can confidently operate the system.

---

### Step 6.1 — Distributed Tracing with OpenTelemetry + AWS X-Ray

```csharp
// Program.cs — add to every service
builder.Services.AddOpenTelemetry()
    .ConfigureResource(resource => resource
        .AddService(serviceName: "OrderFlow.Ordering", serviceVersion: "1.0.0")
        .AddAttributes(new Dictionary<string, object>
        {
            ["deployment.environment"] = builder.Configuration["Environment"] ?? "dev"
        }))
    .WithTracing(tracing => tracing
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddEntityFrameworkCoreInstrumentation()
        .AddSource("OrderFlow.Messaging")       // Custom source for SNS/SQS
        .AddOtlpExporter())                     // → OTEL Collector → X-Ray
    .WithMetrics(metrics => metrics
        .AddAspNetCoreInstrumentation()
        .AddHttpClientInstrumentation()
        .AddRuntimeInstrumentation()
        .AddMeter("OrderFlow.BusinessMetrics")  // Custom business metrics
        .AddOtlpExporter());
```

**Trace propagation across SNS/SQS:**
- When publishing to SNS: inject trace context into message attributes
- When consuming from SQS: extract trace context and continue the span
- This gives you end-to-end traces across the entire order flow

### Step 6.2 — Structured Logging with Serilog

```csharp
Log.Logger = new LoggerConfiguration()
    .Enrich.FromLogContext()
    .Enrich.WithProperty("ServiceName", "Ordering")
    .Enrich.WithProperty("Environment", env)
    .Enrich.WithCorrelationId()
    .WriteTo.Console(new CompactJsonFormatter())  // Structured JSON for CloudWatch
    .CreateLogger();
```

Logging discipline:
- Log at every domain boundary: order placed, state changed, event published/consumed
- Always include: `CorrelationId`, `OrderId`, `CustomerId`, `EventType`
- Never log: passwords, tokens, PII, full credit card numbers
- Use semantic logging: `Log.Information("Order {OrderId} transitioned to {NewStatus} by {UserId}", ...)`

Send logs to CloudWatch Logs → query with CloudWatch Logs Insights:
```
fields @timestamp, OrderId, NewStatus, @message
| filter ServiceName = "Ordering" and level = "Error"
| sort @timestamp desc
| limit 50
```

### Step 6.3 — Custom Business Metrics

```csharp
public class OrderMetrics
{
    private static readonly Meter Meter = new("OrderFlow.BusinessMetrics");

    private static readonly Counter<long> OrdersPlaced =
        Meter.CreateCounter<long>("orders.placed", description: "Total orders placed");
    private static readonly Counter<long> OrdersCancelled =
        Meter.CreateCounter<long>("orders.cancelled");
    private static readonly Histogram<double> OrderValue =
        Meter.CreateHistogram<double>("orders.value", unit: "USD");
    private static readonly Histogram<double> FulfillmentDuration =
        Meter.CreateHistogram<double>("fulfillment.duration", unit: "seconds");
    private static readonly Counter<long> InventoryReservationFailures =
        Meter.CreateCounter<long>("inventory.reservation.failures");

    // Call from domain event handlers
    public void RecordOrderPlaced(decimal amount) { ... }
    public void RecordOrderCancelled(string reason) { ... }
}
```

Publish custom metrics to CloudWatch via the OTEL Collector (AWS EMF exporter).

### Step 6.4 — Health Checks

```csharp
builder.Services.AddHealthChecks()
    .AddSqlServer(connString, name: "sqlserver", tags: ["ready"])
    .AddSnsTopicCheck("ordering-events", name: "sns", tags: ["ready"])  // Custom
    .AddSqsQueueCheck("ordering-queue", name: "sqs", tags: ["ready"])   // Custom
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"]);

// Map to Kubernetes-style probes (ECS uses them too)
app.MapHealthChecks("/health/live", new() { Predicate = r => r.Tags.Contains("live") });
app.MapHealthChecks("/health/ready", new() { Predicate = r => r.Tags.Contains("ready") });
```

ECS health check → ALB target group health check → `/health/ready`

### Step 6.5 — Dashboards & Alerting

**CloudWatch Dashboards** (or Grafana Cloud):

Dashboard 1 — Service Health (RED method per service):
- Request **R**ate (requests/sec)
- **E**rror rate (% of 5xx responses)
- **D**uration (p50, p95, p99 latency)

Dashboard 2 — Business Metrics:
- Orders placed per hour (line chart)
- Revenue per hour (area chart)
- Cancellation rate (gauge with threshold coloring)
- Fulfillment time distribution (histogram)
- Top cancellation reasons (bar chart)

Dashboard 3 — Infrastructure:
- ECS task CPU and memory utilization
- SQS queue depth and age of oldest message
- RDS connections, IOPS, CPU
- DynamoDB consumed read/write capacity

Dashboard 4 — AI Assistant:
- Bedrock token usage per hour (and cost estimate)
- RAG retrieval latency (p50, p99)
- Response latency (p50, p99)
- Query volume by type

**CloudWatch Alarms:**
```
Error rate > 5% for 5 minutes           → SNS → PagerDuty/Slack (critical)
P99 latency > 2 seconds for 10 minutes  → SNS → Slack (warning)
SQS queue depth > 1000 for 15 minutes   → SNS → Slack (warning)
DLQ message count > 0                   → SNS → PagerDuty (critical)
ECS task restarts > 3 in 10 minutes     → SNS → PagerDuty (critical)
Bedrock daily token spend > $50          → SNS → Slack (warning)
```

### Step 6.6 — SLOs and Error Budgets

Define and track Service Level Objectives:

| Service | SLI | SLO | Error Budget (30 days) |
|---|---|---|---|
| Ordering API | Successful responses / total | 99.9% uptime | 43.2 minutes downtime |
| Ordering API | Response time p99 | < 500ms | Max 0.1% of requests exceed |
| Order-to-Ship | Orders shipped within 24h | 95% | 5% can miss SLA |
| AI Assistant | Successful responses / total | 99% uptime | 7.2 hours downtime |
| AI Assistant | Response latency p99 | < 5 seconds | Max 1% exceed |

Create a CloudWatch composite alarm that tracks SLO burn rate. If you're burning error budget too fast (e.g., 10% consumed in 1 hour), trigger an alert.

### Phase 6 Deliverables
- [ ] OpenTelemetry tracing across all services with cross-service propagation
- [ ] Serilog structured logging → CloudWatch Logs
- [ ] Custom business metrics → CloudWatch Metrics
- [ ] Health checks on all services
- [ ] 4 CloudWatch/Grafana dashboards
- [ ] CloudWatch alarms for critical conditions
- [ ] SLO definitions with burn-rate alerting

---

## Phase 7: Advanced Patterns & Polish (Week 14–16)

### Goal
Add production-grade resilience patterns and battle-test the system.

---

### Step 7.1 — Resilience with Polly (.NET 8 built-in)

```csharp
// HTTP resilience for inter-service calls
builder.Services.AddHttpClient("CatalogService", client =>
    client.BaseAddress = new Uri(config["Services:Catalog:BaseUrl"]))
    .AddStandardResilienceHandler();   // Built-in: retry + circuit breaker + timeout

// Custom resilience for critical paths
builder.Services.AddResiliencePipeline("order-processing", pipeline =>
{
    pipeline
        .AddRetry(new RetryStrategyOptions
        {
            MaxRetryAttempts = 3,
            BackoffType = DelayBackoffType.Exponential,
            UseJitter = true           // Jitter prevents thundering herd
        })
        .AddCircuitBreaker(new CircuitBreakerStrategyOptions
        {
            FailureRatio = 0.5,
            MinimumThroughput = 10,
            SamplingDuration = TimeSpan.FromSeconds(30),
            BreakDuration = TimeSpan.FromSeconds(15)
        })
        .AddTimeout(TimeSpan.FromSeconds(5));
});
```

### Step 7.2 — Idempotency

Every message consumer must be idempotent:
```csharp
public class IdempotencyFilter<TMessage> : IMessageFilter<TMessage>
{
    public async Task<bool> ShouldProcess(TMessage message, string messageId)
    {
        // Check DynamoDB idempotency table for messageId
        // If exists → skip (already processed)
        // If not → insert with TTL of 7 days → process
    }
}
```

Every mutation API endpoint accepts an `Idempotency-Key` header:
- Store key + response in DynamoDB with TTL
- If duplicate request arrives, return cached response

### Step 7.3 — Feature Flags

Integrate AWS AppConfig for feature flags:
- `ai-assistant-enabled` — gradual rollout of AI features
- `new-fulfillment-algorithm` — dark launch new logic
- `enhanced-anomaly-detection` — toggle SageMaker vs z-score

### Step 7.4 — Performance Testing

Use **k6** or **NBomber** (.NET native):
```
Test scenarios:
1. Steady state: 100 orders/minute for 30 minutes
2. Spike: ramp from 100 → 1000 orders/minute over 5 minutes
3. Endurance: 200 orders/minute for 2 hours
4. Chaos: kill an ECS task during load test
```

Measure and establish baselines for:
- API latency (p50, p95, p99) under each scenario
- Message processing throughput (events/second)
- Database query performance under load
- Auto-scaling behavior (does ECS scale out in time?)

### Step 7.5 — Chaos Engineering (Stretch Goal)

Use AWS Fault Injection Service (FIS):
- **Experiment 1**: Kill an ECS task during order processing → Does ECS replace it? Do in-flight orders recover via outbox replay?
- **Experiment 2**: Inject 500ms latency on RDS → Do circuit breakers fire? Do timeouts work?
- **Experiment 3**: Throttle SQS → Does the queue absorb the backpressure? Do DLQs catch failures?
- **Experiment 4**: Simulate AZ failure → Do multi-AZ resources failover correctly?

Document each experiment: hypothesis, execution, observation, remediation.

### Phase 7 Deliverables
- [ ] Polly resilience on all HTTP clients and message consumers
- [ ] Idempotent consumers and API endpoints
- [ ] Feature flags via AWS AppConfig
- [ ] Load test suite with documented baselines
- [ ] At least 2 chaos experiments executed and documented
- [ ] Performance tuning based on load test results

---

## How to Use AI Coding Agents Throughout This Project

This is your meta-learning opportunity. Be deliberate about what you delegate vs. do yourself.

| Task | Use the Agent For | Do Yourself |
|---|---|---|
| **Domain modeling** | Generate class skeletons, boilerplate | Decide aggregates, boundaries, invariants |
| **Code generation** | Scaffold services, write CRUD, DTOs | Review every line — catch DI lifetime bugs, missing validations |
| **Outbox pattern** | Generate the background service skeleton | Design the retry/dedup strategy, verify transactional correctness |
| **Terraform** | Generate module boilerplate, resource blocks | Design resource topology, set sizing, review IAM policies |
| **CI/CD** | Generate GitHub Actions YAML | Design the promotion strategy, approval gates, rollback logic |
| **Security** | Generate middleware config, Cognito setup | Write the threat model, decide auth policies, review IAM least-privilege |
| **AI/RAG** | Iterate on prompt templates, generate embedding code | Evaluate output quality, design guardrails, choose chunking strategy |
| **Debugging** | Explain error messages, suggest fixes | Diagnose cross-service issues by reading traces and correlating logs |
| **Testing** | Generate test method stubs, assertion boilerplate | Design test strategy, identify edge cases, write the tricky integration tests |

**Keep an agent usage log.** For each phase, note:
- What you prompted the agent to do
- What it got right on the first try
- What it got subtly wrong (and how you caught it)
- What you had to do entirely yourself

This log is itself a valuable learning artifact and a great conversation piece in interviews.

---

## Timeline

| Week | Phase | Focus |
|---|---|---|
| 1–2 | Phase 0 | Design, DDD, HLD/LLD, ADRs |
| 3–4 | Phase 1 | Ordering service (CQRS, DDD, outbox) |
| 5–6 | Phase 2 | Multi-service, SNS/SQS events, API Gateway |
| 7–8 | Phase 3 | AI Assistant, Semantic Kernel, Bedrock, RAG |
| 9 | Phase 4 | Security hardening |
| 10–11 | Phase 5 | Terraform IaC, Docker, GitHub Actions CI/CD |
| 12–13 | Phase 6 | Observability, dashboards, SLOs |
| 14–16 | Phase 7 | Resilience, performance, chaos engineering |

**~16 weeks at evenings/weekends, or ~8 weeks full-time.**

Completing through Phase 3 already gives you an impressive portfolio piece. Phases 4–7 take it from "good project" to "production-grade system I can talk about for 30 minutes in any interview."

---

## AWS Cost Management

| Strategy | Details |
|---|---|
| **Local-first development** | Run everything via docker-compose + LocalStack for 90% of development. Only deploy to AWS for cloud-specific testing. |
| **AWS Free Tier** | RDS (750 hrs/mo), DynamoDB (25GB), SQS (1M requests), SNS (1M publishes), CloudWatch (basic), ECR (500MB) |
| **ECS Fargate Spot** | Use Spot capacity for dev/staging (up to 70% savings) |
| **Bedrock pay-per-use** | Claude on Bedrock has no minimum — pay only for tokens used |
| **OpenSearch Serverless** | Scales to zero when idle (but has a minimum cost when active — consider only spinning up for testing) |
| **Destroy when done** | `terraform destroy` your dev environment nightly via a scheduled GitHub Action |
| **Budget alerts** | Set AWS Budget alarm at $20/month to avoid surprises |
| **Alternative: LocalStack Pro** | $35/month gives you almost all AWS services locally — may be cheaper than running anything in AWS during development |

**Estimated AWS cost during active development: $15–40/month** if you're disciplined about destroying resources when not in use.

---

## What You'll Have at the End

1. **A portfolio-grade distributed system** demonstrating senior/staff-level skills
2. **Hands-on experience** with DDD, CQRS, outbox pattern, event choreography, saga compensation, RAG, Semantic Kernel
3. **Deep AWS fluency**: ECS, RDS, DynamoDB, SNS/SQS, Bedrock, OpenSearch, Cognito, API Gateway, X-Ray, CloudWatch, Secrets Manager, WAF, Terraform
4. **Production-grade observability** you can demo live (traces, dashboards, alerts)
5. **Real experience collaborating with AI agents** on complex, multi-week work
6. **A GitHub repo that tells a story** through ADRs, commit history, agent usage log, and documentation
7. **Interview ammunition** — every phase maps directly to senior/staff engineer interview topics
