# 13. When no place name matches, find the nearest spelling

- Status: accepted
- Date: 2026-12-22

## Context

Place search ([ADR 0011](0011-place-names-in-the-database.md)) matches the start of each word typed, so a misspelt name
finds nothing: "macdonalds" doesn't find McDonald's. ADR 0011 left that open, with trigram similarity as the likely
fallback. The names column already has a trigram index, and search runs as people type, so an answer has to stay fast.

## Decision

**When a query finds nothing by word prefix and has five or more characters, we look again by trigram word similarity.**
PostgreSQL's `<%` operator, at its default threshold of 0.6, finds names containing something spelt like the query, most
alike first. A query with any prefix match never reaches the fallback, so correct spellings rank exactly as before.

## Alternatives considered

- **Always mixing in similar names:** near misses would sit among exact matches for every correctly spelt search.
- **Edit distance (`fuzzystrmatch`):** it can't use the trigram index, so it would compare millions of names each time.
- **A search engine:** another service on a small VPS, for one box in the app.

## Consequences

- A search that finds nothing costs a second query: 143 ms at worst over 1.5 million rows.
- Short words get no correction. Under five characters, too many names are alike.
- A name that isn't in the data can now return a similar one that isn't what was meant. The results show each place's
  name and area, so it can be told apart.
