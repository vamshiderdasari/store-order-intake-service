# Quickstart and Validation Guide

This guide describes the intended implementation workflow. At planning time, the repository does not yet contain a solution/project file or `tests/`; create them following [plan.md](./plan.md) before running these commands.

## Prerequisites

- .NET 10 SDK.
- Azure Functions Core Tools v4 (`func` on `PATH`).
- A local `local.settings.json` created from the committed `local.settings.sample.json` under `src/Functions/`; never commit the local copy. No deployed Azure resource is used.
- SQLite file location configured beneath the repository's ignored local data path. Keep the two supplied JSON fixtures unchanged.

## Start the HTTP host

From `src/Functions/` after implementation and restore:

```powershell
Copy-Item local.settings.sample.json local.settings.json
func start
```

Expected host routes:

- `POST http://localhost:7071/api/messages`
- `POST http://localhost:7071/api/replay`
- `GET http://localhost:7071/api/stores/101/capacity/2026-11-23`

Use the message JSON shape in [contracts/http-api.md](./contracts/http-api.md) for a single-message request. The replay endpoint reads `../../data/order-messages.json` relative to the repository layout (implementation must resolve the path robustly from the host working directory) and returns all 16 outcomes in arrival order.

## Run tests

From the repository root, after a solution file is created:

```powershell
dotnet test
```

The test suite must include Core rule tests, SQLite/outbox tests, function HTTP tests, and an acceptance test for all entries of `data/order-messages.json`. The concurrency test calls the processing service directly with 30–40 simultaneous messages for one store/date.

## End-to-end acceptance checks

1. Start with an empty local database and call `POST /api/replay`.
2. Compare each ordered result with the sample outcomes table in [spec.md](./spec.md): accepted/rejected reason codes, duplicate m-001 returning the original decision, stale m-004 ignored, EDT/EST cutoff examples, and invalid m-015 details.
3. Repeat replay without clearing the database: duplicate message IDs must return their original saved outcomes and must not increase committed load or republish events.
4. Query `GET /api/stores/101/capacity/2026-11-23`; verify resolved limits, source, committed/remaining counts, and each carrier's local/UTC timing. Also verify a configured blackout date, an unknown store (`404`), and malformed date (`400`).
5. Run the concurrency burst and assert accepted totals remain within capacity and equal the accepted order-state aggregate.

See the [data model](./data-model.md) for state and invariant details and the [HTTP contract](./contracts/http-api.md) for response shapes.
