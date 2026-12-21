# Data Model: Store Order Intake Service

## Configuration entities (JSON input, read-only at runtime)

### Store configuration

| Field | Type | Constraints / use |
|---|---|---|
| `storeId` | string | Unique; used as capacity partition key. |
| `timeZone` | IANA zone identifier | Required; resolve through `TimeZoneInfo`; never replace with a fixed offset. |
| `carriers` | string list | Assigned carrier codes for this store. |
| `baseSchedules` | effective date + weekday limits | Select greatest `effectiveFrom` not after ship date; use that weekday's `maxOrders` and `maxItems`. |
| `overrides` | date + limits + reason | Exact ship-date override; takes precedence over base schedule unless shut off. |
| `shutOffs` | date + reason | Exact-date shut-off; resolves both limits to zero and source to `shut-off`. |

### Carrier configuration

| Field | Type | Constraints / use |
|---|---|---|
| `carrierCode` | string | Unique and referenced by orders. |
| `pickupWindow.start`, `.end` | local time | Used to derive cutoff and staging deadline from start. |
| `fulfillmentBufferMinutes` | nonnegative integer | Subtracted from pickup start to calculate cutoff. |
| `stagingBufferMinutes` | nonnegative integer | Subtracted from pickup start to calculate staging deadline. |
| `blackoutDates` | date list | A configured carrier on a blackout date fails availability. |

Resolution result is a derived value: `storeId`, `shipDate`, `maxOrders`, `maxItems`, and `source` (`base`, `override`, or `shut-off`). Unknown store has no result.

## Message and decision entities

### OMS message

| Field | Type | Validation / semantics |
|---|---|---|
| `messageId` | string | Required for correlation; unique processed-message key. |
| `type` | enum | `OrderCreated` or `OrderUpdated`. |
| `orderId` | string | Required for correlation and version tracking. |
| `version` | positive integer | Monotonic per order; invalid versions do not advance watermark. |
| `sentAt` | UTC instant | Required; input time for cutoff evaluation. |
| `payload.storeId` | string | Must identify a configured store. |
| `payload.carrier` | string | Must identify a configured carrier; assignment/blackout are decision checks. |
| `payload.shipDate` | calendar date | Required; determines capacity bucket. |
| `payload.items` | nonempty list of `{sku, qty}` | SKU required; each quantity positive integer. Combine repeated SKUs by sum before storing/counting. |

Unreadable JSON or missing message/order correlation identifiers is dead-lettered without a decision. A correlatable invalid message gets an `INVALID_MESSAGE` decision with all discovered validation details, is saved for duplicate lookup, and does not change order state/version or load.

### Order state

Logical state keyed by `orderId`, persisted in SQLite:

- `latestProcessedVersion`: greatest otherwise-valid version processed, including a business-rejected decision.
- `acceptedVersion` and nullable latest accepted payload: accepted order state only. It can remain at an older version while a newer version is rejected; it is null if no version has ever been accepted.
- Accepted payload contains store, carrier, ship date, and normalized per-SKU quantities. Its total quantity contributes to committed load.
- Equal/lower versions than `latestProcessedVersion` are stale and produce no new decision/event. Invalid messages do not advance it.
- A higher-version accepted update atomically replaces the accepted payload and moves its load. A higher-version rejected update advances the processed watermark but preserves accepted payload and load.

### Decision and processed message

`Decision` has a stable decision/event ID, message ID, order ID, evaluated version, outcome (`accepted` / `rejected`), reason-code list, validation-detail list, and creation timestamp. Allowed reason codes: `NO_ORDER_CAPACITY`, `NO_ITEM_CAPACITY`, `CARRIER_UNAVAILABLE`, `PAST_CUTOFF`, `STORE_SHUT_OFF`, `INVALID_MESSAGE`.

`ProcessedMessage` is keyed by unique `messageId` and stores the original serialized decision/result required for exact duplicate response. A repeated message ID returns this original result, does not reevaluate, and does not create another event. Stale messages are ignored and are not represented as a new decision.

## Capacity and publication entities

### Committed load

SQLite row keyed by `(storeId, shipDate)` with nonnegative `orders` and `items` counts, shared among every carrier. Counts must equal the aggregate accepted order states for that key. For a tentative update, evaluate against the prior accepted load removed from candidate totals; persist replacement totals only if accepted.

### Outbox event

SQLite row keyed by stable `eventId`, referencing the decision, with event type (`OrderAccepted` or `OrderRejected`), serialized event details, delivery status, and attempt/error metadata. The outbox row and decision are inserted in the same transaction. A committed, pending row is retried at startup and after decisions; publisher idempotency is keyed by event ID. The JSON-lines sink is `decisions.jsonl`; dead-letter input is separate and never creates an event.

## Core invariants and state transitions

1. `committedLoad(storeId, shipDate) == aggregate(latest accepted order states for that store/date)`.
2. No accepted transition can make order count exceed resolved `maxOrders` or summed item quantity exceed `maxItems`.
3. Shut-off yields zero limits and `STORE_SHUT_OFF`; it suppresses both capacity codes, not independent carrier/cutoff failures.
4. Duplicate -> original saved outcome, unchanged state/load, no additional outbox event.
5. Invalid -> saved correlated decision, no watermark/state/load mutation.
6. Stale -> ignored, no replacement of state and no new decision/event.
7. Valid higher version -> business decision; advances processed watermark whether accepted or rejected. Rejection preserves accepted state/load.
8. Acceptance -> decision, accepted state, committed load, and outbox intent commit atomically.
9. A database failure rolls back every message-processing write. Outbox publication begins only after commit.
