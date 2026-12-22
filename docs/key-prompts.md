# Key prompts

These are the main Spec Kit prompts, in the order I ran them in GitHub Copilot Chat in VS Code. They are the high-level prompts only. Many smaller prompts were also used along the way: bug-fix prompts after code review, diagnostic prompts, and short follow-ups. A few representative fix prompts are in section 8, and `ai-notes.md` describes what review caught and how.

Each implement run covered one phase and stopped so I could review and commit before the next. Every AI-generated phase was committed as written. Any fix went in as a separate commit, so the history shows what the AI produced and what review changed.

## 1. Constitution (`/speckit.constitution`)

```
/speckit.constitution Create principles for a Store Order Intake Service built in .NET 10 and C#, as a time-boxed take-home assessment. The service decides whether to accept or reject each order from an upstream Order Management System (OMS), saves the decision, tracks committed load per store and ship date, and publishes OrderAccepted or OrderRejected events.

Principles:

Small and correct beats big and unfinished. Build only what the requirements ask. No UI, no cancellation, no extra features.
Correctness of business rules comes first. Capacity resolves in this order: shut-off (capacity zero, beats everything), then date override, then the latest base schedule on or before the date. Capacity is per store and ship date, shared across carriers.
Every rejection lists all failing reasons using only these codes: NO_ORDER_CAPACITY, NO_ITEM_CAPACITY, CARRIER_UNAVAILABLE, PAST_CUTOFF, STORE_SHUT_OFF, plus INVALID_MESSAGE for malformed input. A shut-off rejection includes STORE_SHUT_OFF without the two capacity codes; applicable carrier and cutoff failures are still listed.
Time zones are handled with real time zone data for each store, never fixed offsets, so daylight saving is correct. Cutoff is pickup start minus fulfillment buffer in the store's local time on the ship date, and sentAt is used as "now".
Messages are at least once: duplicates are ignored by returning the original decision, stale versions are ignored, and an update for an unseen order is treated as a create at that version. Orders are accepted whole or rejected whole.
Concurrency safety: checking capacity, reserving the slot, updating the committed load (orders and items) for that store and ship date, and saving the order with its decision must happen as one atomic step. Either everything is saved or nothing is, so two orders can never take the last slot and the committed totals always match the accepted orders. When an update changes an accepted order, the committed load is adjusted by the difference in the same atomic step. Publishing the decision event is saved in that same step (outbox style) so a decision is never saved without its event, or the reverse.
Invalid messages never touch capacity. They are logged and reported as OrderRejected with INVALID_MESSAGE and details. Unreadable JSON or a missing messageId or orderId is logged and dead-lettered with no event.
Test-first on high-risk rules: shut-off precedence, overrides, effective-dated schedules, daylight saving cutoffs, blackout dates, duplicates, stale updates, and concurrency. Include a burst test where 30 to 40 messages for the same store and ship date arrive continuously and are processed concurrently: the number of accepted orders and items must never exceed the resolved capacity, the committed load must equal the sum of the accepted orders, every message must get exactly one decision, and duplicates in the burst must not be double counted. The expected outcome of every message in data/order-messages.json is also an acceptance test. A task is not done until all tests pass.
Simplicity and readability: plain code, clear names, short comments explaining the why. Persistence is SQLite. Decision events go through an interface with an in-memory bus and a JSON-lines file output, so Azure Service Bus could replace it later.
Every assumption and open question for the product owner is written down for the README.
```

Result: `.specify/memory/constitution.md` (v1.0.1, after clarifications to rejection reasons, duplicate versus stale handling, and failed-update behavior).

## 2. Specify (`/speckit.specify`)

```
/speckit.specify Build a Store Order Intake Service for a retailer that fulfills online orders from stores. An upstream Order Management System (OMS) promises delivery dates and routes each order to a store and carrier. Capacity can change before the order arrives (a store shut off for weather, or another order taking the last slot). This service makes the final accept or reject decision for each order, saves it, keeps an accurate committed load per store and ship date, and tells OMS the result so rejected orders can be re-routed quickly.

INPUT
Messages arrive from OMS in arrival order as OrderCreated or OrderUpdated. Each has messageId, type, orderId, version, sentAt (UTC), and a payload with storeId, carrier, shipDate, and items (sku and qty). Sample data is in data/order-messages.json and rules data is in data/capacity-config.json. Delivery is at least once: messages can be duplicated, arrive out of order, and be processed concurrently. Use each message's sentAt as "now" so results are deterministic.

CAPACITY
Capacity is per store and ship date, shared across all carriers, with two limits: maxOrders and maxItems (items is the sum of quantities).
Resolve capacity for a date in this order: (1) a shut-off sets capacity to zero and wins over everything; (2) otherwise a date override replaces the base values; (3) otherwise use the base schedule with the latest effectiveFrom on or before the date, by weekday.
Committed load (accepted orders and items) is tracked per store and date and must always match the accepted orders.

CARRIER RULES
The carrier must be assigned to the store and the ship date must not be one of the carrier's blackout dates, otherwise the failure is CARRIER_UNAVAILABLE.
Order cutoff = pickup window start minus fulfillmentBufferMinutes, in the store's local time zone on the ship date. An order with sentAt after the cutoff fails with PAST_CUTOFF. A message sent exactly at the cutoff minute is on time. Sending on an earlier day is always on time.
Staging deadline = pickup window start minus stagingBufferMinutes.
Daylight saving changes must be handled correctly using each store's real time zone.

DECISIONS
Every order is accepted whole or rejected whole. No partial acceptance.
A rejection lists every failing reason using only: NO_ORDER_CAPACITY, NO_ITEM_CAPACITY, CARRIER_UNAVAILABLE, PAST_CUTOFF, STORE_SHUT_OFF, INVALID_MESSAGE.
If the store is shut off for the date, the rejection includes STORE_SHUT_OFF and never the two capacity codes. Other independent failures (carrier, cutoff) are still listed.
Each decision is saved and published as OrderAccepted or OrderRejected, including the reasons.

INVALID MESSAGES
Invalid if any of these is true: messageId, orderId, or storeId missing or empty; type not OrderCreated or OrderUpdated; version missing or less than 1; sentAt or shipDate missing or not a valid date; the store is not in the configuration; carrier missing or a carrier code that does not exist in the configuration; items missing or empty; any item with a missing sku or a quantity that is zero, negative, or not a whole number.
Report all problems found, not only the first. Invalid messages never change capacity or committed load. They are logged and published as OrderRejected with INVALID_MESSAGE and details.
A carrier that exists but is not assigned to the store is not invalid; it is CARRIER_UNAVAILABLE.
Unreadable JSON, or a message missing messageId or orderId, is logged and dead-lettered with no event, because it cannot be correlated.

DUPLICATES, UPDATES, ORDERING
A messageId already processed is a duplicate: return the original decision, do not change committed load, and do not publish a second event.
For the same orderId, a version equal to or lower than the latest processed version is stale and ignored.
An OrderUpdated for an order never seen is treated as a create at that version.
A higher-version update to an accepted order is checked against capacity with the old quantity released. If it passes, committed load is adjusted by the difference. If it fails, the update is rejected and the original accepted order and its load stay unchanged.
Cancellation is out of scope. An update is never treated as a cancel.
Concurrent messages must never exceed capacity: a burst of 30 to 40 messages for one store and ship date must produce accepted totals within the limits, exactly one decision per message, and no double counting of duplicates.

READ API
GET /stores/{storeId}/capacity/{date} returns: the resolved maxOrders and maxItems; the source (base, override, or shut-off); committed orders and items; remaining orders and items; and for each carrier assigned to the store, the order cutoff and staging deadline in both store local time and UTC. Unknown store returns not found.

EXPECTED OUTCOMES for data/order-messages.json, processed in file order:

m-001 O-1001 (store 101, 4 items, Nov 23): accepted.
m-001 again: duplicate, original decision returned, no new event.
m-003 O-1003 v2 (5 items) arrives before its create: treated as a create, accepted.
m-004 O-1003 v1: stale, ignored.
m-005 O-1004: accepted (3 orders, 10 items now on Nov 23).
m-006 O-1005: rejected NO_ORDER_CAPACITY.
m-007 O-1006 (Nov 24, sent 11:30 local, cutoff 11:00): rejected PAST_CUTOFF.
m-008 O-2001 (store 245, Nov 24, ice storm): rejected STORE_SHUT_OFF only.
m-009 O-2002 (store 245, Nov 25, sent 10:30 local): accepted.
m-010 O-1007 (Nov 26, PARCEL blackout): rejected CARRIER_UNAVAILABLE.
m-011 O-0901 (Oct 30, sent 11:30 EDT): rejected PAST_CUTOFF.
m-012 O-0902 (Nov 2, sent 10:30 EST): accepted.
m-013 O-2003 (store 245, Nov 30, 12 items, new limit of 10): rejected NO_ITEM_CAPACITY.
m-014 O-1008 (Nov 27, 15 items, override allows 20): accepted.
m-015 O-9999 (unknown store 999, quantity 0): rejected INVALID_MESSAGE with both problems listed.
m-016 O-1009 (LASTMILE, 4 items, Nov 23): rejected NO_ORDER_CAPACITY and NO_ITEM_CAPACITY.
```

Result: `specs/001-order-intake-service/spec.md`. The expected-outcomes table became the acceptance test.

## 3. Clarify (`/speckit.clarify`)

```
/speckit.clarify Review specs/001-order-intake-service/spec.md for ambiguities. Context: this is a time-boxed .NET 10 assessment with a 3 to 4 hour guideline. Prioritize questions that would change test outcomes or data design. Do not ask about technology choices (those belong in /speckit.plan), cancellation, authentication, or UI, which are explicitly out of scope. Ask one question at a time and give me your recommended answer with each so I can accept or override it.
```

Answers I chose, recorded in the spec's Clarifications section:

- Same SKU on more than one line: sum the quantities and store one combined SKU quantity.
- Should an invalid message advance an order's version watermark: no. Invalid messages do not advance it. Valid messages rejected for business reasons do.

## 4. Plan (`/speckit.plan`)

```
/speckit.plan Technical plan for the Store Order Intake Service, a time-boxed .NET 10 / C# assessment. Follow the project constitution and the clarified spec.

SOLUTION LAYOUT (keep it small)
Existing solution: src/Core (domain and rules, no I/O) and tests/Core.Tests (xUnit). Add src/Infrastructure (SQLite persistence, outbox, event publisher) and src/Functions (Azure Functions isolated worker, .NET 10, ASP.NET Core integration for HTTP triggers). Add tests for infrastructure and the functions. Sample data stays in data/.
Use Microsoft.Azure.Functions.Worker 2.50.0 or later and Worker.Sdk 2.0.5 or later. Commit a local.settings.sample.json and git-ignore local.settings.json.
The Functions project is a thin host: it parses input, calls the processing service in Infrastructure/Core, and returns results. No business rules live in the functions.
No UI, no cancellation, no authentication, no real Azure resources.

CORE RULES (pure code, easy to unit test)
Config loader for data/capacity-config.json (already exists).
Capacity resolver: shut-off, then date override, then latest base schedule on or before the date by weekday (already exists, extend as needed).
Validator that returns every problem found, using the spec's validation list.
Carrier and cutoff calculator using TimeZoneInfo with the store's IANA time zone (never fixed offsets). Keep the cutoff comparison in ONE method, comparing sentAt to the cutoff with fractional seconds ignored, taking an optional grace period setting that defaults to zero (future product owner question, do not enable now).
Decision engine: runs all checks, collects every failing reason code, applies the shut-off rule (STORE_SHUT_OFF replaces the two capacity codes, carrier and cutoff failures still listed).
Order lines with the same SKU are summed.

PERSISTENCE (SQLite via Microsoft.Data.Sqlite)
Tables: processed messages (messageId unique, saved decision), orders (orderId, latest accepted state, latest processed version), committed load (storeId, shipDate, orders, items), decisions, and an outbox of events to publish.
One database transaction per message covers: duplicate check, stale check, capacity check, reserve, committed-load update (including release on the original store/date for updates that move an order), saving the decision, and the outbox row. Use an immediate write transaction so concurrent invocations serialize and can never overbook. Roll back everything on failure.
Processing order: parse, duplicate messageId, validate, stale version check, decide. Invalid messages save their messageId and decision but do not advance the order's version.
The database file is created at startup and is git-ignored. Note in the plan that SQLite fits a single function host; production uses Azure SQL.

FUNCTIONS (isolated worker)
ProcessOrderMessage: HTTP trigger, POST /api/messages, accepts one OMS message as JSON and returns the decision. This stands in for the production Service Bus queue trigger, which is documented in the plan but not built.
ReplayMessages: HTTP trigger, POST /api/replay, reads data/order-messages.json in file order and returns every outcome, so the README outcome table can be produced from real output.
GetCapacity: HTTP trigger, GET /api/stores/{storeId}/capacity/{date}. Returns resolved limits and source, committed and remaining orders and items, and each assigned carrier's cutoff and staging deadline in local time and UTC plus a blackedOut flag. Unknown store returns 404, malformed date returns 400.
Unreadable JSON or messages missing messageId or orderId are logged and written to a dead-letter file with no event.

EVENTS
Decision events (OrderAccepted, OrderRejected with reason codes and validation details) go through an IEventPublisher interface with two implementations: an in-memory bus and a JSON-lines file (decisions.jsonl). Events are first written to the outbox in the same transaction, then drained and published after commit and again at startup, so a decision is never saved without its event and no event is published twice. Azure Service Bus is documented as the production alternative but not built.

TESTING
Unit tests for the resolver, validator, cutoff and daylight saving (Oct 30 EDT and Nov 2 EST cases), and decision engine.
An acceptance test that runs all 16 messages in order through the processing service and asserts every outcome in the spec table.
Duplicate, stale, update-accept, update-reject, and update-moves-store/date tests.
A concurrency burst test calling the processing service directly: 30 to 40 messages for one store/date processed concurrently, asserting limits are never exceeded, committed load equals accepted orders, one decision per message, and duplicates are not double counted.
Function tests for the capacity endpoint (200, 404, 400, blackedOut).

DELIVERABLE EXTRAS
Add research.md, data-model.md and quickstart.md as the plan template requires. The quickstart must say how to start the function host (func start) and how to run tests.
Include a short Azure target architecture note (Service Bus queue with sessions and Functions trigger, Azure SQL, Container Apps or Functions, outbox publishing) with one rejected alternative each, for the README.
```

Result: `plan.md`, `research.md`, `data-model.md`, `contracts/http-api.md`, `quickstart.md`. The `/api/replay` endpoint and the `/api` route prefix in this prompt were later removed (see section 7).

## 5. Checklist (`/speckit.checklist`)

```
/speckit.checklist Generate a requirements-quality checklist for the concurrency, idempotency, time-zone cutoff and update-handling requirements in the spec and plan. Focus on whether they are complete, unambiguous and testable. Do not add new features.
```

Result: `checklists/concurrency-idempotency.md` (44 items). I reviewed it by hand and ticked items individually rather than in bulk.

## 6. Tasks (`/speckit.tasks`)

```
/speckit.tasks Break the plan into small ordered tasks grouped by user story, in this order: Phase 1 Setup, Phase 2 Foundation, then User Story 1, User Story 2, User Story 3, then Polish.

Setup: create the solution and the three source and three test projects, and prove dotnet build and dotnet test run.
Foundation: Core config models and loader, capacity resolver, SQLite schema and startup, time-zone helper.
User Story 1: validator, cutoff calculator (one comparison method, grace period defaults to zero), decision engine, transactional reservation with committed load, outbox with idempotent in-memory and JSON-lines publishers.
User Story 2: duplicate messageId handling, stale versions, updates (accept, reject, move store or date), the acceptance test for all 16 sample messages, and the 30 to 40 message concurrency burst test.
User Story 3: Azure Functions isolated host with POST /api/messages, POST /api/replay and GET /api/stores/{storeId}/capacity/{date}, resolving the data folder path robustly so replay works from src/Functions, plus function tests for 200, 404, 400 and the blackedOut flag.
Polish: produce the README outcome table from the replay output, finish the README sections, and run all tests.

Each task must include its own tests and be small enough to be one git commit. End each user story with a checkpoint that states what to run to prove it works.
```

## 7. Analyze (`/speckit.analyze`) and the fixes that followed

```
/speckit.analyze Analyze spec.md, plan.md, tasks.md and the checklist against the constitution for inconsistencies, gaps and duplicate or conflicting requirements. Pay special attention to: (1) every functional requirement and sample message outcome being covered by at least one task, (2) the processing order (parse, duplicate messageId, validate, stale, decide) being consistent everywhere, (3) the shut-off rule (STORE_SHUT_OFF without the two capacity codes, carrier and cutoff failures still listed), (4) update handling including moves between store/date, (5) atomic transaction and outbox requirements, and (6) anything in the tasks that adds scope the spec excludes (UI, cancellation, authentication, deployed Azure resources). Report findings by severity and do not modify any files.
```

The analysis was read-only. I reviewed its findings and then gave this follow-up to apply the decisions. It removed the extra replay endpoint and the `/api` route prefix (both outside the assignment), and tightened the atomic-commit and logging requirements:

```
Apply these changes across specs/001-order-intake-service without changing anything else:

Remove the POST /api/replay endpoint everywhere (plan.md, tasks.md, quickstart.md, contracts/http-api.md). Mark T025 as removed but keep the task ID (do not renumber). Keep batch parsing in the shared Infrastructure parser so tests can read data/order-messages.json. In T021, make the 16-message acceptance test also print and write a markdown table of every message outcome to the test output. Change T027 to build the README outcome table from that acceptance test output instead of replay.
FR-013 in spec.md: say the decision, accepted-order state, committed-load change and the outbox record are committed atomically, and that external publication happens after commit and is retryable and idempotent.
In T016 and T024 add test assertions that correlatable invalid messages and uncorrelatable dead letters are logged (a simple fake logger) and that the dead-letter entry exists.
Do not add any DST gap/overlap assumption to spec.md. In checklists/concurrency-idempotency.md tick CHK026 and replace its note with: "Not applicable: pickup windows fall during store hours and clock changes occur overnight, so a pickup time in a DST gap or overlap cannot occur. DST correctness for real store time zones is covered by FR-011 and the EDT/EST examples."
Set the Functions HTTP route prefix to empty in host.json so the external routes are exactly POST /messages and GET /stores/{storeId}/capacity/{date}. Update plan.md, tasks.md (T023, T024, T026), quickstart.md and the contract, and add a T026 test that calls the exact route GET /stores/101/capacity/2026-11-23.
```

## 8. Implementation (`/speckit.implement`), one phase at a time

Each run stopped after its tasks so I could review before committing.

**Phase 1, setup:**
```
/speckit.implement Implement only Phase 1 Setup, tasks T001 to T004. Do one task at a time, run the verification command for each, and stop after T004 with a short summary of what was created and the dotnet build and dotnet test results. Do not start Phase 2.
```

**Phase 2, foundation:**
```
/speckit.implement Implement only Phase 2 Foundation, tasks T005 to T008. Do one task at a time, run each verification command, and stop after T008 with a short summary and the dotnet test results. Do not start User Story 1.
```

**User story 1, decisions:**
```
/speckit.implement Implement only Phase 3 User Story 1, tasks T009 to T016. Do one task at a time and run each verification command. For T016, do the shared parser first, then the processing service, and report after each. Stop after T016 with a short summary and the dotnet test results. Do not start User Story 2.
```

**User story 2, retries and updates:**
```
/speckit.implement Implement only Phase 4 User Story 2, tasks T017 to T022. Do one task at a time and run each verification command. Required behaviors: an accepted order's higher-version update first releases its old load at the original store and date before evaluating, and if the update fails the original accepted order and its load stay unchanged; moving an order to a different store or date releases and reserves atomically; stale versions are ignored with no event; duplicates return the original decision with no second event or recount. Stop after T022 with a short summary and dotnet test results. Do not start User Story 3.
```

**User story 3, HTTP host and read API:**
```
/speckit.implement Implement only Phase 5 User Story 3, tasks T023, T024 and T026 (T025 is removed, skip it). Do one task at a time and run each verification command. Routes must be exactly POST /messages and GET /stores/{storeId}/capacity/{date} with no /api prefix. Stop after T026 with a short summary and dotnet test results. Do not start the Polish phase.
```

## 9. Bug-fix and follow-up prompts (representative examples)

The prompts above are the planned ones. During review I also ran many shorter prompts: fix prompts after reading the generated code against the written rules, and diagnostic prompts when something looked wrong. I did not keep every one verbatim, so these two are representative of the pattern, not exact copies.

**Fixes after reviewing user story 1.** All tests were green, but reading the code against the rules found three bugs:
```
Fix three issues found in review, then stop and report with dotnet test results. Do not start User Story 2.
1. OrderDecisionEngine: when the store is shut off, add STORE_SHUT_OFF and suppress NO_ORDER_CAPACITY and NO_ITEM_CAPACITY, but still evaluate carrier and cutoff failures. Add tests for shut-off combined with past cutoff, carrier blackout, and both together; none should include capacity codes.
2. OrderMessageValidator: treat a missing or default shipDate and a missing or default sentAt as INVALID_MESSAGE with a detail message. Add tests.
3. OrderMessageParser/OrderProcessingService: if messageId and orderId are readable but another field cannot be parsed (bad date, non-numeric qty, wrong type), do not dead-letter it. Produce a correlatable rejection: INVALID_MESSAGE decision saved by messageId, outbox row, and OrderRejected event with validation details. Dead-letter only inputs with no usable messageId and orderId. Add a test.
```

**Diagnosing a time zone display problem.** A manual test seemed to show the wrong local time, so I asked for evidence before any fix. The diagnostic showed the service was correct and PowerShell's `ConvertTo-Json` had re-serialized the timestamps in the machine's time zone:
```
Manual test against the real Functions host still returns local "2026-11-23T10:00:00-06:00" for store 101 (America/Detroit), while utc is correct. dotnet test passes the exact-string tests, so the running host differs from the tests. Find why. First add a temporary Information log that prints, for each carrier, the TimeZoneInfo.Id, BaseUtcOffset, GetUtcOffset(cutoff) and the formatted local string, and tell me what it prints. Do not guess a fix before we see the output. Then fix the root cause and remove the diagnostic.
```

Other follow-ups in the same spirit covered a polish pass on the README and run instructions, the Postman collection and `requests.http`, and the AI notes. See [`ai-notes.md`](ai-notes.md) for what review caught and how it was verified.
