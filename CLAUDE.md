# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

Roadwatch: draw a commute, see the roadworks on it. Built on DfT Street Manager open data (permit events) and OS
Open Roads. .NET 10 backend (ASP.NET Core minimal APIs, EF Core, PostgreSQL 17 + PostGIS + pgRouting, .NET Aspire)
and a React 19 + TypeScript + Vite + MapLibre web app in `web/`. The README has the API surface and roadmap;
`docs/adr/` explains the design choices; `docs/street-manager.md` records how the real feed differs from its docs.

## Commands

Needs the .NET 10 SDK (pinned in `global.json`), Docker, and Node 22+.

```bash
dotnet run --project src/Roadwatch.AppHost      # Postgres container, API, Vite web app; press Start on "importer" in the dashboard
dotnet build                                    # warnings are errors (Directory.Build.props), analyzers at latest-recommended
dotnet test                                     # all tests; Data and Api tests need Docker (Testcontainers)
dotnet test --project tests/Roadwatch.Core.Tests                          # one project
dotnet test --project tests/Roadwatch.Core.Tests --filter-method "*Clock*" # one test (xUnit v3 on Microsoft.Testing.Platform)

# Importer without the AppHost (needs ConnectionStrings__roadwatch for anything but --list-authorities)
dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --authority 2114 --roads --postcodes --places --demo-route
dotnet run --project src/Roadwatch.Importer -- --month 2026-11 --list-authorities

# The production image (API + built web app + importer at /importer, port 8080); see the README, "In a container"
docker build -t roadwatch .
POSTGRES_PASSWORD=dev docker compose up --build   # the image with its database, as deployed (ADR 0009)

# EF Core migrations (design-time factory lives in Roadwatch.Data; never connects)
dotnet tool restore
dotnet tool run dotnet-ef migrations add <Name> --project src/Roadwatch.Data

cd web
npm run dev        # Vite alone; proxies /api to API_HTTP or http://localhost:5000
npm run check      # tsc --noEmit
npm test           # vitest run (src/**/*.test.ts); one test: npx vitest run -t "<name>"
npm run build
```

CI (`.github/workflows/ci.yml`) runs restore/build/test in Release for .NET, and `npm ci`, `check`, `test`, `build`
for `web`.

## Architecture

**Projects.** `Roadwatch.Core` is pure domain with no database: event parsing (`StreetManagerEvent`), the permit
snapshot (`PermitSnapshot`), planned time windows (`PlannedWindow`), impact rating (`ImpactRating`), British National
Grid helpers (`Bng`, `OsGrid`), road costs and route tokens. `Roadwatch.Data` holds the EF Core context, migrations
and every query/writer service (`EventIngestor`, `WorkQueries`, `RoadImporter`, `Router`, `RouteStore`, `Postcodes`, `Places`), registered
together by `AddRoadwatchDb()`. `Roadwatch.Api` is minimal-API endpoints over those services. `Roadwatch.Importer`
is a console app that downloads and loads data. `Roadwatch.AppHost` wires it all up for local dev; `ServiceDefaults`
is Aspire's standard telemetry/health setup.

**Data flow.** The importer downloads a month of the Street Manager archive (~1 GB) and OS Open Roads (~590 MB) into
`.data/` (git-ignored, cached across runs), then ingests. Steps run in order and each is safe to repeat: works
(`--month`), roads for the 100 km squares near loaded works (`--roads`, tracked in `road_squares`), every GB postcode
from OS Code-Point Open (`--postcodes`, ~15 MB, replaces the whole `postcodes` table; ADR 0010), named places from OS
Open Names and an OpenStreetMap extract (`--places`, `--osm-region`, replaces the whole `places` table; ADR 0011), the
demo route (`--demo-route`). The API applies EF migrations itself on startup; the importer waits for the API for that reason.

**Live feed (ADR 0012).** DfT's SNS topic posts each permit event to `POST /api/feed/street-manager`
(`src/Roadwatch.Api/LiveFeed.cs`). Nothing is done until the message's signature verifies with a certificate fetched
only from `sns.<region>.amazonaws.com` (`SnsMessage` in Core) and its topic is `LiveFeed:TopicArn`; then a
subscription confirmation is confirmed, and an event goes through `EventIngestor` with `source = 'live'`, kept only
for `LiveFeed:Authorities`. Status codes follow SNS's retries: 5xx only when retrying could help. Tests sign messages
with a throwaway certificate (`tests/Roadwatch.Core.Tests/SnsSigner.cs`, linked into the API tests).

**Event log + latest snapshot (ADR 0004).** Every permit event carries the whole permit. `events` stores each event
verbatim keyed by `event_reference`; `works` holds one row per work reference with the snapshot from its newest event
by `(event_time, event_reference)`. `EventIngestor` does this in one transaction using binary COPY into temp tables
plus set-based upserts, so ingest is idempotent and order-independent. Keep it that way: the archive and the live
feed overlap.

**Per-day impact from state history (ADR 0006).** `work_states` has one row per permit event (traffic management +
impact from then on). A work's impact on a UK day is the worst state in force during that day, computed by the SQL
function `work_impact_between` (defined in a migration) with `AT TIME ZONE 'Europe/London'`, so clock-change days
are 23/25 hours. "Overrunning" is judged against the newest event loaded, not the wall clock.

**Spatial conventions (ADR 0005).** Geometry is stored in British National Grid (SRID 27700, metres) so buffers and
distances are exact; conversion to lon/lat happens only for API output. Feed locations are WKT, not GeoJSON, and all
feed timestamps are real UTC instants (see `docs/street-manager.md`; date-only end dates mean end of that UK day).

**SQL style.** EF Core owns the schema and connection lifetime (snake_case naming, `__ef_migrations` history table,
options set only in `RoadwatchDbOptions.Configure`). Spatial and routing queries are hand-written SQL run via the
`RawSql` extension helpers on the context's connection, not LINQ.

**Routing and saved routes (ADR 0008).** Routing runs in Postgres with pgRouting (`pgr_dijkstraVia`) on an
undirected OS Open Roads graph (`road_nodes`, `road_links`), cost = driving time from `RoadCost`. A saved route stores
its line and a corridor; its token is 128 random bits and only its SHA-256 is stored. The web app keeps the token in
the URL fragment (`#route=…`) and sends it in a `Route-Token` header, so tokens never appear in URLs sent to servers,
logs or referrers. Route responses are `no-store`; plan/save are rate-limited. The demo route (token
`isle-of-wight-demo`) is read-only. The API's `RouteExpiry` background service deletes routes not opened for
`Routes:ExpireAfterDays` (default 365). Preserve these privacy properties when touching routes.

**Web app.** `web/src/lib/url.ts` keeps view state in the URL (`?day=&work=` in the query, `route` and `map` in the
fragment) so any view is shareable. In dev Vite serves the app and proxies `/api`; in production the built app is
served from the API's `wwwroot` (one container, one origin), with unknown `/api/*` paths returning 404. The panel floats
over a full-bleed map (`WorksMap` gets its width as `insetLeft`, so camera padding and the "in view" bbox skip it).
Planning a route (`useRouteDraft`, `RoutePlanner`, `StopField`) has a start and destination, each a place or
postcode chosen from `StopField`'s combobox (`POST /api/places`, ranked near the map's centre) or a click, and stops on the way that slot into the gap where they add least distance (`lib/route.ts`). Motion follows the
Hexproof site kit's vocabulary in CSS (expo-out easing, spring presses, rising fills) plus view transitions for panel
swaps (`lib/motion.ts`); it only answers actions and `prefers-reduced-motion` turns it off. Map highlights are feature
state, which survives `setData`: clear it there (`removeFeatureState`), or old highlights stay lit.

## Conventions

- Default local data is November 2026 for Isle of Wight (SWA code `2114`), set in
  `src/Roadwatch.AppHost/appsettings.json` (`Import:Month`, `Import:Authority`).
- Production runs at `roadwatch.alexsell.co.uk` (Coolify on the VPS, deployed from `main` by pressing Deploy;
  `NOINDEX=true` until launch). An empty `LiveFeed:Authorities` keeps all of England, and `compose.yaml`'s
  `${LIVEFEED_AUTHORITIES-2114}` gives 2114 only when the variable is unset, so a blank Coolify variable keeps
  everything (seen 2026-12-12: 67,130 works from 157 authorities).
- The database image is `pgrouting/pgrouting:17-3.5-3.8.0` in both the AppHost and `tests/Roadwatch.Data.Tests/PostGis.cs`; change them together.
- `PostGis.cs` is the one container fixture: `Roadwatch.Api.Tests` compiles it in by link, along with the fixture files. Tests share one migrated container (`PostGisGroup` collection) and call `ResetAsync()` (truncates all tables) first; add new tables to that TRUNCATE.
- `Roadwatch.Api.Tests` runs the real API through `ApiFactory` (WebApplicationFactory) with a stand-in `index.html` web root. It asserts the HTTP contract; query logic is tested in the Data tests.
- The web app takes route limits (points, name length, expiry) from `/api/summary`'s `routeRules`, so they're set only on the server.
- Test fixtures are real archive events copied unchanged (see `tests/Roadwatch.Core.Tests/Fixtures/README.md`); the Godshill closure `RF102BT0501000034598` is the main lifecycle case.
- Test method names are underscore sentences (`Reads_the_envelope`); CA1707 is disabled in `tests/`.
- Logging uses source-generated `[LoggerMessage]` methods (e.g. `src/Roadwatch.Importer/Log.cs`).
- Record significant design decisions as a new ADR in `docs/adr/` (template `0000-template.md`).
