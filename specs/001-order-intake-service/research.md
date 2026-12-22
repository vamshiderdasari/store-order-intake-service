# Research: Store Order Intake Service

**Date**: 2026-12-21

## Decisions

### .NET 10 isolated Functions host

- **Decision**: Use the isolated-worker model with `Microsoft.Azure.Functions.Worker` 2.50.0 or later and `Microsoft.Azure.Functions.Worker.Sdk` 2.0.5 or later, plus the HTTP ASP.NET Core integration package.
- **Rationale**: This meets the requested .NET 10 host shape and keeps HTTP transport at the edge, with standard .NET dependency injection and independent Core/Infrastructure projects. Microsoft Learn's current guide lists .NET 10 support in Functions 4.x, shows Worker 2.52.0 with ASP.NET Core HTTP integration, and includes Worker.Sdk 2.0.7 in its .NET 10 pre-migration example.
- **Alternatives considered**: In-process Functions is not selected because the request requires isolated worker. The newer `Azure.Functions.Sdk` 1.0.x build SDK is documented as a replacement for Worker.Sdk; retain Worker.Sdk for this plan because the requested minimum explicitly names it. Recheck latest compatible versions when implementation restores packages.
- **Source**: [Microsoft Learn: .NET isolated worker process guide](https://learn.microsoft.com/en-us/azure/azure-functions/dotnet-isolated-process-guide) (support table, package example, SDK migration section).

### Single-host SQLite transaction

- **Decision**: Use `Microsoft.Data.Sqlite` and a non-deferred (`deferred: false`) write transaction per correlatable message; keep all duplicate/version/capacity/state/decision/outbox writes within it.
- **Rationale**: SQLite transactions are serializable by default and only one transaction may have pending changes at a time. Acquiring the write transaction before reading the decision state prevents concurrent local invocations from both observing free capacity and reserving it. Use a bounded busy timeout and retry the entire transaction only when safe; do not make a partial-write retry.
- **Alternatives considered**: A deferred transaction allows more initial concurrency but can fail when upgrading a read transaction to a write transaction under contention and requires a complete retry. A process-local semaphore alone does not protect other processes/connections. Azure SQL is the production choice for a multi-host deployment.
- **Scope**: SQLite is an assessment/local-host store, not a shared production database.
- **Source**: [Microsoft Learn: Microsoft.Data.Sqlite transactions](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/transactions) (concurrency, serializable isolation, deferred transaction behavior).

### IANA zones and deterministic local-time cutoffs

- **Decision**: Resolve the store's configured IANA zone with `TimeZoneInfo`, derive the pickup-start wall time on the ship date, subtract the fulfillment buffer in local schedule time, convert that instant using the zone's DST rules, and compare `sentAt` and cutoff after truncating fractional seconds in one shared method.
- **Rationale**: `sentAt` is an absolute UTC instant while pickup and buffer rules are store-local. Zone rules, rather than fixed offsets, reproduce EDT/EST changes and keep results deterministic by using message `sentAt`, not machine time. Add the required October EDT and November EST tests.
- **Alternatives considered**: Fixed UTC offsets fail across daylight-saving changes. Converting the whole date using the host's local zone makes results machine-dependent.
- **Source**: [Microsoft Learn: `TimeZoneInfo.FindSystemTimeZoneById`](https://learn.microsoft.com/en-us/dotnet/api/system.timezoneinfo.findsystemtimezonebyid) (zone lookup and conversion API). The repository configuration already uses `America/Detroit` and `America/Chicago`.
- **Configuration caveat**: The supplied pickup starts are outside transition hours. A future configuration that puts a pickup time in a DST gap/overlap would need a documented product policy; it is not required by the supplied fixtures. This plan does not add scope or alter config.

### Transactional outbox and local publishers

- **Decision**: Persist a stable-ID event row in the same SQLite transaction as the decision, then drain the outbox after commit and at startup. Make both local publishers idempotent on event ID; append JSONL only if that ID is absent, and make the in-memory bus suppress a repeated ID.
- **Rationale**: The decision and intent-to-publish cannot diverge on a failed database transaction. A stable ID and publisher deduplication make retries after a crash between publish and marking an outbox row delivered safe for the local sinks.
- **Alternatives considered**: Publishing inside the SQLite transaction would still not atomically commit the external side effect and database state. Marking an outbox row delivered before publish risks lost events. A production Service Bus publisher is documented, not implemented.
- **Delivery caveat**: A general external broker and SQL database cannot provide universal exactly-once side effects through a simple outbox; production delivery is at-least-once. Use stable event IDs and idempotent consumers, and configure broker duplicate detection as an additional bounded safeguard.

### Explicitly bounded product question

- The cutoff calculator may accept an optional grace period, but its default remains zero and no setting enables it. Whether a future product policy should permit grace remains an owner question; no grace is applied in this assessment.

## Repository findings

- Present: `data/capacity-config.json`, `data/order-messages.json`, `README.md`, and assessment instructions.
- Absent at planning time: C# source/project/solution files and a `tests/` tree. Although the requested layout describes existing `Core` and `Core.Tests`, the filesystem contains no such implementation files. The planned implementation must create the specified baseline. This is recorded rather than silently assuming those projects exist.
- The setup resolver created `specs/001-order-intake-service/plan.md` and returned the logical branch slug `001-order-intake-service`; the checked-out Git branch is `feature/01-order-intake` and is left unchanged.
