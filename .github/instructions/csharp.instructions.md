---
applyTo: "**/*.cs"
---

# C# standards

## Structure
- Business rules go in Core. Database and publishing code go in Infrastructure. Function and API code stays thin.
- Core does not reference Infrastructure or the hosting framework.

## Style
- .NET 10, nullable reference types on. Do not silence warnings with `!` or `#pragma` without a comment saying why.
- Follow standard .NET naming. One main type per file.
- Small methods with one job and early returns. Use records for immutable data.
- Add a short, sensible comment whenever logic would otherwise be unclear, especially for business rules, precedence decisions, validation edge cases, concurrency behavior, and non-obvious time-zone or cutoff calculations.
- Comments explain why, not what. Do not comment obvious code.

## Correctness
- Async all the way for I/O, pass `CancellationToken`, never use `.Result` or `.Wait()`.
- Cutoffs use the message's `sentAt` and the store's `TimeZoneInfo`. No `DateTime.Now` or fixed offsets in business rules.
- Capacity check, reservation, decision and outbox row are saved in one transaction.
- No shared mutable state without thread safety. The database, not an in-process lock, protects capacity.
- Catch only exceptions you can handle. Never swallow one silently.
- Dispose connections, commands, readers and transactions with `using`.

## Tests
- xUnit, one behavior per test, names that say the scenario and expected result.
- Deterministic: no real clock, no sleeps, no dependency on test order.
