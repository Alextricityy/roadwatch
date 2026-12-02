# 8. Plan routes in the database, and keep them private without accounts

- Status: accepted
- Date: 2026-12-02

## Context

Milestone 3 lets people draw their commute and see the works along it. Drawing means clicking a few points on the
map and getting a line that follows roads, which needs a road network and a routing engine.

A commute is sensitive: its two ends are usually someone's home and workplace. Whatever plans and stores routes must
not leak them, and there are no accounts (the README's promise), so a route has to be private some other way.

## Decision

**Routing runs inside PostgreSQL with pgRouting, on OS Open Roads.**

- OS Open Roads is the Ordnance Survey's free road network for Great Britain (Open Government Licence, no key). The
  importer loads only the 100 km grid squares around areas with works data (`road_squares` records which), into
  `road_nodes` and `road_links`. A link's cost is driving time from typical speeds for its road type
  (`RoadCost`), so routes use the A-roads people drive rather than the shortest lanes.
- Each clicked point snaps to its nearest junction, and `pgr_dijkstraVia` finds the quickest way through them in
  order, loading only the part of the graph around the points.
- The database image is `pgrouting/pgrouting` (PostgreSQL 17, PostGIS 3.5, pgRouting 3.8), locally and in tests.

**A saved route is a secret link.**

- The token is 128 random bits. Only its SHA-256 is stored, so a copy of the database doesn't hold working links.
- The web app keeps the token in the URL fragment (`/#route=…`), which browsers never send to a server, and passes
  it to the API in a `Route-Token` header. Tokens stay out of request logs, traces and `Referer` headers.
- Route responses are `Cache-Control: no-store`. Planning and saving are rate-limited per client.
- Deleting a route removes it at once. The demo route is the exception: its token is published, so it's read-only.

## Alternatives considered

- **A public routing API** (the OSRM demo server, OpenRouteService, Mapbox). Easy, but every route drawn would send
  someone's home and work to a third party, and the free tiers aren't meant for this.
- **Self-hosted OSRM or Valhalla.** Better routing (one-way streets, turn restrictions), but another service to run,
  and their preprocessing needs more memory than the VPS has to spare.
- **Freehand lines with no snapping.** No road data needed, but a line between clicks cuts across fields and misses
  the works on the road you actually drive.
- **Accounts.** The usual way to own data, but they mean storing emails and passwords for a feature that doesn't
  need them.

## Consequences

- OS Open Roads has no one-way or turn information, so the graph is undirected. For a corridor to watch, a route
  that ignores a one-way street is still close enough.
- A point snaps to the nearest junction, which can add a short hook into a side road at either end.
- All of England's roads would be about 3 million links. The import is per square and skips squares already done.
- Map tiles still come from OpenFreeMap (ADR 0007), so it sees which area someone looks at, though not their route.
  Self-hosting tiles would close that.
- Losing the link means losing the route. The app also remembers routes in the browser's local storage, which
  never leaves the device.
- The rate limits key on the client address, which behind the VPS's reverse proxy needs forwarded headers. That
  comes with the deployment (milestone 4).
