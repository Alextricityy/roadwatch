# 3. No message broker: PostgreSQL is the queue

- Status: accepted
- Date: 2026-12-01

## Context

Events arrive in bursts (England-wide, about 34,000 permit events a day; a monthly archive import is about a million
at once). Each must be stored, used to update the state of a work, and later checked against people's routes to send
alerts. Webhook handlers should return quickly and never lose an event.

The usual answer is a broker (Azure Service Bus, RabbitMQ, Kafka) between receiving and processing.

## Decision

There is no broker. Receiving an event means writing it to the `events` table in the same transaction that updates
`works`. Anything that happens later (alerts, from milestone 5) reads from the database: a worker claims pending rows
with `SELECT … FOR UPDATE SKIP LOCKED`, the standard PostgreSQL queue pattern.

## Alternatives considered

- **A message broker.** Gives retries, dead-lettering and fan-out out of the box, but adds a service to run, secure,
  back up and monitor. It also creates the classic dual-write problem (the database commit and the publish can
  disagree) that then needs an outbox to solve.
- **In-memory channels.** Simple, but events are lost on a restart.

## Consequences

- One stateful service (PostgreSQL) instead of two. Backups cover everything.
- Writing an event and updating its work is atomic, so there's no outbox to build.
- Throughput is bounded by one PostgreSQL instance. At about 34,000 events a day (under one a second on average) this
  has orders of magnitude of headroom: the ingest bulk-loads 5,000 events per transaction with binary COPY.
- If fan-out to independent consumers is ever needed, the `events` table is already the log they would read from.
