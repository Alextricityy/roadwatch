---
name: adr
description: Write or supersede a roadwatch architecture decision record in docs/adr/. Use when a change picks one design over another (a new data source, table, dependency, hosting or privacy choice), or for "write an ADR", "record this decision", "why did we choose X".
---

# Architecture decision record

First search `docs/adr/` for a record that already covers the question. If one does and still holds, link to it instead.

## New decision

1. The next number is one more than the highest in `docs/adr/`. Copy `docs/adr/0000-template.md` to
   `docs/adr/NNNN-short-title.md` (lower case, hyphens).
2. Heading: `# N. Title: the decision, in a few words`, with no leading zeros. Date: today. Status: `accepted` if Alex has
   agreed to it or it ships in this PR, otherwise `proposed`.
3. Fill every section:
   - **Context:** facts and constraints, without giving away the answer. Use numbers you measured, and say how.
   - **Decision:** what we will do, stated plainly.
   - **Alternatives considered:** real options, each with the reason it lost.
   - **Consequences:** include what gets harder and what to watch.
4. Link it where a reader would look: the matching bullet in README "How it works", and the matching paragraph in
   `CLAUDE.md` as `(ADR NNNN)`.

## Changing a decision

- **Reversed or replaced:** write a new record and set the old one's Status to `superseded by [N](NNNN-title.md)`. Leave
  the rest of the old one as it was: it says why the choice made sense then.
- **Refined or extended, with the decision still standing:** write a short new record that links back to it. ADR 0013
  does this for ADR 0011. Records describe the decision at the time and aren't edited to match later code (ADR 0001).

## Check

Every relative link in the new record and in the lines that point at it opens a file that exists. A decision about
routes, places or postcodes also has to keep the privacy properties in ADR 0008.
