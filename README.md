# Store Order Intake Service

A .NET 10 service that accepts or rejects store fulfillment orders. For each order it checks daily store capacity (orders and items), shut-offs, carrier availability and a time-zone-aware cutoff, then records the decision and publishes an `OrderAccepted` or `OrderRejected` event with every failing reason code.

- **Intake:** `POST /messages` (one OMS message per call) runs the same parser and processing service the tests use.
- **Read API:** `GET /stores/{storeId}/capacity/{date}` returns resolved capacity and its source, committed load, remaining capacity, and each carrier's cutoff and staging deadline in local time and UTC.
- **Hosting:** Azure Functions (isolated worker, .NET 10). All business rules live in `Core` and `Infrastructure`; the functions are thin HTTP adapters.
- **Storage:** SQLite (local file). **Events:** in-memory publisher plus a JSON Lines file, both idempotent.

## Prerequisites

- .NET 10 SDK
- Azure Functions Core Tools v4 (`func`), only needed for the HTTP host
- Git

No Azure resources are used or required.

## Run the tests

From the repository root:

```powershell
dotnet build StoreOrderIntake.sln
dotnet test StoreOrderIntake.sln
```

The suite covers the rules (capacity resolution, cutoffs across daylight saving time, validation, decisions), SQLite and outbox behavior, duplicate/stale/update handling, the HTTP functions, and a concurrency burst (32 messages plus 8 retries for one store and date).

To regenerate the 16-message outcome table below:

```powershell
dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj --filter FullyQualifiedName~OrderMessageSequenceTests
```

It reads `data/order-messages.json` in file order, asserts every outcome, and writes `tests/Infrastructure.Tests/TestResults/order-message-outcomes.md`.

## Run the service locally

```powershell
cd src/Functions
Copy-Item local.settings.sample.json local.settings.json
func start
```

Routes (no `/api` prefix):

- `POST http://localhost:7071/messages`
- `GET  http://localhost:7071/stores/101/capacity/2026-11-23`

Try it in PowerShell. Read responses as raw text (`curl.exe` or `.Content`); `Invoke-RestMethod | ConvertTo-Json` re-serializes timestamps in the machine's time zone and can make correct output look wrong.

```powershell
curl.exe http://localhost:7071/stores/101/capacity/2026-11-23

$body = '{"messageId":"demo-1","type":"OrderCreated","orderId":"O-demo","version":1,"sentAt":"2026-11-22T14:00:00Z","payload":{"storeId":"101","carrier":"PARCEL","shipDate":"2026-11-23","items":[{"sku":"A","qty":1}]}}'
(Invoke-WebRequest -Method Post -Uri http://localhost:7071/messages -Body $body -ContentType "application/json" -UseBasicParsing).Content

curl.exe http://localhost:7071/stores/101/capacity/2026-11-23
```

The last call shows committed 1 order and 1 item. Sending the same POST again returns the original decision without changing the load.

### Prefer a GUI? Postman or VS Code (no terminal needed)

Start the host once (`func start` as above), then use either:

- **Postman:** import [`docs/order-service.postman_collection.json`](docs/order-service.postman_collection.json) (Import, then choose the file). It has eight ready requests: capacity read, an accepted order, the same message again (duplicate), a past-cutoff rejection, an invalid message, a malformed date, an unknown store and a shut-off day. The `baseUrl` variable is `http://localhost:7071`.
- **VS Code REST Client:** install the "REST Client" extension (`humao.rest-client`), open [`docs/requests.http`](docs/requests.http) and click "Send Request" above each request. It shows the raw response.

Both show the response exactly as the service sends it. Any HTTP tool works too (Insomnia, Thunder Client, browser for the GET routes). Run the requests in order; delete the `.local` folder to reset the data.

Notes:

- Local files go under `.local/` (git-ignored): `store-order-intake.db`, `decisions.jsonl`, `dead-letter.jsonl`. Delete the folder to reset. Paths can be overridden with the settings `DatabasePath`, `DecisionEventsPath`, `DeadLetterPath` and `CapacityConfigurationPath`.
- The sample settings point `AzureWebJobsStorage` at the Azurite emulator. HTTP triggers do not need it, so a repeating "storage unhealthy" health warning without Azurite is harmless.
- Endpoints use function-level authorization. The local host does not require a key; in Azure callers would need one.
- Responses: `POST /messages` returns `200` with the decision (also for rejected, invalid and duplicate messages) or `200` with `status: "stale"` and no event, and `400` for unreadable or uncorrelatable input (dead-lettered). The capacity route returns `404` for an unknown store and `400` for a malformed date.

## Outcome of every message in `data/order-messages.json`

Capacity examples: store 101 on 2026-11-23 allows 3 orders and 12 items. Cutoff = pickup start − fulfillment buffer, in the store's local time (PARCEL pickup 12:00, buffer 60 → 11:00 local).

| # | Message | Order | Result | Reason codes | Why |
|---|---|---|---|---|---|
| 1 | m-001 | O-1001 | accepted | | 1 order, 4 items within limits, sent before cutoff |
| 2 | m-001 (replay) | O-1001 | duplicate | | Same messageId: original decision returned, no recount, no second event |
| 3 | m-003 | O-1003 | accepted | | Update for an order not seen before is treated as a create at v2; 5 items |
| 4 | m-004 | O-1003 | stale | | v1 arrives after v2 was processed: ignored, no event |
| 5 | m-005 | O-1004 | accepted | | Uses the last order slot: 3 orders, 10 items |
| 6 | m-006 | O-1005 | rejected | NO_ORDER_CAPACITY | Slot limit of 3 already reached |
| 7 | m-007 | O-1006 | rejected | PAST_CUTOFF | Sent 16:30Z on 11-24; cutoff is 11:00 EST = 16:00Z |
| 8 | m-008 | O-2001 | rejected | STORE_SHUT_OFF | Store 245 shut off 11-24 (ice storm); shut-off beats the 20/60 override and is the only code |
| 9 | m-009 | O-2002 | accepted | | Store 245 (Chicago) cutoff 11:00 CST = 17:00Z; sent 16:30Z |
| 10 | m-010 | O-1007 | rejected | CARRIER_UNAVAILABLE | PARCEL is blacked out on 11-26 |
| 11 | m-011 | O-0901 | rejected | PAST_CUTOFF | 2026-10-30 is still EDT: cutoff 11:00 EDT = 15:00Z; sent 15:30Z |
| 12 | m-012 | O-0902 | accepted | | 2026-11-02 is EST: cutoff 11:00 EST = 16:00Z; sent 15:30Z is on time |
| 13 | m-013 | O-2003 | rejected | NO_ITEM_CAPACITY | Store 245 new schedule from 11-30 allows 10 items; 12 requested |
| 14 | m-014 | O-1008 | accepted | | Black Friday override (5 orders, 20 items) allows 15 items |
| 15 | m-015 | O-9999 | rejected | INVALID_MESSAGE | Unknown store 999 and quantity 0; no capacity touched |
| 16 | m-016 | O-1009 | rejected | NO_ORDER_CAPACITY, NO_ITEM_CAPACITY | LASTMILE shares the pool: orders full and 10 + 4 items exceeds 12 |

The table is generated by the acceptance test and checked against `specs/001-order-intake-service/spec.md`.

## Design notes

### Assumptions
- Orders are accepted whole or rejected whole; there is no partial acceptance.
- A shut-off adds `STORE_SHUT_OFF` and suppresses only `NO_ORDER_CAPACITY` and
  `NO_ITEM_CAPACITY` (zero capacity is implied). Other independent failures,
  including `CARRIER_UNAVAILABLE` and `PAST_CUTOFF`, are still listed. A zero-limit
  base day such as Sunday returns both capacity codes.
- "Late" means `sentAt` is after the cutoff instant on the ship date; at the cutoff second is on time, fractions of a second are ignored, and `sentAt` is used as "now". Cutoff is computed in the store's IANA zone, so daylight saving time is correct.
- A higher-version update replaces the earlier one: its old load is released before the capacity check; if the update is rejected the original accepted order and load stay. An update may move to another store or date (release and reserve happen atomically). An update for an unseen order is a create. Equal or lower versions are stale and ignored with no event.
- Cancellation is out of scope; an update is never a cancel.
- Duplicate `messageId` returns the original decision (including for invalid and rejected messages) with no recount and no second event. Processing order: parse, duplicate check, validate, stale check, decide.
- Invalid messages (missing or bad fields, unknown store or carrier, empty items, quantity not above zero, bad dates) are rejected with `INVALID_MESSAGE` plus all problem details, never touch capacity, and do not advance an order's version. Unreadable JSON or a message without `messageId` or `orderId` cannot be correlated, so it is logged and dead-lettered with no event.
- A carrier that exists but is not assigned to the store, or is blacked out, is `CARRIER_UNAVAILABLE` (not invalid); an unknown carrier code is invalid.
- Repeated SKU lines are summed. Carriers share one capacity pool per store and date. The staging deadline is reported by the API only; it does not reject orders.

### Questions for the product owner
1. Will cancellations ever arrive, and should they release capacity?
2. Should invalid messages use a separate `OrderInvalid` event instead of `OrderRejected` with `INVALID_MESSAGE`?
3. When an update fails, should OMS be told explicitly that the original order still stands? Should it be told when a stale message is ignored?
4. Should a known `messageId` with different content still return the original decision? (Assumed yes.)
5. Is a message at exactly the cutoff second on time? Should there be a grace period (for example 59 seconds late), and per carrier or per store? (Currently strict, no grace; the comparison lives in one place.)
6. Can an update really move an order to another store or date?

### Key design decisions and trade-offs
- **One atomic decision.** Duplicate check, capacity check, reservation, committed-load update, order state, saved decision and an outbox row are written in one SQLite `BEGIN IMMEDIATE` transaction, so concurrent messages are serialized and capacity can never be oversold. Cost: one writer at a time, which is fine for this scale.
- **Persistence: SQLite.** Real transactions and a unique key on `messageId`, no server to install. Rejected: an in-memory dictionary (loses data on restart, manual locking) and the Cosmos DB emulator (heavy setup for this size).
- **Events: transactional outbox with stable IDs.** A database commit and a publish cannot be one atomic step. The decision and an outbox row commit together; the event is published after the commit, and any unsent rows are retried when the host starts. Each event ID is a hash of message, order, version and outcome, and both local publishers ignore an ID they have already seen. Delivery is therefore at-least-once with harmless repeats; there is no exactly-once claim. Local output channels are an in-memory publisher and `decisions.jsonl`. Rejected: the Service Bus emulator (needs Docker and extra setup); swapping it in later changes one class.
- **Hosting: Azure Functions (isolated worker).** The assignment accepts a Function and it is the target runtime. Local intake is an HTTP trigger; production would be a Service Bus trigger. Rejected: a hosted `BackgroundService`. The read API is an HTTP-triggered function using the ASP.NET Core integration.
- **Thin host, tested core.** Rules sit in `Core` (resolver, cutoff, validator, decision engine) and processing in `Infrastructure`, so they are tested without a host. The acceptance test replays the supplied messages through the same parser and service that `POST /messages` uses.
- **Highest-risk tests:** shut-off beats override, effective-dated schedules, DST cutoffs (Oct 30 EDT versus Nov 2 EST), duplicate and stale handling, atomic moves between buckets, and a burst test whose committed load is cross-checked against the sum of accepted orders.
- **Scope cuts:** no Blazor page, no cancellation, no authentication beyond function keys, no extra endpoints.

### Azure target architecture (design only; nothing is deployed)
- **Messaging:** Azure Service Bus queue with sessions keyed by store and date and duplicate detection. It fits at-least-once delivery and serializes work per capacity bucket. Rejected: Event Hubs (built for streaming; no per-message settlement or sessions) and a sessionless consumer (weaker ordering).
- **Data store:** Azure SQL. It fits transactional capacity reservation with unique message keys, and moves between buckets are multi-row transactions. Rejected: Cosmos DB (multi-document atomic updates across counters and orders are harder and costlier).
- **Compute:** Azure Functions with a Service Bus trigger. It fits bursty, trigger-driven, low-volume intake with little hosting to run. Rejected: Container Apps, AKS or a VM (always-on hosting and more operations for a small service).
- **Publishing decisions:** the same outbox table plus a publisher that sends to a Service Bus topic. It guarantees "decision saved means event published". Rejected: publishing directly inside the transaction or after commit (the event can be lost or sent for a decision that was rolled back).
- **Read API:** HTTP-triggered function reading Azure SQL. Production notes: structured logs with message and order IDs as correlation keys (Application Insights), alerts on dead-letter count and on outbox rows left pending, and SQLite replaced by Azure SQL when more than one instance runs. Concurrency in production relies on per-bucket session ordering plus conditional SQL updates, instead of SQLite's single writer.

## AI usage

Built spec-first with Spec Kit and GitHub Copilot in VS Code, with Claude used in chat for requirements analysis and review. Artifacts:

- [`.github/copilot-instructions.md`](.github/copilot-instructions.md) and [`.github/instructions/csharp.instructions.md`](.github/instructions/csharp.instructions.md): context for Copilot
- [`.specify/`](.specify) and [`specs/001-order-intake-service/`](specs/001-order-intake-service): constitution, spec, plan, tasks and checklists
- [`docs/ai-notes.md`](docs/ai-notes.md): where AI helped, where it was wrong, and how it was verified
- [`docs/key-prompts.md`](docs/key-prompts.md): the key prompts

## Repository layout

```
src/Core            rules: configuration, capacity resolver, cutoff, validator, decision engine, events
src/Infrastructure  SQLite, parser, processing transaction, outbox, publishers
src/Functions       Azure Functions host: POST /messages, GET /stores/{storeId}/capacity/{date}
tests/              Core.Tests, Infrastructure.Tests, Functions.Tests
data/               capacity-config.json, order-messages.json (supplied, unchanged)
specs/              Spec Kit spec, plan, tasks, checklists
docs/               assessment instructions, AI notes, key prompts, Postman collection, requests.http
```

## Final verification

Run on `main` from a fresh clone: `dotnet build StoreOrderIntake.sln` and `dotnet test StoreOrderIntake.sln`.

Result: `dotnet build -warnaserror` succeeded with 0 warnings and `dotnet test` passed 94 of 94 tests (38 Core, 42 Infrastructure, 14 Functions) on 2026-12-21.