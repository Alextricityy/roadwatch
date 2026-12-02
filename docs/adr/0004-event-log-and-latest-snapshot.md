# 4. Keep every event; a work is its latest snapshot

- Status: accepted
- Date: 2026-12-01

## Context

Street Manager sends events, not state. But each permit event carries the *whole* permit (dates, location, status,
traffic management), not just what changed. Events can arrive more than once (SNS retries; the live feed and the
monthly archive overlap) and out of order (a backfill arrives after newer live events).

## Decision

- Every event is stored verbatim in `events`, keyed by DfT's `event_reference`. Inserting a known event does nothing.
- `works` holds one row per `work_reference_number`: the snapshot from its newest event, ordered by
  `(event_time, event_reference)`. An upsert only replaces a row when the incoming snapshot is newer.

So ingest is **idempotent** (replaying changes nothing) and **order-independent** (any arrival order ends in the same
state). Both are covered by tests against real PostGIS.

## Alternatives considered

- **Apply each event as a change ("work started" → set status).** Needs every event in order, and a rule per event
  type, when the snapshot already says the answer.
- **Keep only `works`, no event log.** Smaller, but a bug in mapping would be unrecoverable. With the log, `works`
  can be rebuilt from scratch with a new mapping.

## Consequences

- The event log grows by about a million rows a month for all of England. Roadwatch only needs one area at first, and
  old events can be partitioned or pruned by month later, since the archive can always re-supply them.
- Rebuilding `works` is a single query over `events`.
- History (e.g. "how often does this road close?", "who overruns?") comes for free from the log.
