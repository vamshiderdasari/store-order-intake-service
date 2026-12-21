# store-order-intake-service
A .NET 10 service that accepts or rejects store fulfillment orders based on daily capacity, shut-offs, carrier rules and time-zone-aware cutoffs, with clear rejection reason codes.

## Proposed Azure target architecture

This assessment plan targets Azure Service Bus sessions feeding an isolated Azure Functions trigger, with Azure SQL as the transactional order/capacity store and an outbox publisher forwarding decision events to Service Bus. Sessions can serialize intake by store/date capacity bucket; Azure SQL transactions remain authoritative, including when an accepted update moves between buckets. Reject a sessionless consumer because it weakens ordering/serialization, Cosmos DB because this workflow needs relational multi-row transactions, Container Apps because Functions fit this trigger-driven workload with less hosting overhead, and direct broker publishing inside the database transaction because the database and broker cannot commit atomically. Production event delivery is at-least-once; stable event IDs and idempotent consumers are required. This is a target design only: the assessment implementation uses local Functions HTTP triggers, SQLite, and local in-memory/JSON-lines publishers, with no deployed Azure resources.

## Product-owner question

- Should a cutoff grace period ever be supported? It is disabled and defaults to zero in this plan.
