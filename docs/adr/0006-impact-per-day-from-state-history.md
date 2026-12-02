# 6. Work out each day's impact from a history of states

- Status: accepted
- Date: 2026-12-02

## Context

The map shows works on a chosen day, worst first. Milestone 1 stored each work's latest snapshot (ADR 0004), so the
impact shown on every day was the impact now.

That's wrong for real works. The High Street closure in Godshill reopens every Friday afternoon and closes again on
Monday morning: DfT sends a "current traffic management" update each time. Asked about a Saturday, the latest
snapshot says "road closed" when the road was open. The same goes for completed works on the days before they
finished, which the old query left out entirely.

## Decision

We keep a `work_states` table with one row per permit event: when DfT recorded it, and the work's traffic management
and impact from then on. It's keyed by event reference, so like the event log it's idempotent and order-independent,
and replaying the archive backfills it.

A work's impact on a UK day is the worst state in force at any moment that day: the state at local midnight plus any
changes before the next midnight (the SQL function `work_impact_between`). A closure that reopens at 3pm counts as a
closure that day, because that's what matters to someone planning a journey.

Whether a work is on the road that day uses its actual dates where it has them, else its planned ones. A work still
in progress after its planned end stays on the map and is flagged as overrunning. "Overrunning" is judged against
the newest event loaded, not the clock, so an archive that stops on the 30th doesn't make everything look late.

## Alternatives considered

- **Read the history from the events table at query time.** No extra table, but the impact rating lives in C#
  (`ImpactRating`), so the query would need it duplicated in SQL, and every map query would parse JSON payloads.
- **Store the planned traffic management only.** Simple, but it's exactly the field that misses the weekend
  reopenings.

## Consequences

- One more row per permit event (small: a few columns, no payload).
- A change applies from when DfT recorded it, which can lag what happened on the street by minutes or hours.
- Days are computed in PostgreSQL with `AT TIME ZONE 'Europe/London'`, so clock-change days are 23 or 25 hours long
  without any C# date arithmetic.
