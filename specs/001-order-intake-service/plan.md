# Implementation Plan: Store Order Intake Service

**Branch**: `feature/01-order-intake` (setup resolver label: `001-order-intake-service`) | **Date**: 2026-12-21 | **Spec**: [spec.md](./spec.md)

## Summary

Build a small .NET 10 order-intake service that validates and evaluates whole OMS orders, safely reserves shared store/date capacity, persists decisions and an event outbox in SQLite, and exposes HTTP endpoints through an Azure Functions isolated-worker host. Keep domain rules in `Core`; isolate SQLite and event publishing in `Infrastructure`; keep `Functions` as an adapter. Use the existing JSON inputs as the acceptance fixture. The local SQLite database supports a single function host only; Azure SQL is the production persistence target.

## Technical Context

**Language/Version**: C# / .NET 10.

**Primary Dependencies**: `Microsoft.Azure.Functions.Worker` 2.50.0 or later; `Microsoft.Azure.Functions.Worker.Sdk` 2.0.5 or later; Functions HTTP ASP.NET Core integration; `Microsoft.Data.Sqlite`; xUnit. Select latest compatible stable versions at implementation time while meeting the requested minimums.

**Storage**: `data/capacity-config.json` remains configuration input; SQLite database file for processed messages, orders, committed load, decisions, and outbox. Ignore the database and `local.settings.json` in Git. Production persistence: Azure SQL.

**Testing**: xUnit; Core unit tests, Infrastructure persistence/outbox tests, Functions HTTP tests, sample-sequence acceptance test, and direct service concurrency burst test.

**Target Platform**: Local .NET 10 / Azure Functions Core Tools for the assessment; Azure Functions isolated worker as the documented production compute option. No real Azure resources are provisioned.

**Project Type**: Small .NET service split into `Core`, `Infrastructure`, and isolated-worker `Functions`, with matching test projects.

**Performance Goals**: No numeric throughput or latency SLO is specified. Prioritize deterministic decisions, bounded transactions, and correctness for the 30–40-message local concurrency scenario.

**Constraints**: Single SQLite writer/host for this prototype; immediate write transaction for the full state transition; no UI, cancellation, authentication, or deployed Azure resources. Core contains no I/O and Functions contain no business rules. Keep grace-period behavior disabled; the cutoff calculator's optional grace defaults to zero.

## Constitution Check

**Pre-research gate — PASS.** The plan follows scope discipline, capacity precedence, complete reason reporting, configured store-local time zones, at-least-once message handling, atomic decision/outbox persistence, invalid-message handling, risk-based testing, SQLite, replaceable event publishers, and documented assumptions. No UI, cancellation, authentication, or cloud deployment is added.

**Design caveat to preserve:** database commit and an external publish cannot form one distributed atomic transaction. The local in-memory and JSON-lines publishers therefore need stable event IDs and idempotent handling so outbox retries do not duplicate observable events. The production note must describe Service Bus delivery as at-least-once and require consumer idempotency; do not claim universal exactly-once delivery.

**Post-design gate — PASS.** The design retains the requested small local scope and SQLite transaction boundary. Explicit idempotency at each local publisher makes startup/retry outbox draining safe; Azure SQL remains the multi-instance production store. No constitution deviation is required.

## Project Structure

### Documentation (this feature)

```text
specs/001-order-intake-service/
├── plan.md
├── research.md
├── data-model.md
├── quickstart.md
└── contracts/
    └── http-api.md
```

### Source Code (repository root)

```text
src/
├── Core/                         # Pure domain, validation, capacity and decision rules
├── Infrastructure/               # SQLite, schema/bootstrap, repositories, outbox, publishers
└── Functions/                    # Thin isolated-worker HTTP host and local settings sample
tests/
├── Core.Tests/
├── Infrastructure.Tests/
└── Functions.Tests/
data/
├── capacity-config.json          # Existing authoritative fixture
└── order-messages.json           # Existing arrival-order acceptance fixture
```

**Structure Decision**: Use the requested three production projects and three focused xUnit projects. The repository inspection found the `src/` directory but no source files, solution/project files, or `tests/` directory; therefore implementation must establish this baseline rather than extend existing `Core` and `Core.Tests` files as described in the requested layout. The JSON fixtures, README, and assessment docs are present. Do not move or rewrite the supplied data.

## Execution Design

### Core rules

- Load and validate `data/capacity-config.json` once at startup. Resolve shut-off, date override, then the latest effective base schedule and weekday.
- Normalize repeated SKU lines by summing quantities. Validation reports every discovered issue; a configured but unassigned or blacked-out carrier is a business failure, while an unknown carrier is invalid.
- The decision engine runs independent checks and collects all applicable reason codes. Shut-off replaces both capacity reasons but does not hide carrier or cutoff failures.
- Centralize cutoff comparison in one method. Build the cutoff from local pickup-window start minus fulfillment buffer using the configured IANA zone; compare instants at whole-second precision. The optional grace input defaults to zero and is not enabled/configurable in this assessment.
- Preserve the accepted order state when an otherwise-valid higher version is business-rejected. Track `latestProcessedVersion` separately from accepted state/version. Invalid messages save a correlatable decision and message ID but do not advance the watermark.

### Persistence and message processing

- Create the ignored SQLite database and schema during host startup. Use `Microsoft.Data.Sqlite` and a non-deferred/immediate write transaction per correlatable message, covering duplicate lookup, validation/stale processing, decision, load accounting, order state, and outbox insertion.
- Process in spec order: parse/dead-letter uncorrelatable input; check `messageId` duplicate; validate; check stale version; decide. A duplicate returns its saved decision and never creates another outbox event. Stale input is ignored without a new decision/event.
- Persist accepted-order state and store/date committed order/item totals as related transaction changes. For an update, evaluate capacity against the old accepted load released in the candidate totals; only commit release plus replacement reservation when accepted. A rejected update leaves prior state/load untouched, including when store or date changes.
- Write the decision event to the outbox in the same commit as the decision. Drain after commit and at startup. Give each decision a stable event ID; make the in-memory bus and JSON-lines writer idempotent by that ID, and mark the outbox row delivered only after successful publisher acknowledgement. Keep uncorrelatable raw input in a dead-letter file and emit no event.
- SQLite is suitable for the single local Functions host, not multiple production hosts. Use Azure SQL in production; do not scale this SQLite database across hosts.

### Functions and event boundaries

- Configure `src/Functions/host.json` with an empty HTTP `routePrefix`; expose `POST /messages` for one JSON OMS message and `GET /stores/{storeId}/capacity/{date}` for capacity details. Both routes delegate to services and contain no business logic.
- The shared Infrastructure parser supports single-message HTTP input and ordered fixture batches; the acceptance test reads `data/order-messages.json` through that parser. There is no batch HTTP endpoint.
- Log and dead-letter unreadable JSON or messages lacking `messageId` or `orderId`, with no decision event. Commit `local.settings.sample.json`; ignore the developer's `local.settings.json`.
- Publish `OrderAccepted` and `OrderRejected` through `IEventPublisher`, with reason codes and invalid-message details. Implement in-memory and idempotent JSON-lines (`decisions.jsonl`) adapters. Document, but do not build, a production Service Bus publisher.

### Verification plan

- Core unit tests: effective schedule/override/shut-off precedence (including a zero-capacity base day), all validation findings and repeated SKUs, carrier blackout and independent decision failures, cutoff whole-second boundary, IANA-zone DST examples for Oct 30 EDT and Nov 2 EST.
- Infrastructure tests: schema/startup, duplicate/stale semantics (including duplicates of invalid/rejected messages and invalid messages not advancing the version watermark), accepted and rejected updates (including moving store/date), transactional rollback, outbox restart/retry/idempotency.
- Acceptance test: process all 16 entries of `data/order-messages.json` in file order through the shared Infrastructure parser and assert the spec table outcomes; print the complete Markdown outcome table to test output and write it to `tests/Infrastructure.Tests/TestResults/order-message-outcomes.md`.
- Concurrency test: call the processing service directly with 30–40 concurrent messages for one store/date; assert resolved limits, committed-load reconciliation, one decision/event per new correlatable non-stale message, and no duplicate count.
- Functions tests: message route 200/400 behavior and capacity route 200, unknown store 404, malformed date 400, and blackout flag; exercise adapters without embedding domain rules in triggers.
- Final validation: run all tests; compare the acceptance-test outcome table with the spec and use it to populate the README. Complete the README with run/test instructions, every fixture outcome, assumptions and open product questions from the spec, key design decisions/trade-offs, and the Azure architecture note with rejected alternatives.

### Azure target architecture note for README

Use an Azure Service Bus queue with sessions (session key based on the capacity bucket) and an isolated Functions trigger for scalable message intake; retain Azure SQL transactional locking as the source of truth, especially for updates that move an order between buckets. Reject a directly scaled, sessionless queue consumer because it makes capacity serialization harder to reason about. Use Azure SQL for durable multi-instance transactions and operational querying; reject Cosmos DB because this workflow needs relational, multi-entity transactional updates. Use Azure Functions isolated worker for event-driven scaling; reject Container Apps as unnecessary always-on hosting for this low-volume trigger-oriented assessment. Publish decisions from a SQL outbox to Service Bus after commit and use stable event IDs/consumer idempotency; reject direct in-transaction broker publishing because SQL and the broker cannot share one atomic transaction. The assessment implements only local Functions HTTP triggers, SQLite, and local publishers.

## Complexity Tracking

No constitution violations or unjustified complexity.
