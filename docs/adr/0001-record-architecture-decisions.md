# 1. Record architecture decisions

- Status: accepted
- Date: 2026-12-01

## Context

Roadwatch is built by one person, in public, partly to show how it was designed. Decisions made in someone's head
are lost, and a reader of the code can see *what* was built but rarely *why*, or what was rejected.

## Decision

Significant decisions are recorded as short Architecture Decision Records in `docs/adr/`, numbered in order, using
the template in [`0000-template.md`](0000-template.md). A decision that is reversed keeps its record, marked
superseded, with a link to the one that replaced it.

"Significant" means it would be expensive to change later, or someone reasonable would have chosen differently.

## Consequences

- Each record takes a few minutes to write, at the moment the reasoning is freshest.
- New contributors (and interviewers) can read the reasoning without asking.
- Records describe the decision at the time. They aren't updated to match later code; a new record is written instead.
