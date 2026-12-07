# 10. Look up postcodes in our own database, from OS Code-Point Open

- Status: accepted
- Date: 2026-12-07

## Context

Drawing a route means clicking the map where you start and finish. People know their start and destination as
postcodes, and finding a house on a map by eye is slow, especially on a phone. So the route panel should take a
postcode for the start and the destination, with the map still there for anything else.

The postcodes people type are the same thing ADR 0008 protects: usually their home and their work. ADR 0008 plans
routes inside PostgreSQL so those points never reach a third-party router. A postcode lookup has the same exposure.

## Decision

**Postcodes come from OS Code-Point Open, loaded into a `postcodes` table.** It's every postcode in Great Britain
(about 1.75 million) with its centre in British National Grid, which is how Roadwatch already stores everything
(ADR 0005). It's free under the Open Government Licence, published quarterly, and the download is about 15 MB.

- The importer's `--postcodes` step downloads it into the cache and replaces the whole table in one transaction, so
  postcodes that have been terminated disappear. Postcodes without a location (quality 90) are skipped. It takes about
  10 seconds; the table is about 160 MB.
- All of GB is loaded, not just the areas with roads, so the answer for a postcode elsewhere is "there are no roads
  loaded there yet" from the router, not "unknown postcode".
- The key is the postcode in one form: upper case, one space before the inward code (`Postcode.Normalise` in Core).
  Lookups are an exact match on the primary key, so there's no spatial index.
- `POST /api/postcodes {"postcode": "PO30 1AE"}` returns its point. It's a POST so the postcode stays out of URLs
  and request logs, the response is `no-store`, and it shares the planning rate limit.
- Only the point is used: the route is still saved as points (ADR 0008), never as the postcodes typed.

## Alternatives considered

- **postcodes.io or another public API.** No data to load, but every postcode typed would go to a third party,
  undoing ADR 0008.
- **ONS Postcode Directory.** Richer (it has terminated postcodes and many statistical codes) but about 1 GB to
  download, for the same centres.
- **A geocoder for addresses and places too** (Nominatim, OS Places). Addresses aren't open data in England, and a
  self-hosted Nominatim for GB needs far more disk and memory than the VPS has (ADR 0002).
- **Postcodes only around loaded roads.** Smaller, but every new area would need a reload, and an unknown postcode
  would be ambiguous.

## Consequences

- One more step after the first deploy (`--postcodes`), repeated when OS publishes a new release (every quarter) or
  never: postcodes rarely move.
- The footer and README carry Code-Point Open's attribution: OS, Royal Mail and National Statistics.
- A postcode centre can be a few hundred metres from the right house in rural areas. The point can be dragged on
  the map, like any other.
