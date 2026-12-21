# HTTP Interface Contract

The local Functions host uses the default `/api` route prefix. HTTP triggers are transport adapters only; parsing, validation, capacity decisions, transaction boundaries, and event creation belong to Core/Infrastructure. JSON uses camel-case field names. Times returned in UTC are ISO-8601 instants ending in `Z`; local schedule values include the configured IANA zone identifier and offset.

## `POST /api/messages`

Accepts one OMS message as a JSON object following the [OMS message model](../data-model.md#oms-message). The route synchronously invokes the processing service and returns the resulting decision.

- `200 OK`: correlatable, non-stale message. Body is a decision object:
  - `decisionId`, `messageId`, `orderId`, `version`
  - `status`: `accepted` or `rejected`
  - `reasonCodes`: list from the allowed reason-code set (empty on acceptance)
  - `validationDetails`: list of discovered field/problem descriptions (empty unless invalid)
- Duplicate message: `200 OK` with the original saved decision body; it must not emit a second event.
- Stale message: `200 OK` with `{ "status": "stale", "messageId": "...", "orderId": "...", "version": n }`; no decision event is created.
- Unreadable JSON or absent `messageId`/`orderId`: `400 Bad Request`; log and write the raw input to the dead-letter file, with no decision event.
- A correlatable invalid message is not an HTTP parsing error: return `200 OK` with rejected decision, `INVALID_MESSAGE`, and all validation details.

## `POST /api/replay`

No request body is required. Reads `data/order-messages.json` in file order, submits every entry through the same processing service, and returns `200 OK` with an ordered JSON array of each outcome. The response preserves duplicates and stale outcomes so the 16-entry acceptance results can be compared directly to the specification. File read/parse failures return `500 Internal Server Error`; they do not fabricate decisions.

## `GET /api/stores/{storeId}/capacity/{date}`

`date` is an ISO calendar date `yyyy-MM-dd`.

- `200 OK` response:

```json
{
  "storeId": "101",
  "date": "2026-11-23",
  "capacity": { "maxOrders": 3, "maxItems": 12, "source": "base" },
  "committed": { "orders": 3, "items": 10 },
  "remaining": { "orders": 0, "items": 2 },
  "carriers": [
    {
      "carrierCode": "PARCEL",
      "cutoff": { "local": "2026-11-23T11:00:00-05:00", "timeZone": "America/Detroit", "utc": "2026-11-23T16:00:00Z" },
      "stagingDeadline": { "local": "2026-11-23T11:30:00-05:00", "timeZone": "America/Detroit", "utc": "2026-11-23T16:30:00Z" },
      "blackedOut": false
    },
    {
      "carrierCode": "LASTMILE",
      "cutoff": { "local": "2026-11-23T14:00:00-05:00", "timeZone": "America/Detroit", "utc": "2026-11-23T19:00:00Z" },
      "stagingDeadline": { "local": "2026-11-23T15:30:00-05:00", "timeZone": "America/Detroit", "utc": "2026-11-23T20:30:00Z" },
      "blackedOut": false
    }
  ]
}
```

- `404 Not Found`: `storeId` is not configured.
- `400 Bad Request`: date is malformed or not a valid calendar date.
- Include every carrier assigned to the store, regardless of blackout status. `source` is `base`, `override`, or `shut-off`; shut-off returns zero limits.
- `remaining` values are resolved limits less committed values and must not be negative under valid persisted state.
