---
description: "Task list for the Store Order Intake Service"
---

# Tasks: Store Order Intake Service

**Input**: Design documents from `specs/001-order-intake-service/`

**Prerequisites**: `plan.md`, `spec.md`, `data-model.md`, `research.md`, `contracts/http-api.md`, `quickstart.md`, and `.specify/memory/constitution.md`

**Organization**: Tasks are grouped by user story and ordered by the requested implementation sequence. The repository currently has no solution, C# source projects, test projects, or `tests/` tree; Phase 1 establishes them rather than assuming they exist.

**Tests**: Tests are included throughout because the specification, constitution, and request explicitly require them. Each task names its focused test file(s) and a verification command; each task is scoped as one commit-sized deliverable.

## Format

Every task follows `- [ ] [TaskID] [P?] [Story?] Description with file path`.

- **[P]**: Independent task touching separate files with no unfinished prerequisite.
- **[Story]**: Story phase label (`[US1]`, `[US2]`, or `[US3]`); omitted for setup, foundation, and polish.
- File paths are repository-relative and name implementation and test scope.

## Phase 1: Setup

**Purpose**: Establish the absent solution and all three production/test project pairs; prove the .NET CLI can build and test them.

- [x] T001 Create `StoreOrderIntake.sln`, `src/Core/Core.csproj`, and `tests/Core.Tests/Core.Tests.csproj` targeting .NET 10; configure xUnit/test SDK packages, add a Core test smoke case in `tests/Core.Tests/ProjectSmokeTests.cs`, and verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [x] T002 Create `src/Infrastructure/Infrastructure.csproj` and `tests/Infrastructure.Tests/Infrastructure.Tests.csproj`, reference Core, configure xUnit/test SDK packages, and add a passing smoke test in `tests/Infrastructure.Tests/ProjectSmokeTests.cs`; verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [x] T003 Create `src/Functions/Functions.csproj` as a .NET 10 isolated-worker project with the planned Worker, Worker.Sdk, and ASP.NET Core HTTP integration dependencies, plus `tests/Functions.Tests/Functions.Tests.csproj` referencing the required projects and configured with xUnit/test SDK packages; add committed `src/Functions/local.settings.sample.json`, ignore `local.settings.json` in `.gitignore`, add a passing host/project smoke test in `tests/Functions.Tests/ProjectSmokeTests.cs`, and verify with `dotnet test tests/Functions.Tests/Functions.Tests.csproj`.
- [x] T004 Add all six projects to `StoreOrderIntake.sln`, confirm their presence with `dotnet sln StoreOrderIntake.sln list`, and prove the root commands succeed with `dotnet build` and `dotnet test` (fix only setup/project configuration required for those commands).

**Checkpoint**: Solution and all three source plus three test projects exist; from repository root, `dotnet build` and `dotnet test` both complete successfully.

---

## Phase 2: Foundation

**Purpose**: Implement shared configuration, capacity, time-zone, and SQLite startup prerequisites before story work.

- [x] T005 [P] Implement capacity/carrier/store configuration models and the startup JSON loader in `src/Core/Configuration/CapacityConfiguration.cs` and `src/Core/Configuration/CapacityConfigurationLoader.cs`; cover valid input and malformed/missing configuration in `tests/Core.Tests/Configuration/CapacityConfigurationLoaderTests.cs`. Honor canonical definitions in `data-model.md`: `Store configuration.storeId`, `Store configuration.timeZone`, `Store configuration.carriers`, `Store configuration.baseSchedules`, `Store configuration.overrides`, `Store configuration.shutOffs`; `Carrier configuration.carrierCode`, `Carrier configuration.pickupWindow.start`, `Carrier configuration.pickupWindow.end`, `Carrier configuration.fulfillmentBufferMinutes`, `Carrier configuration.stagingBufferMinutes`, `Carrier configuration.blackoutDates`. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [x] T006 [P] Implement configured IANA-zone lookup and local-wall-time/UTC conversion helpers in `src/Core/Time/StoreTimeZone.cs`; test configured-zone conversion and the specified Detroit October EDT / November EST cases in `tests/Core.Tests/Time/StoreTimeZoneTests.cs`. Use configured zone data, not machine-local or fixed offsets. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [x] T007 Implement shut-off, date-override, latest-effective-base-schedule, and weekday capacity resolution in `src/Core/Capacity/CapacityResolver.cs`; cover precedence, zero-capacity base days, and unknown stores in `tests/Core.Tests/Capacity/CapacityResolverTests.cs`. The result fields follow `data-model.md` `Resolution result.storeId`, `Resolution result.shipDate`, `Resolution result.maxOrders`, `Resolution result.maxItems`, and `Resolution result.source`. Depends on T005. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [x] T008 [P] Implement SQLite connection setup, ignored database path handling, schema creation for processed messages, orders, committed load, decisions, and outbox, bounded busy timeout, and host-startup initialization in `src/Infrastructure/Database/SqliteDatabase.cs` and `src/Infrastructure/Database/Schema.sql`; add the database file path to `.gitignore` and test schema constraints, startup idempotence, and database initialization in `tests/Infrastructure.Tests/Database/SqliteDatabaseTests.cs`. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.

**Checkpoint**: Shared prerequisites are ready; run `dotnet test tests/Core.Tests/Core.Tests.csproj` and `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.

---

## User Story 1: Decide and reserve an order (Priority: P1)

**Goal**: Validate and evaluate complete orders, atomically reserve capacity and persist decisions, then publish idempotent decision events.

**Independent Test**: Submit valid and invalid orders against configured capacity and carrier rules; verify all applicable reasons, persisted decision/event, and exact committed load.

- [ ] T009 [P] [US1] Implement aggregate validation of identifiers, type, positive version, UTC `sentAt`, ship date, configured store/carrier, SKU, and positive quantities in `src/Core/Validation/OrderMessageValidator.cs`; test all discovered errors, configured-but-unassigned carrier handling, and repeated-SKU normalization in `tests/Core.Tests/Validation/OrderMessageValidatorTests.cs`. Cite canonical constraints from `data-model.md`: `OMS message.messageId`, `OMS message.type`, `OMS message.orderId`, `OMS message.version`, `OMS message.sentAt`, `OMS message.payload.storeId`, `OMS message.payload.carrier`, `OMS message.payload.shipDate`, `OMS message.payload.items`, `OMS message.payload.items.sku`, and `OMS message.payload.items.qty`. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [ ] T010 [P] [US1] Implement cutoff and staging-deadline calculation in `src/Core/Time/CutoffCalculator.cs`, with exactly one shared cutoff comparison method that truncates fractional seconds and an optional grace parameter defaulting to zero; test at/before/after boundaries, earlier-day messages, zero grace, and DST behavior in `tests/Core.Tests/Time/CutoffCalculatorTests.cs`. Cite `data-model.md` `Carrier configuration.pickupWindow.start`, `Carrier configuration.fulfillmentBufferMinutes`, and `Carrier configuration.stagingBufferMinutes`. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [ ] T011 [US1] Implement the decision engine in `src/Core/Decisions/OrderDecisionEngine.cs`; test independent failure aggregation, both capacity reasons, shut-off suppression of capacity reasons, and continued carrier/cutoff reporting in `tests/Core.Tests/Decisions/OrderDecisionEngineTests.cs`. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [ ] T012 [P] [US1] Define decision-event types, stable event identity, and `IEventPublisher` in `src/Core/Events/DecisionEvent.cs` and `src/Core/Events/IEventPublisher.cs`; test accepted/rejected event serialization and stable identity in `tests/Core.Tests/Events/DecisionEventTests.cs`. Cite `data-model.md` `Decision.decisionId`, `Decision.messageId`, `Decision.orderId`, `Decision.evaluatedVersion`, `Decision.outcome`, `Decision.reasonCodes`, `Decision.validationDetails`, and `Decision.createdAt`. Verify with `dotnet test tests/Core.Tests/Core.Tests.csproj`.
- [ ] T013 [US1] Implement an event-ID-deduplicating in-memory publisher in `src/Infrastructure/Events/InMemoryEventPublisher.cs`; test first publish, repeated publish suppression, and distinct event IDs in `tests/Infrastructure.Tests/Events/InMemoryEventPublisherTests.cs`. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T014 [P] [US1] Implement the idempotent JSON-lines publisher in `src/Infrastructure/Events/JsonLinesEventPublisher.cs`, writing `decisions.jsonl` only once per stable event ID; test append, restart/retry deduplication, and independent IDs in `tests/Infrastructure.Tests/Events/JsonLinesEventPublisherTests.cs`. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T015 [US1] Implement SQLite outbox insertion, pending-row retrieval, post-commit and startup draining, and delivered marking after publisher acknowledgement in `src/Infrastructure/Outbox/OutboxRepository.cs` and `src/Infrastructure/Outbox/OutboxDispatcher.cs`; test pending/retry/acknowledgement behavior in `tests/Infrastructure.Tests/Outbox/OutboxDispatcherTests.cs`. Cite canonical fields in `data-model.md`: `Outbox event.eventId`, `Outbox event.decision`, `Outbox event.eventType`, `Outbox event.serializedEvent`, `Outbox event.deliveryStatus`, `Outbox event.attemptMetadata`. Depends on T008, T012, and T013. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T016 [US1] Implement the shared Infrastructure JSON parser for single messages and ordered fixture batches in `src/Infrastructure/Processing/OrderMessageParser.cs`, plus the message-processing transaction for new decisions and accepted-order reservation in `src/Infrastructure/Processing/OrderProcessingService.cs`; unreadable or uncorrelatable input is logged and written to the dead-letter file without an event. Hold an immediate SQLite write transaction across evaluation, accepted state, committed order/item totals, decision, and outbox insertion, rolling back all writes on failure. Save every correlatable decision, including invalid and rejected decisions, against its `messageId`. Test accept/reject, correlatable invalid decisions/details without load change, messageId persistence, fake-logger verification for invalid-message logging, limits, committed-load reconciliation, and rollback in `tests/Infrastructure.Tests/Processing/OrderProcessingServiceTests.cs`. Cite `data-model.md` `Order state.acceptedVersion`, `Order state.acceptedPayload`, `Committed load.storeId`, `Committed load.shipDate`, `Committed load.orders`, and `Committed load.items`. Depends on T007, T008, T009, T011, and T015. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.

**Checkpoint**: User Story 1 is independently testable; run `dotnet test tests/Core.Tests/Core.Tests.csproj` and `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.

---

## User Story 2: Safely process retries and order changes (Priority: P1)

**Goal**: Preserve versioned accepted state across duplicate, stale, rejected, moved, and concurrent messages without double-counting or overbooking.

**Independent Test**: Replay duplicates and out-of-order versions, exercise accepted/rejected updates (including store/date moves), process all fixture messages, and run a 30–40-message concurrency burst; reconcile committed totals against accepted state.

- [ ] T017 [US2] Add duplicate-`messageId` lookup before validation to `src/Infrastructure/Processing/OrderProcessingService.cs`; return the original decision (including invalid/rejected outcomes) without new state, load, or event. Test repeated valid, rejected, and invalid IDs in `tests/Infrastructure.Tests/Processing/DuplicateMessageTests.cs`, citing `data-model.md` `ProcessedMessage.messageId` and `ProcessedMessage.originalDecision`. Depends on T016. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T018 [US2] Add stale-version detection and the separate latest-processed watermark in `src/Infrastructure/Processing/OrderProcessingService.cs`; test equal/lower versions, valid business rejection advancing the watermark, invalid input not advancing it, and repeated stale delivery producing no event in `tests/Infrastructure.Tests/Processing/OrderVersionTests.cs`. Cite `data-model.md` `Order state.latestProcessedVersion`, `Order state.acceptedVersion`, and `Order state.acceptedPayload`. Depends on T017. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T019 [US2] Implement same-bucket higher-version updates (including unseen updates treated as creates and existing-order `OrderCreated` messages following update version rules) in `src/Infrastructure/Processing/OrderProcessingService.cs`; release prior accepted load for candidate evaluation, commit replacement only on acceptance, and preserve the original accepted state/load after rejection. Test unseen, accepted replacement, rejected replacement, `OrderCreated` version handling, and prior-rejection recovery in `tests/Infrastructure.Tests/Processing/OrderUpdateTests.cs`. Depends on T018. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T020 [US2] Implement accepted updates that move an order between store/date buckets in `src/Infrastructure/Processing/OrderProcessingService.cs`; atomically evaluate released old-bucket load plus candidate new-bucket load and leave both buckets unchanged on rejection. Test store move, date move, move rejection, and exact aggregate reconciliation in `tests/Infrastructure.Tests/Processing/OrderMoveTests.cs`. Depends on T019. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T021 [P] [US2] Add the ordered 16-entry acceptance test for `data/order-messages.json` in `tests/Infrastructure.Tests/Acceptance/OrderMessageSequenceTests.cs`, reading the fixture through the shared Infrastructure parser from T016; assert every result in the spec table, including duplicate m-001, stale m-004, invalid details, and EDT/EST examples. Format all 16 outcomes as a Markdown table, print it through test output, and write it to `tests/Infrastructure.Tests/TestResults/order-message-outcomes.md`. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.
- [ ] T022 [P] [US2] Add direct processing-service concurrency tests in `tests/Infrastructure.Tests/Concurrency/OrderProcessingConcurrencyTests.cs` using a temporary file-based SQLite database (not an in-memory database): run a 30–40-message same-store/date burst with retries and assert capacity bounds, exact committed-load reconciliation, one decision/event per new correlatable non-stale message, and no duplicate load/event; also process two accepted higher versions of the same order concurrently and assert only the version-rule-selected state contributes to load. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj`.

**Checkpoint**: User Stories 1 and 2 work independently; run `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj` and `dotnet test tests/Core.Tests/Core.Tests.csproj`.

---

## User Story 3: Inspect store/date capacity (Priority: P2)

**Goal**: Expose the processing and capacity functions through an isolated-worker HTTP host, including resolved capacity and carrier timing.

**Independent Test**: Exercise message and capacity routes; verify successful responses, malformed input, unknown store, and blackout status.

- [ ] T023 [US3] Configure the isolated-worker entry point and dependency injection in `src/Functions/Program.cs` and `src/Functions/HostServices.cs`, and set `extensions.http.routePrefix` to the empty string in `src/Functions/host.json`; add host-startup/DI smoke coverage in `tests/Functions.Tests/HostStartupTests.cs`, including verification that routes have no `/api` prefix. Use the planned isolated worker and ASP.NET Core HTTP integration, with no domain rules in Functions. Depends on T007 and T016. Verify with `dotnet test tests/Functions.Tests/Functions.Tests.csproj`.
- [ ] T024 [US3] Route `POST /messages` through the shared Infrastructure parse/dead-letter step from T016 in the thin adapter `src/Functions/Functions/ProcessMessageFunction.cs`; do not parse or dead-letter independently in the function. Test valid/invalid 200 responses, duplicate/stale responses, and unreadable/missing-correlation 400 behavior in `tests/Functions.Tests/ProcessMessageFunctionTests.cs`; use a simple fake logger to assert uncorrelatable input is logged and verify its dead-letter entry exists, with no event. Depends on T017, T018, T020, and T023. Verify with `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj` and `dotnet test tests/Functions.Tests/Functions.Tests.csproj`.
- [x] T025 [REMOVED] Removed by scope change; fixture processing and outcome reporting are handled by the shared Infrastructure parser and T021 acceptance test.
- [ ] T026 [P] [US3] Implement `GET /stores/{storeId}/capacity/{date}` in `src/Functions/Functions/GetStoreCapacityFunction.cs`; test the exact route `GET /stores/101/capacity/2026-11-23`, 200 fields (resolved source/limits, committed/remaining totals, local/UTC cutoffs and staging deadlines, `blackedOut`), unknown-store 404, and malformed-date 400 in `tests/Functions.Tests/GetStoreCapacityFunctionTests.cs`. Depends on T006, T007, T008, T010, and T023. Verify with `dotnet test tests/Functions.Tests/Functions.Tests.csproj`.

**Checkpoint**: All three user stories are independently functional; run `dotnet test tests/Functions.Tests/Functions.Tests.csproj` and `dotnet test` from the repository root.

---

## Polish

**Purpose**: Record verified acceptance outcomes, complete delivery documentation, and run the complete suite.

- [ ] T027 Populate the README outcome table from `tests/Infrastructure.Tests/TestResults/order-message-outcomes.md`, written by the T021 acceptance test, in `README.md`; verify all 16 fixture entries against `specs/001-order-intake-service/spec.md` and run `dotnet test tests/Infrastructure.Tests/Infrastructure.Tests.csproj` to confirm the acceptance output remains reproducible.
- [ ] T028 Complete `README.md` with prerequisites, local run/test instructions, all fixture outcomes, assumptions and open product questions, key trade-offs, and the Azure architecture note including rejected alternatives; keep the design notes within two pages. Verify referenced commands and routes against `specs/001-order-intake-service/quickstart.md` and `specs/001-order-intake-service/contracts/http-api.md`, then run `dotnet test`.
- [ ] T029 Run the final complete suite from the repository root with `dotnet build StoreOrderIntake.sln` and `dotnet test StoreOrderIntake.sln`; record passing commands/results in `README.md`. If a command fails, return the failure to its owning task rather than folding unrelated fixes into this verification commit.
- [ ] T030 Create `docs/ai-notes.md` describing where AI helped, where it was wrong, and how its output was verified; add a short `.github/copilot-instructions.md`; and add `docs/key-prompts.md` listing the constitution, specify, clarify, and plan prompts. Verify that each requested artifact contains its required content and run `git diff --check`.

---

## Dependencies & Execution Order

### Phase Dependencies

- **Setup**: T001 establishes the solution/Core test project; T002 depends on Core for its project reference; T003 depends on Infrastructure for Functions references; T004 depends on all six projects.
- **Foundation**: T005, T006, and T008 depend on setup and are independent of one another. T007 depends on T005.
- **User Story 1**: Depends on the Foundation. T009 depends on T005; T010 depends on T005/T006; T011 depends on T007/T009/T010; T012 is independent of those domain tasks; T013/T014 depend on T012; T015 depends on T008/T012/T013; T016 depends on T007/T008/T009/T011/T015.
- **User Story 2**: T017 depends on T016; T018 depends on T017; T019 depends on T018; T020 depends on T019; T021 and T022 depend on T019 and can run in parallel with T020 and each other.
- **User Story 3**: T023 depends on processing and capacity services from T007/T016; T024 depends on T017/T018/T020/T023, and T026 on T006/T007/T008/T010/T023. T024 and T026 can proceed independently after their prerequisites; both use the shared parser from T016 where applicable.
- **Polish**: Depends on all three stories, especially acceptance outcomes.

### User Story Dependencies

- **User Story 1 (P1)**: After Foundation; no dependency on another story.
- **User Story 2 (P1)**: After User Story 1's transactional processing and outbox; extends its message-processing behavior.
- **User Story 3 (P2)**: After the processing service and capacity query behavior are available; adapts them through HTTP.

### Parallel Opportunities

- After Setup, T005 (configuration models/loader), T006 (time-zone helper), and T008 (SQLite schema/startup) touch separate files and can proceed independently.
- Within User Story 1, T009 (validator), T010 (cutoff calculator), and T012 (event contract) are independent; T013 (in-memory publisher) and T014 (JSON-lines publisher) can proceed independently after T012.
- After T019 in User Story 2, T020 (moved updates), T021 (fixture acceptance test), and T022 (concurrency tests) can proceed in parallel on separate implementation/test scopes.
- Story phases remain in the specified order because later stories build on processing behavior from earlier phases.

## Parallel Example: Foundation

```text
Task: T005 configuration models and loader in src/Core/Configuration/...
Task: T006 IANA time-zone helper in src/Core/Time/...
Task: T008 SQLite schema/startup in src/Infrastructure/Database/...
```

## Parallel Example: User Story 1

```text
Task: T009 validator and focused Core tests
Task: T010 cutoff calculator and focused Core tests
Task: T012 event contract and focused Core tests
```

## Parallel Example: User Story 2

```text
Task: T021 ordered 16-message acceptance test
Task: T022 direct 30–40-message concurrency burst test
```

## Parallel Example: User Story 3

```text
Task: T024 POST /messages function using the shared Infrastructure parser, with dead-letter tests
Task: T026 GET capacity function and exact-route tests
```

## Implementation Strategy

### MVP First (User Story 1)

1. Complete Setup and Foundation.
2. Complete User Story 1 through transactional reservation and idempotent outbox publishing.
3. Run the User Story 1 checkpoint commands; stop and validate before starting later stories.

### Incremental Delivery

1. Setup + Foundation: create a buildable/testable baseline and shared prerequisites.
2. User Story 1: deliver authoritative decisions, committed load, and local event publication.
3. User Story 2: add safe retries, version ordering, updates, acceptance sequence, and concurrency guarantees.
4. User Story 3: expose HTTP endpoints and verify host/path behavior.
5. Polish: populate README outcomes from the T021 acceptance test output and run all tests.

## Notes

- `[P]` indicates only genuinely independent tasks with separate file scope and no unfinished dependencies.
- Each task names its implementation/documentation path and its focused test path or verification command; keep each task to one commit-sized change.
- Do not add cancellation, authentication, UI, deployed Azure resources, or other features outside the spec and plan.
- Keep the required setup project layout explicit: `src/Core`, `src/Infrastructure`, `src/Functions`, `tests/Core.Tests`, `tests/Infrastructure.Tests`, and `tests/Functions.Tests`.
