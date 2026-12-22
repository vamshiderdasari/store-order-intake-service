# Feature Specification: Store Order Intake Service

**Feature Branch**: `feature/01-order-intake`

**Created**: 2026-12-21

**Status**: Draft

**Input**: User description: Build a Store Order Intake Service that makes authoritative, capacity-aware accept or reject decisions for OMS orders, safely handles retries, updates, invalid messages and concurrency, publishes decisions, and exposes committed store/date capacity.

## Clarifications

### Session 2026-12-21

- Q: How should an order containing the same SKU more than once be treated for item capacity? → A: Sum quantities across repeated SKU lines and store one combined SKU quantity.
- Q: If a message has a valid `messageId`, `orderId`, and positive version but fails another validation, should it advance the order’s latest processed version? → A: No; invalid messages do not advance the version watermark, while otherwise-valid messages rejected for business reasons do.

## User Scenarios & Testing *(mandatory)*

### User Story 1 - Decide and reserve an order (Priority: P1)

As the Order Management System (OMS), I need each incoming order to receive an authoritative whole-order acceptance or a complete rejection so I can fulfill accepted orders and quickly reroute rejected ones.

**Why this priority**: Correct decisions and committed capacity are the service's primary value; every other workflow depends on them.

**Independent Test**: Submit valid orders against configured capacity and carrier rules, then verify the saved decision, rejection reasons, published event, and committed load.

**Acceptance Scenarios**:

1. **Given** a valid order with available store/date order and item capacity, **When** OMS submits it, **Then** the whole order is accepted, its load is committed, and an `OrderAccepted` decision is published.
2. **Given** a valid order that exceeds either or both capacity limits, **When** OMS submits it, **Then** it is rejected whole with every applicable capacity reason and no load is committed.
3. **Given** a shut-off for the order's ship date, **When** OMS submits an order, **Then** it is rejected with `STORE_SHUT_OFF`, without either capacity reason, while independent carrier or cutoff failures are still reported.
4. **Given** a carrier not assigned to the store or a carrier blackout on the ship date, **When** OMS submits an order, **Then** the decision includes `CARRIER_UNAVAILABLE`; an unknown carrier instead makes the message invalid.
5. **Given** an order sent after its store-local cutoff instant, **When** OMS submits it, **Then** the decision includes `PAST_CUTOFF`; a message sent at or before the cutoff instant after ignoring fractional seconds, or on an earlier day, is not late.
6. **Given** malformed input with a correlatable message and order, **When** the message is evaluated, **Then** all validation problems are reported with `INVALID_MESSAGE`, the message is logged and rejected, and committed load is unchanged.
7. **Given** unreadable JSON or a message missing `messageId` or `orderId`, **When** it is received, **Then** it is logged and dead-lettered without a decision event.
8. **Given** a date with base-schedule order and item limits of zero and no shut-off, **When** OMS submits an otherwise valid order for that date, **Then** it is rejected with both `NO_ORDER_CAPACITY` and `NO_ITEM_CAPACITY`; only a shut-off suppresses these capacity reasons.

### User Story 2 - Safely process retries and order changes (Priority: P1)

As OMS and the store operations team, I need duplicate, out-of-order, updated, and concurrent messages to preserve the latest valid order state and never overbook the store.

**Why this priority**: OMS delivers at least once and store capacity is finite; retries or simultaneous decisions must not create duplicate or excess commitments.

**Independent Test**: Replay duplicates and out-of-order versions, submit accepted and rejected updates, and concurrently submit 30–40 orders for one store/date; compare decisions and committed totals with accepted order state.

**Acceptance Scenarios**:

1. **Given** a previously processed `messageId`, **When** the same message is received again, **Then** the original decision is returned, committed load is unchanged, and no second event is published.
2. **Given** an order version equal to or lower than its latest processed version, **When** that message arrives, **Then** it is ignored and cannot replace the newer order state.
3. **Given** an `OrderUpdated` message for an unseen order, **When** it is processed, **Then** it is evaluated as a create at the supplied version.
4. **Given** an accepted order and a higher-version update, **When** the update fits after releasing the prior order's load, **Then** the decision is accepted and committed load reflects the replacement order exactly once.
5. **Given** an accepted order and a higher-version update that fails, **When** it is evaluated, **Then** the update is rejected and the original accepted order and its committed load remain unchanged.
6. **Given** 30–40 messages for one store and ship date, including retries, **When** they are processed concurrently, **Then** accepted orders and items remain within resolved limits, committed totals match accepted orders, and duplicates do not create extra decisions or load.
7. **Given** all earlier versions of an order were rejected, **When** a higher-version `OrderUpdated` arrives, **Then** it is evaluated as a new order using the ordinary capacity rules.

### User Story 3 - Inspect store/date capacity (Priority: P2)

As a store operations user or OMS caller, I need to inspect resolved capacity, committed load, and carrier timing so I can understand current availability and plan fulfillment.

**Why this priority**: Visibility makes the authoritative decision usable and lets callers understand remaining capacity and time constraints.

**Independent Test**: Request a known store and date before and after accepted orders, and verify resolved limits, source, load, remaining capacity, local/UTC timing, and the `blackedOut` flag for every assigned carrier; request an unknown store and verify not found, and request a malformed date and verify a bad request.

**Acceptance Scenarios**:

1. **Given** a known store and ship date, **When** the capacity resource is requested, **Then** the response includes resolved `maxOrders` and `maxItems`, source (`base`, `override`, or `shut-off`), committed and remaining orders/items, and each assigned carrier's cutoff and staging deadline in store-local time and UTC, plus a `blackedOut` flag for that ship date.
2. **Given** a store/date with an override or shut-off, **When** capacity is requested, **Then** its returned values and source reflect shut-off precedence over overrides and overrides over the base schedule.
3. **Given** an unknown store, **When** its capacity resource is requested, **Then** the response is not found.
4. **Given** a malformed date in the capacity request, **When** the resource is requested, **Then** the response is a bad request.

### Sample message acceptance outcomes

Process `data/order-messages.json` in file order. These outcomes are acceptance requirements:

| Message | Expected result |
|---|---|
| m-001 / O-1001 | Accepted; four items committed. |
| m-001 duplicate | Original decision returned; no additional event or load. |
| m-003 / O-1003 v2 | Treated as create; accepted with five items. |
| m-004 / O-1003 v1 | Stale; ignored. |
| m-005 / O-1004 | Accepted; three accepted orders and ten items total for store 101 on Nov 23. |
| m-006 / O-1005 | Rejected: `NO_ORDER_CAPACITY`. |
| m-007 / O-1006 | Rejected: `PAST_CUTOFF`. |
| m-008 / O-2001 | Rejected: `STORE_SHUT_OFF` only. |
| m-009 / O-2002 | Accepted. |
| m-010 / O-1007 | Rejected: `CARRIER_UNAVAILABLE`. |
| m-011 / O-0901 | Rejected: `PAST_CUTOFF` before the daylight-saving change (EDT). |
| m-012 / O-0902 | Accepted after the daylight-saving change (EST). |
| m-013 / O-2003 | Rejected: `NO_ITEM_CAPACITY`. |
| m-014 / O-1008 | Accepted; the date override allows up to 20 items. |
| m-015 / O-9999 | Rejected: `INVALID_MESSAGE`, reporting both the unknown store and invalid zero quantity. |
| m-016 / O-1009 | Rejected: `NO_ORDER_CAPACITY` and `NO_ITEM_CAPACITY`. |

### Edge Cases

- A shut-off coincides with a date override: the shut-off wins and both resolved limits are zero.
- An order has multiple independent failures: report every applicable reason, except capacity reasons are suppressed by a shut-off.
- A base-schedule day with zero order and item limits, such as a Sunday with no override or shut-off, rejects an otherwise valid order with `NO_ORDER_CAPACITY` and `NO_ITEM_CAPACITY`; only a shut-off suppresses those capacity reasons.
- A cutoff falls on a daylight-saving transition: use the configured store's real time zone and the ship date's local wall-clock pickup start.
- A message has several invalid fields: report all discovered validation problems; do not reserve capacity.
- A message cannot be correlated because its JSON is unreadable or its message/order identifier is absent: log and dead-letter it without an event.
- An order update is rejected after its prior version was accepted: keep the prior accepted order and its load intact.
- An update changes the store, carrier, ship date, or items: release the prior accepted load from its original store/date and reserve the new load at the updated store/date in one atomic step; if the update fails, the order and committed loads remain unchanged.
- An `OrderCreated` for an existing order follows the same version rules as an `OrderUpdated`: equal or lower versions are stale and ignored; a higher version follows update behavior, replacing an accepted state or being treated as new if no version was accepted.
- Multiple carriers share one store/date capacity pool; they do not have separate order or item limits.
- A quantity total exceeds item capacity while order capacity remains: reject for item capacity only, unless another independent failure also applies.

## Requirements *(mandatory)*

### Functional Requirements

- **FR-001**: The service MUST evaluate OMS `OrderCreated` and `OrderUpdated` messages containing `messageId`, `type`, `orderId`, `version`, UTC `sentAt`, and a payload with `storeId`, carrier, ship date, and SKU/quantity items.
- **FR-002**: The service MUST validate every message for the specified required identifiers, supported type, positive whole-number version, valid `sentAt` and ship date, configured store, known carrier, nonempty item list, present SKU, and positive whole-number item quantities. It MUST report every validation problem found. Repeated SKU entries MUST be summed into one SKU quantity for capacity evaluation and stored order state.
- **FR-003**: A message with a configured carrier that is not assigned to its store MUST be treated as a valid message that fails carrier availability, not as malformed input.
- **FR-004**: A correlatable invalid message MUST be logged and reported through an `OrderRejected` decision with `INVALID_MESSAGE` and validation details, and MUST NOT alter accepted orders or committed load.
- **FR-005**: Unreadable JSON or a message missing `messageId` or `orderId` MUST be logged and dead-lettered without publishing a decision event.
- **FR-006**: For each store and ship date, the service MUST resolve capacity by applying shut-off first (zero orders and items), otherwise the date override, otherwise the base schedule with the latest `effectiveFrom` on or before that date and the applicable weekday.
- **FR-007**: The service MUST count committed accepted orders and the sum of their item quantities per store and ship date, shared across all carriers; the committed totals MUST always match the saved accepted orders.
- **FR-008**: The service MUST accept or reject each order as a whole and MUST evaluate order and item capacity independently against the applicable resolved limits.
- **FR-009**: A rejection MUST list every applicable failure using only `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, `STORE_SHUT_OFF`, or `INVALID_MESSAGE`. A shut-off rejection MUST include `STORE_SHUT_OFF` and MUST NOT include either capacity reason; independent carrier and cutoff failures MUST still be listed.
- **FR-010**: The carrier MUST be assigned to the store and not blacked out on the ship date. A missing or unconfigured carrier is invalid; an unassigned or blacked-out configured carrier fails with `CARRIER_UNAVAILABLE`.
- **FR-011**: The order cutoff MUST be pickup-window start minus the fulfillment buffer in the store's configured local time on the ship date. Fractions of a second MUST be ignored when comparing `sentAt` to the cutoff instant. At or before the cutoff instant MUST be on time, and after it MUST fail with `PAST_CUTOFF`; sending on an earlier calendar day MUST be on time. Store-local time-zone rules MUST account for daylight-saving changes.
- **FR-012**: The staging deadline MUST be pickup-window start minus the staging buffer, and MUST be reported in both store-local time and UTC.
- **FR-013**: Each decision MUST be saved and published as `OrderAccepted` or `OrderRejected`, including its rejection reasons and, for invalid messages, validation details. The decision, accepted-order state, committed-load change, and outbox record MUST be committed atomically so concurrent processing cannot overbook capacity or leave mismatched state. External publication MUST happen after commit and MUST be retryable and idempotent. Each published decision event MUST have a stable, unique event identifier that remains the same on every republication.
- **FR-013a**: Processing MUST follow this order: parse the message (dead-letter it if it is unreadable or missing `messageId` or `orderId`), check for a duplicate `messageId` (return the original decision and publish no new event, even if the original was an `INVALID_MESSAGE` rejection), validate the message, check for a stale order version, then decide.
- **FR-014**: A previously processed `messageId` MUST return its original decision, leave committed load unchanged, and MUST NOT publish another event. This includes duplicates of invalid or rejected messages.
- **FR-015**: For an order, a version equal to or lower than its latest processed version MUST be treated as stale and ignored. A stale message MUST NOT replace order state or create another decision event. A duplicate delivery of a message previously ignored as stale MUST again be treated as stale and MUST NOT create an event.
- **FR-016**: An `OrderUpdated` for an unseen order MUST be evaluated as a create at the supplied version.
- **FR-017**: A higher-version update to an accepted order may change its store, carrier, ship date, or items. The prior order and its load MUST be released from the original store/date for evaluation; if accepted, the new load MUST be reserved at the updated store/date in one atomic step. If the update fails, the original accepted order and all committed loads MUST remain unchanged. If all earlier versions of the order were rejected, a higher-version update MUST be evaluated as a new order.
- **FR-018**: An update MUST NOT be interpreted as cancellation; cancellation is outside this feature's scope.
- **FR-019**: Concurrent processing MUST keep each store/date's accepted order and item totals within resolved limits. A 30–40-message burst test MUST verify capacity bounds, exact committed-load correspondence, one decision per new correlatable non-stale message, and no second event or load for duplicates. Concurrent updates to the same order MUST be serialized so the version rule determines the single accepted state that contributes to committed load.
- **FR-020**: The service MUST expose `GET /stores/{storeId}/capacity/{date}`. For a known store it MUST return resolved limits and source, committed and remaining order/item totals, and each assigned carrier's cutoff and staging deadline in local time and UTC, plus a `blackedOut` flag for the requested ship date. An unknown store MUST return not found; a malformed date MUST return a bad request.
- **FR-021**: Processing `data/order-messages.json` in file order MUST produce the sample outcomes stated in this specification.

### Key Entities *(include if data involved)*

- **OMS Message**: A uniquely identified, versioned create or update with sent time and the order's store, carrier, ship date, and items.
- **Order**: The latest accepted order state for an OMS order identifier, including the version and the quantities contributing to committed load.
- **Capacity Rule**: A store/date's base weekday schedule, effective-dated schedule, date override, or shut-off, plus carrier assignment, pickup, buffer, and blackout information.
- **Decision**: The saved accept/reject result for a correlatable message, with any rejection reasons and invalid-message details.
- **Committed Load**: Accepted order count and total accepted item quantity for one store and ship date.
- **Decision Event**: The published acceptance or rejection result that communicates the service's decision to OMS.

## Success Criteria *(mandatory)*

### Measurable Outcomes

- **SC-001**: All 16 entries in the supplied arrival sequence, including the repeated m-001, produce exactly the outcomes specified in the sample acceptance table, including duplicate and stale handling.
- **SC-002**: Across a concurrent burst of 30–40 messages for one store/date, accepted order and item totals never exceed either resolved limit, and committed totals equal the accepted orders and their quantities.
- **SC-003**: A duplicate message produces zero additional decision events and zero additional committed orders or items; each new correlatable, non-stale message produces exactly one saved decision and one corresponding event.
- **SC-004**: Every rejection reports all applicable allowed reason codes, and all detected invalid-message problems are included in its details.
- **SC-005**: For every known-store capacity request, all required capacity, source, committed/remaining load, per-carrier local/UTC timing fields, and per-carrier `blackedOut` flags are present; unknown stores are reported as not found.
- **SC-006**: When comparing instants, fractions of a second are ignored; orders sent at or before the cutoff instant are treated as on time and orders sent after it are late. The supplied pre/post daylight-saving examples match their expected results.

## Assumptions

- The provided message and capacity configuration files define the acceptance examples and configured stores, carriers, time zones, schedules, overrides, and shut-offs for this feature.
- `shipDate` represents a calendar date, while `sentAt` is an absolute UTC instant. A version is a positive whole number.
- A message is on time when `sentAt` is at or before the cutoff instant with fractional seconds ignored; it is late only when `sentAt` is after the cutoff instant at whole-second precision.
- A higher, otherwise-valid order version becomes the latest processed version even when its business decision is rejection; a message that fails validation does not advance the version watermark. Rejecting an update does not replace a prior accepted state or its load. Lower/equal versions are subsequently stale.
- Stale messages are ignored without a new decision event; their caller may distinguish this from a new decision using the message/order version context.
- The required read resource is a service-facing capacity lookup; authentication, UI, cancellation, and additional APIs are outside this feature.
- Implementation and delivery remain subject to the existing project constitution and assessment instructions; this specification does not amend them.
