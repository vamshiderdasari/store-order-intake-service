<!--
Sync Impact Report
Version change: 1.0.0 -> 1.0.1 (clarifications to rejection, update, and message handling)
Modified principles: III. Complete Rejection Reasons; V. At-Least-Once Messages;
  VI. Atomic Decisions and Events
Added sections: none
Removed sections: none
Amendment note: clarified shut-off rejection reasons, duplicate/stale detection, failed
  update behavior, and confirmed the ratification date.
-->

# Store Order Intake Service Constitution

## Core Principles

### I. Scope Discipline
The implementation MUST prioritize a small, correct, complete solution over a broad,
unfinished one. It MUST implement only the requested service and read API requirements.
It MUST NOT add a UI, cancellation, or unrequested features. This keeps work achievable
within the time-boxed take-home assessment.

### II. Capacity Rules
Capacity MUST be resolved in this order: a store shut-off sets capacity to zero and
overrides all other values; otherwise a date override replaces the base schedule;
otherwise use the latest base schedule effective on or before the ship date. Order and
item capacity MUST be tracked per store and ship date, shared across carriers.

### III. Complete Rejection Reasons
Each rejection MUST report every failing reason, using only `NO_ORDER_CAPACITY`,
`NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, `STORE_SHUT_OFF`, or
`INVALID_MESSAGE` for malformed input. A shut-off rejection MUST report
`STORE_SHUT_OFF` and MUST NOT report `NO_ORDER_CAPACITY` or `NO_ITEM_CAPACITY`, because
zero capacity is already implied. Any other independent failures, including
`CARRIER_UNAVAILABLE` or `PAST_CUTOFF`, MUST still be listed. Orders MUST be accepted
or rejected as a whole; partial acceptance is not permitted.

### IV. Store-Local Time
Time-zone calculations MUST use real time-zone data configured for each store, never
fixed offsets, so daylight-saving transitions are handled correctly. The cutoff MUST be
the pickup-window start minus the fulfillment buffer, interpreted in the store's local
time on the ship date. The message's `sentAt` MUST be used as "now" for deterministic
cutoff evaluation.

### V. At-Least-Once Messages
A message with a `messageId` that was already processed is a duplicate and MUST return
the original decision without changing committed load or publishing a second decision.
A message for the same `orderId` with a version equal to or lower than the latest
processed version is stale and MUST be ignored. An update for an unseen order MUST be
treated as a create at that version. These rules make retries and out-of-order delivery
safe.

### VI. Atomic Decisions and Events
Capacity checking and reservation, committed order and item load updates, saving the
order and decision, and saving its decision event in an outbox MUST form one atomic
operation. Either all effects are saved or none are; concurrent orders MUST NOT exceed
resolved capacity, and committed totals MUST match accepted orders. A higher-version
update to an already accepted order MUST adjust committed load by the difference in
that same operation. If the update fails the capacity check, it MUST be rejected and
the original accepted order and its committed load MUST remain unchanged. This prevents
both overbooking and decisions without corresponding events.

### VII. Invalid Message Handling
Invalid messages MUST NOT change capacity or committed load. They MUST be logged and
reported as `OrderRejected` with `INVALID_MESSAGE` and details. Unreadable JSON or a
message missing `messageId` or `orderId` MUST be logged and dead-lettered without an
event, because a decision cannot be reliably correlated to that message.

### VIII. Risk-Based Tests
Tests MUST cover shut-off precedence, overrides, effective-dated schedules, daylight-
saving cutoffs, blackout dates, duplicates, stale updates, and concurrency. A burst
test MUST concurrently process 30 to 40 messages for one store and ship date and prove
that accepted orders and items do not exceed resolved capacity, committed load equals
accepted orders, each message receives exactly one decision, and duplicates are not
double-counted. The expected outcome of every message in
`data/order-messages.json` MUST be an acceptance test. Work is not complete until all
tests pass.

### IX. Simplicity and Replaceable Events
Code MUST favor plain implementation, clear names, and short comments that explain why.
Persistence MUST use SQLite. Decision events MUST be published through an interface
with an in-memory bus and JSON-lines file output, so Azure Service Bus can replace the
transport without changing decision logic.

### X. Documented Assumptions
Every product assumption and open question MUST be recorded in the README for product
owner review. The README MUST also include run and test instructions, every input
message's expected outcome, key design decisions and trade-offs, and the requested
Azure target architecture alternatives.

## Technical Constraints

The service MUST be implemented in .NET 10 and C#. It MUST expose the required read API
for resolved store/date capacity, its source, committed and remaining load, and each
carrier's cutoff and staging deadline in local time and UTC. The implementation MUST
use SQLite and the event abstraction defined by Principle IX. Optional UI work is out
of scope.

## Delivery and Validation

Development MUST prioritize test-first verification of high-risk business and
concurrency rules. Before delivery, run the complete test suite and verify the
acceptance outcomes for `data/order-messages.json`. The README and implementation
MUST agree on documented assumptions, behavior, and run instructions.

## Governance

This constitution governs implementation and review of the Store Order Intake Service.
An amendment MUST state its rationale, identify affected principles, and update this
document. Reviewers MUST verify changes against these principles and the required
acceptance tests; deviations MUST be documented and justified.

Constitution versions use semantic versioning: MAJOR for backward-incompatible
governance or principle changes, MINOR for new principles or materially expanded
guidance, and PATCH for clarifications and non-semantic refinements. Compliance MUST
be reviewed during implementation and before delivery, with test results checked
against the applicable requirements.

**Version**: 1.0.1 | **Ratified**: 2026-12-21 | **Last Amended**: 2026-12-21
